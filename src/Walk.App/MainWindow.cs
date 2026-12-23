using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Walk.Core;
using Walk.TwinCat;

namespace Walk.App;

public sealed class MainWindow : Window
{
    private static readonly string[] IgnoredFolders = ["bin", "obj", ".vs"];

    // Two commits on a line and a third branching off it, as Visual Studio marks the branch.
    private static readonly Geometry BranchIcon = Geometry.Parse(
        "M4,4.6 L4,11.4 M12,6.6 C12,9.5 4,8.5 4,11.4 "
        + "M5.6,3 A1.6,1.6 0 1 1 2.4,3 A1.6,1.6 0 1 1 5.6,3 "
        + "M5.6,13 A1.6,1.6 0 1 1 2.4,13 A1.6,1.6 0 1 1 5.6,13 "
        + "M13.6,5 A1.6,1.6 0 1 1 10.4,5 A1.6,1.6 0 1 1 13.6,5");

    private const string SaveAnswer = "Save";
    private const string DiscardAnswer = "Don't Save";

    private static readonly Geometry ApprovedMark = Geometry.Parse("M2,7.5 L5.5,11 L12,3.5");
    private static readonly Geometry PartlyApprovedMark = Geometry.Parse("M3,7 L11,7");

    private readonly TextBlock _status = new() { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _branch = new() { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _statusBar = new() { Background = DiffColors.StatusBar, Padding = new Thickness(10, 3) };
    private readonly TreeView _tree = new();
    private readonly TreeView _steps = new();
    private readonly TabControl _tabs = new();
    private readonly AppSettings _settings = AppSettings.Load(AppSettings.DefaultPath);
    private readonly CompareView _compare = new();
    private readonly PartEditor _partEditor = new() { IsVisible = false };
    private readonly ScrollViewer _explanation = new() { Padding = new Thickness(16, 12, 10, 12) };
    private readonly TextBlock _explanationTitle = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _collapseExplanation = CompareView.ArrowButton("M3,10 L8,5 L13,10", "Fold the explanation away to give the chat more room");
    private readonly Grid _guide = new() { RowDefinitions = new RowDefinitions("*,8,*") };
    private readonly GridSplitter _guideSplitter = new() { ResizeDirection = GridResizeDirection.Rows };
    private readonly ChatPane _chat = new();
    private readonly Button _approveShown = new() { Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBox _message = new() { PlaceholderText = "Commit message", TextWrapping = TextWrapping.Wrap, MinHeight = 56 };
    private readonly Button _commit = new() { IsEnabled = false, Classes = { "accent" }, HorizontalAlignment = HorizontalAlignment.Right };

    // As wide as the steps window above it, so a message has room to be written out.
    private readonly StackPanel _commitPanel = new() { Spacing = 6, Margin = new Thickness(12, 8, 12, 0) };

    // Approved pieces by key, kept across reloads until the piece is committed or edited.
    private readonly HashSet<string> _approved = new(StringComparer.Ordinal);
    private readonly List<(Avalonia.Controls.Shapes.Path Mark, IReadOnlyList<ChangePiece> Pieces)> _approvalMarks = [];
    private readonly List<(Border Mark, WalkthroughStep Step, IReadOnlyList<ChangePiece> Pieces)> _stepMarks = [];
    private WalkthroughProgress? _progress;
    private IReadOnlyList<FileChange> _files = [];

    // HEAD against the working folder; without a branch base, the same changes as _files.
    private IReadOnlyList<FileChange> _uncommitted = [];

    // Where the shown files come from: _files, or _uncommitted while a step waiting to be committed is shown.
    private IReadOnlyList<FileChange> _shownFrom = [];
    private string? _lastCommit;
    private string _branchName = "";

    // Set while the branch has commits of its own: its changes since the base show too, committed ones green.
    private BranchBase? _branchBase;

    // What the compare view shows: the files, each with the units shown, and the step they belong to, if any.
    private IReadOnlyList<FileChange> _shown = [];
    private WalkthroughStep? _shownStep;
    private Walkthrough? _walkthrough;
    private FileSystemWatcher? _walkthroughWatcher;
    private string? _suggestedMessage;
    // Saves often come in bursts, so a reload waits until the folder has been quiet briefly.
    private readonly DispatcherTimer _reloadTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };

    private CancellationTokenSource? _loading;

    // A commit walk makes reloads the changes itself; the watcher's reload for it would cancel that one and start over.
    private bool _isCommitting;

    // Then lines without changes to approve were committed on the branch.
    private bool ShowsAgainstTheBase => _branchBase is not null && _shownFrom == _files;
    private FileSystemWatcher? _watcher;
    private CompareRequest _request;
    private string _editedPath = "";

    // A reload rebuilds the lists of changes and steps, passing through selections the reviewer didn't make.
    private bool _isRebuildingLists;
    private Task _latestLoad = Task.CompletedTask;

    public MainWindow(CompareRequest request, string? launchError)
    {
        _request = request;
        Title = $"walk {typeof(MainWindow).Assembly.GetName().Version}";
        Icon = new WindowIcon(typeof(MainWindow).Assembly.GetManifestResourceStream("Walk.App.walk.ico")!);
        Width = 1700;
        Height = 950;
        MinWidth = 900;
        MinHeight = 600;
        FontFamily = AppTheme.Font;
        Content = BuildLayout();

        _chat.Settings = _settings;
        ApplySettings();
        _tabs.SelectedIndex = request.WalkthroughPath is null ? 1 : 0;

        _tree.SelectionChanged += (_, _) => ShowSelection();
        _steps.SelectionChanged += (_, _) => ShowSelection();
        // Chapters stay open, and their chevron reads as a check mark beside the step marks.
        _steps.Styles.Add(new Style(x => x.OfType<TreeViewItem>().Template().OfType<ToggleButton>())
        {
            Setters = { new Setter(IsVisibleProperty, false) },
        });
        _tabs.SelectionChanged += (_, _) => ShowSelection();
        _compare.ViewChanged += (_, _) =>
        {
            _settings.Layout = _compare.DiffLayout;
            _settings.Save();
        };
        _compare.ColorsOf = (path, oldSide) => _shownFrom.FirstOrDefault(file => file.Path == path) is { } file
            ? CodeHighlighting.ColorsOf(file, oldSide)
            : null;
        _compare.ApprovalOf = (path, oldLines, newLines) => ShownPiecesAt(path, oldLines, newLines) is { Count: > 0 } pieces
            ? ApprovalOf(pieces)
            : ShowsAgainstTheBase ? Approval.Committed : null;
        _compare.ArrowClicked += (_, e) =>
        {
            if (_compare.BlockLines(e.Block) is ({ } path, var oldLines, var newLines))
            {
                ToggleApproval(ShownPiecesAt(path, oldLines, newLines));
            }
        };

        _chat.Context = () => DescribeShown(withDiff: true);
        _chat.Location = () => DescribeShown(withDiff: false);
        _chat.SetupRequested += async (_, _) => await OpenSetupAsync(new WalkSkill(WalkSkill.DefaultFolder));
        _compare.AddBeforeTitle(_approveShown);
        _compare.EditRequested += (_, e) => OpenEditor(e.Path, e.Line, e.Column);
        _partEditor.SaveRequested += async (_, _) => await SaveEditAsync();
        _partEditor.CloseRequested += async (_, _) => await CloseEditorAsync();
        Closing += async (_, e) =>
        {
            if (_partEditor.HasUnsavedChanges)
            {
                e.Cancel = true;
                if (await CloseEditorAsync())
                {
                    Close();
                }
            }
        };
        _approveShown.Click += (_, _) => ToggleApproval(ShownPieces());
        _message.TextChanged += (_, _) => RefreshApprovals();
        _commit.Click += async (_, _) => await CommitAsync();
        _reloadTimer.Tick += async (_, _) =>
        {
            _reloadTimer.Stop();
            await ShowAgainAsync();
        };
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        Closed += (_, _) =>
        {
            _reloadTimer.Stop();
            _watcher?.Dispose();
            _walkthroughWatcher?.Dispose();
            _loading?.Cancel();
            _chat.Close();
        };

        Opened += async (_, _) =>
        {
            if (launchError is not null)
            {
                SetStatus(launchError, isError: true);
                return;
            }

            await LoadAsync();
        };
    }

    public TreeView Changes => _tree;

    public TreeView Steps => _steps;

    public TabControl Tabs => _tabs;

    public ChatPane Chat => _chat;

    public ScrollViewer Explanation => _explanation;

    public Button CollapseExplanation => _collapseExplanation;

    public CompareView Compare => _compare;

    public PartEditor PartEditor => _partEditor;

    public TextBlock Branch => _branch;

    public Button ApproveShown => _approveShown;

    public TextBox Message => _message;

    public Button Commit => _commit;

    public TextBlock Status => _status;

    // A rounded panel in the window's theme.
    private static Border Card(Control child, Thickness padding)
    {
        var card = new Border
        {
            Child = child,
            Background = AppTheme.SurfaceBrush,
            BorderBrush = AppTheme.Edge,
            BorderThickness = new Thickness(1),
            CornerRadius = AppTheme.CardCorners,
            Padding = padding,
            ClipToBounds = true,
        };
        Grid.SetColumn(card, Grid.GetColumn(child));
        return card;
    }

    private Control BuildLayout()
    {
        var openFolder = new MenuItem { Header = "_Open Folder…", InputGesture = new KeyGesture(Key.O, Program.CommandKey) };
        var openWalkthrough = new MenuItem { Header = "Open _Walkthrough…" };
        openWalkthrough.Click += async (_, _) => await PickWalkthroughAsync();
        var refresh = new MenuItem { Header = "_Refresh", InputGesture = new KeyGesture(Key.F5) };
        var exit = new MenuItem { Header = "E_xit" };
        openFolder.Click += async (_, _) => await PickFolderAsync();
        refresh.Click += async (_, _) => await LoadAsync();
        exit.Click += (_, _) => Close();
        var approveAll = new MenuItem { Header = "_Approve All Changes", InputGesture = new KeyGesture(Key.A, Program.CommandKey | KeyModifiers.Shift) };
        var clearApprovals = new MenuItem { Header = "_Clear Approvals" };
        approveAll.Click += (_, _) => ToggleApproval(_files.SelectMany(file => file.Pieces).ToList());
        clearApprovals.Click += (_, _) =>
        {
            _approved.Clear();
            RefreshApprovals();
        };
        var menu = new Menu
        {
            Items =
            {
                new MenuItem { Header = "_File", Items = { openFolder, openWalkthrough, refresh, new Separator(), exit } },
                new MenuItem { Header = "_Review", Items = { approveAll, clearApprovals } },
            },
        };

        DockPanel.SetDock(_commit, Dock.Right);
        _commitPanel.Children.Add(_message);
        _commitPanel.Children.Add(_commit);
        _tabs.ItemsSource = new[]
        {
            new TabItem { Header = "Steps", FontSize = 15, MinHeight = 0, Content = Card(_steps, new Thickness(4)) },
            new TabItem { Header = "Changes", FontSize = 15, MinHeight = 0, Content = Card(_tree, new Thickness(4)) },
        };
        var changes = new DockPanel();
        DockPanel.SetDock(_commitPanel, Dock.Bottom);
        changes.Children.Add(_commitPanel);
        changes.Children.Add(_tabs);

        // The step explained above, and the chat about it below, as a reviewer reads and then asks.
        _collapseExplanation.IsEnabled = true;
        _collapseExplanation.Click += (_, _) =>
        {
            _settings.IsExplanationCollapsed = !_settings.IsExplanationCollapsed;
            _settings.Save();
            ShowExplanationFolded();
        };
        var explanationHeader = new DockPanel();
        DockPanel.SetDock(_collapseExplanation, Dock.Right);
        explanationHeader.Children.Add(_collapseExplanation);
        explanationHeader.Children.Add(_explanationTitle);
        var explanationTitleBar = new Border
        {
            Child = explanationHeader,
            Background = AppTheme.RaisedBrush,
            BorderBrush = AppTheme.Edge,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 6, 8, 6),
        };
        var explanationWindow = new DockPanel();
        DockPanel.SetDock(explanationTitleBar, Dock.Top);
        explanationWindow.Children.Add(explanationTitleBar);
        explanationWindow.Children.Add(_explanation);
        var chatWindow = Card(_chat, new Thickness(16, 14));
        Grid.SetRow(_guideSplitter, 1);
        Grid.SetRow(chatWindow, 2);
        _guide.Children.Add(Card(explanationWindow, new Thickness(0)));
        _guide.Children.Add(_guideSplitter);
        _guide.Children.Add(chatWindow);
        Grid.SetColumn(_guide, 4);
        ShowExplanationFolded();

        var compareWindow = Card(new Panel { Children = { _compare, _partEditor } }, new Thickness(0));

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("320,6,*,6,420") };
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns };
        var guideColumnSplitter = new GridSplitter { ResizeDirection = GridResizeDirection.Columns };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(compareWindow, 2);
        Grid.SetColumn(guideColumnSplitter, 3);

        body.Children.Add(changes);
        body.Children.Add(splitter);
        body.Children.Add(compareWindow);
        body.Children.Add(guideColumnSplitter);
        body.Children.Add(_guide);

        var content = new DockPanel { Margin = new Thickness(10, 6, 10, 10) };
        content.Children.Add(body);

        var branch = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                new Avalonia.Controls.Shapes.Path { Data = BranchIcon, Stroke = Brushes.White, StrokeThickness = 1.4, Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center },
                _branch,
            },
        };
        var statusRow = new DockPanel();
        DockPanel.SetDock(branch, Dock.Right);
        statusRow.Children.Add(branch);
        statusRow.Children.Add(_status);
        _statusBar.Child = statusRow;

        var settings = new Button
        {
            Content = new PathIcon { Data = SettingsWindow.GearIcon(), Width = 16, Height = 16 },
            Background = Brushes.Transparent,
            Padding = new Thickness(8, 4),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(settings, "Settings");
        settings.Click += async (_, _) => await OpenSettingsAsync();
        var menuRow = new DockPanel();
        DockPanel.SetDock(settings, Dock.Right);
        menuRow.Children.Add(settings);
        menuRow.Children.Add(menu);

        var root = new DockPanel();
        DockPanel.SetDock(menuRow, Dock.Top);
        DockPanel.SetDock(_statusBar, Dock.Bottom);
        root.Children.Add(menuRow);
        root.Children.Add(_statusBar);
        root.Children.Add(content);
        return root;
    }

    public AppSettings Settings => _settings;

    /// <summary>Shows the setup window in front while the Claude CLI or the /walk skill is missing.</summary>
    public async Task ShowSetupIfNeededAsync(WalkSkill skill)
    {
        if (await SetupWindow.IsNeededAsync(_settings, skill))
        {
            await OpenSetupAsync(skill);
        }
    }

    public async Task OpenSetupAsync(WalkSkill skill)
    {
        await new SetupWindow(_settings, skill).ShowDialog(this);
        ApplySettings();
        ShowSelection();
        await _chat.CheckAsync();
    }

    private async Task OpenSettingsAsync()
    {
        await CreateSettingsWindow(new WalkSkill(WalkSkill.DefaultFolder)).ShowDialog(this);
        await _chat.CheckAsync();
    }

    /// <summary>The settings, applied to the diff as each one changes.</summary>
    public SettingsWindow CreateSettingsWindow(WalkSkill skill)
    {
        var window = new SettingsWindow(_settings, skill);
        window.Changed += (_, _) =>
        {
            ApplySettings();
            ShowSelection();
        };
        return window;
    }

    private void ApplySettings()
    {
        CodeHighlighting.Use(_settings.Theme, _settings.IsXaeStructuredText);
        _compare.ApplyCodeTheme();
        _compare.CodeFontSize = _settings.CodeFontSize;
        TextElement.SetFontSize(_guide, _settings.TextFontSize);
        _compare.DiffLayout = _settings.Layout;
        _compare.ContextLines = _settings.ContextLines;
        _compare.IgnoreWhitespace = _settings.IgnoreWhitespace;
        _partEditor.ApplyCodeTheme(_settings.CodeFontSize);
    }

    private async Task PickFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Open a git repository",
            AllowMultiple = false,
        });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        _request = _request with { RepositoryPath = path };
        await LoadAsync();
    }

    private async Task PickWalkthroughAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a walkthrough",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Walkthrough") { Patterns = ["*.json"] }],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        _request = _request with { WalkthroughPath = path };
        _tabs.SelectedIndex = 0;
        await LoadAsync();
    }

    /// <summary>
    /// Reads the changes again and shows them. A newer load, such as one the folder watcher starts, cancels this one,
    /// so this returns once the newest load is shown.
    /// </summary>
    /// <summary>Reads and shows the changes. Quietly, as after a change on disk, keeps the status until they are shown.</summary>
    public async Task LoadAsync(bool quietly = false)
    {
        var load = _latestLoad = ReadAndShowAsync(quietly);
        await load;
        while (_latestLoad != load)
        {
            load = _latestLoad;
            await load;
        }
    }

    private async Task ReadAndShowAsync(bool quietly)
    {
        var request = _request;
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        if (!GitRepository.IsInRepository(request.RepositoryPath))
        {
            SetStatus("Open a repository with File > Open Folder…");
            return;
        }

        if (!quietly)
        {
            SetStatus("Reading changes…");
        }

        try
        {
            // The splitters parse XML and diff text, so keep that work off the UI thread.
            var (root, branch, branchBase, files, uncommitted) = await Task.Run(() => ReadChangesAsync(request, loading.Token), loading.Token);
            if (loading.IsCancellationRequested)
            {
                return;
            }

            _request = request with { RepositoryPath = root };
            _branchName = branch;
            _branchBase = branchBase;
            _branch.Text = branchBase is null ? branch : $"{branch} · {Count(branchBase.Commits.Count, "commit")} since {branchBase.Branch}";
            ToolTip.SetTip(_branch, branchBase is null ? null : string.Join("\n", branchBase.Commits));
            _chat.Folder = root;
            Watch(root);
            if (request.WalkthroughPath is null && File.Exists(RepositoryData.WalkthroughFor(root)))
            {
                _request = request = _request with { WalkthroughPath = RepositoryData.WalkthroughFor(root) };
                _tabs.SelectedIndex = 0;
            }

            ReadWalkthrough(request.WalkthroughPath, root);
            _chat.Origin = _walkthrough?.Session;
            _progress = request.WalkthroughPath is null
                ? null
                : WalkthroughProgress.Load(RepositoryData.ProgressFor(root), request.WalkthroughPath);
            _approved.IntersectWith(files.SelectMany(file => file.Pieces).Select(piece => piece.Key));
            _uncommitted = uncommitted;

            ShowChanges(files);
            var unitCount = files.Sum(file => file.Units.Count);
            var lastCommit = _lastCommit is null ? "" : $" · committed {_lastCommit}";
            SetStatus($"{files.Count} files, {unitCount} units changed{lastCommit} · watching for changes");
        }
        catch (OperationCanceledException)
        {
        }
        catch (GitException exception)
        {
            SetStatus(exception.Message, isError: true);
        }
    }

    /// <summary>
    /// Reads the walkthrough, if there is one yet. An agent may write or rewrite it while walk is open, so it is read
    /// with every load and watched like the folder: the one named, or else the one /walk writes for the repository,
    /// which walk opens as soon as it is saved.
    /// </summary>
    private void ReadWalkthrough(string? path, string root)
    {
        var watchedPath = path ?? RepositoryData.WalkthroughFor(root);
        WatchWalkthrough(watchedPath);
        var isBeingWritten = path is null || (path == RepositoryData.WalkthroughFor(root) && !File.Exists(path));
        if (isBeingWritten)
        {
            _walkthrough = null;
            return;
        }

        try
        {
            _walkthrough = Walkthrough.Load(path!);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or System.Text.Json.JsonException)
        {
            _walkthrough = null;
            SetStatus($"The walkthrough {path} could not be read: {exception.Message}", isError: true);
        }
    }

    private void WatchWalkthrough(string walkthroughPath)
    {
        var folder = Path.GetDirectoryName(walkthroughPath)!;
        if (_walkthroughWatcher?.Path == folder && _walkthroughWatcher.Filter == Path.GetFileName(walkthroughPath))
        {
            return;
        }

        Directory.CreateDirectory(folder);
        _walkthroughWatcher?.Dispose();
        _walkthroughWatcher = new FileSystemWatcher(folder, Path.GetFileName(walkthroughPath))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName,
            EnableRaisingEvents = true,
        };
        _walkthroughWatcher.Changed += (_, _) => Dispatcher.UIThread.Post(RestartReloadTimer);
        _walkthroughWatcher.Created += (_, _) => Dispatcher.UIThread.Post(RestartReloadTimer);
        _walkthroughWatcher.Deleted += (_, _) => Dispatcher.UIThread.Post(RestartReloadTimer);
        _walkthroughWatcher.Renamed += (_, _) => Dispatcher.UIThread.Post(RestartReloadTimer);
    }

    /// <summary>The uncommitted changes, and on a branch with commits of its own, its changes since its base as well.</summary>
    private static async Task<(string Root, string Branch, BranchBase? Base, IReadOnlyList<FileChange> Files, IReadOnlyList<FileChange> Uncommitted)> ReadChangesAsync(
        CompareRequest request,
        CancellationToken cancellationToken)
    {
        var repository = await GitRepository.OpenAsync(Path.GetFullPath(request.RepositoryPath), cancellationToken);
        var reader = new ChangeReader(repository, TwinCatSplitters.All);
        var branchBase = await repository.BranchBaseAsync(cancellationToken) is { Commits.Count: > 0 } found ? found : null;
        var branch = await repository.CurrentBranchAsync(cancellationToken);
        if (branchBase is null)
        {
            var changes = await reader.ReadUncommittedAsync(stagedOnly: false, [], cancellationToken);
            return (repository.Root, branch, null, changes, changes);
        }

        var (files, uncommitted) = await reader.ReadBranchAsync(branchBase.Commit, cancellationToken);
        return (repository.Root, branch, branchBase, files, uncommitted);
    }

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    private void ShowChanges(IReadOnlyList<FileChange> files)
    {
        _isRebuildingLists = true;
        try
        {
            RebuildLists(files);
        }
        finally
        {
            _isRebuildingLists = false;
        }
    }

    private void RebuildLists(IReadOnlyList<FileChange> files)
    {
        var selected = (_tree.SelectedItem as TreeViewItem)?.Tag as TreeSelection;
        var selectedIndex = _tree.Items.OfType<TreeViewItem>().ToList()
            .FindIndex(item => item == _tree.SelectedItem || item.Items.Contains(_tree.SelectedItem));
        TreeViewItem? reselect = null;
        _files = files;
        _approvalMarks.Clear();
        _tree.Items.Clear();

        foreach (var file in files)
        {
            var fileItem = new TreeViewItem
            {
                Header = ItemHeader(file.Change, Path.GetFileName(file.Path), FileDetail(file), file.Pieces),
                Tag = new TreeSelection(file, null),
                IsExpanded = true,
            };

            var showUnits = file.Units is not [{ Name: WholeFileSplitter.UnitName }];
            foreach (var unit in showUnits ? file.Units : [])
            {
                var unitItem = new TreeViewItem
                {
                    Header = ItemHeader(
                        unit.Change,
                        $"{unit.Kind} {CompareRows.WithoutOwner(unit.Name)}",
                        UnitDetail(unit),
                        file.Pieces.Where(piece => piece.Touches(unit.OldLines, unit.NewLines)).ToList()),
                    Tag = new TreeSelection(file, unit),
                };
                fileItem.Items.Add(unitItem);
                if (selected is not null && selected.Matches(file, unit))
                {
                    reselect = unitItem;
                }
            }

            _tree.Items.Add(fileItem);
            if (reselect is null && selected is { Unit: null } && selected.Matches(file, null))
            {
                reselect = fileItem;
            }
        }

        ShowSteps();
        RefreshApprovals();
        if (reselect is not null)
        {
            _tree.SelectedItem = reselect;
        }
        else if (_tree.Items.Count > 0)
        {
            // A file that was just committed is gone; the one after it takes its place.
            _tree.SelectedItem = _tree.Items[Math.Clamp(selectedIndex, 0, _tree.Items.Count - 1)];
        }
        else
        {
            _compare.Clear();
        }
    }

    private void ShowSteps()
    {
        var selectedId = ((_steps.SelectedItem as TreeViewItem)?.Tag as WalkthroughStep)?.Id;
        TreeViewItem? reselect = null;
        TreeViewItem? firstUnfinished = null;
        _steps.Items.Clear();
        _stepMarks.Clear();
        if (_walkthrough is null)
        {
            _steps.Items.Add(new TreeViewItem { Header = new TextBlock { Text = "No walkthrough yet. /walk in Claude Code writes one, and it shows here once saved. File > Open Walkthrough… opens another.", Foreground = DiffColors.Muted, TextWrapping = TextWrapping.Wrap } });
            return;
        }

        var number = 0;
        foreach (var chapter in _walkthrough.Chapters)
        {
            var chapterItem = new TreeViewItem
            {
                Header = new TextBlock { Text = chapter.Title, FontWeight = FontWeight.SemiBold },
                IsExpanded = true,
            };
            foreach (var step in chapter.Steps)
            {
                var (from, files) = ViewOf(step);
                var pieces = StepPieces(step, files, from);
                var mark = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1.5), VerticalAlignment = VerticalAlignment.Center };
                // As many changes as Previous and Next page through once the step is open.
                var rows = CompareRows.ForFiles(files, _compare.IgnoreWhitespace);
                var changes = CompareRows.ChangeStarts(rows).Count(start =>
                    CompareRows.FileLines(rows, start) is ({ } path, var oldLines, var newLines) && PiecesAt(from, path, oldLines, newLines).Intersect(pieces).Any());
                var count = new TextBlock
                {
                    Text = changes switch { 0 => "", 1 => "1 change", _ => $"{changes} changes" },
                    Foreground = DiffColors.Muted,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                _stepMarks.Add((mark, step, pieces));
                var commits = _progress?.Of(step.Id).Commits ?? [];
                var header = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Children =
                    {
                        mark,
                        new TextBlock { Text = $"{++number}", Foreground = DiffColors.Muted, MinWidth = 18, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = step.Title, VerticalAlignment = VerticalAlignment.Center },
                        count,
                        new TextBlock
                        {
                            Text = commits.Count > 0 ? $"committed {string.Join(", ", commits)}" : "",
                            Foreground = DiffColors.Muted,
                            VerticalAlignment = VerticalAlignment.Center,
                        },
                    },
                };
                var stepItem = new TreeViewItem { Header = header, Tag = step };
                chapterItem.Items.Add(stepItem);
                if (step.Id == selectedId)
                {
                    reselect = stepItem;
                }

                var isFinished = pieces.Count == 0 && (commits.Count > 0 || _progress?.Of(step.Id).IsRead == true);
                firstUnfinished ??= isFinished ? null : stepItem;
            }

            _steps.Items.Add(chapterItem);
        }

        // A review picks up where it was left: the step shown before, else the first one not yet done.
        _steps.SelectedItem = reselect ?? firstUnfinished;
    }

    private static string FileDetail(FileChange file)
    {
        var folder = Path.GetDirectoryName(file.Path)?.Replace('\\', '/') ?? "";
        return file.OldPath is null ? folder : $"{folder}  from {file.OldPath}";
    }

    private static string UnitDetail(UnitChange unit)
    {
        var (inserted, deleted) = ChangeText.CountLines(unit);
        var counts = inserted + deleted > 0 ? $"+{inserted} -{deleted}" : "";
        return unit.OldName is null ? counts : $"was {CompareRows.WithoutOwner(unit.OldName)}  {counts}";
    }

    // Under its file, FB_Conveyor.UpdateSpeed reads better as UpdateSpeed.
    private StackPanel ItemHeader(ChangeKind change, string text, string detail, IReadOnlyList<ChangePiece> pieces)
    {
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = ChangeText.Symbol(change), Foreground = DiffColors.Marker(change), FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center },
                new TextBlock { Text = detail, Foreground = DiffColors.Muted, VerticalAlignment = VerticalAlignment.Center },
            },
        };

        AddApprovalMark(header, pieces);
        return header;
    }

    // A check or a dash in front of the item, once any of its pieces is approved, and a check when it was committed on the branch.
    private void AddApprovalMark(StackPanel header, IReadOnlyList<ChangePiece> pieces)
    {
        if (pieces.Count > 0 || _branchBase is not null)
        {
            var mark = new Avalonia.Controls.Shapes.Path { Width = 14, Height = 14, StrokeThickness = 1.8, VerticalAlignment = VerticalAlignment.Center };
            _approvalMarks.Add((mark, pieces));
            header.Children.Insert(0, mark);
        }
    }

    private static IReadOnlyList<ChangePiece> PiecesAt(IReadOnlyList<FileChange> from, string path, IReadOnlyList<LineSpan> oldLines, IReadOnlyList<LineSpan> newLines) =>
        from.FirstOrDefault(file => file.Path == path)?.Pieces.Where(piece => piece.Touches(oldLines, newLines)).ToList() ?? [];

    /// <summary>The pieces of the given files, or only those on their units where a file shows only some of them.</summary>
    private static IReadOnlyList<ChangePiece> PiecesOf(IEnumerable<FileChange> shownFiles, IReadOnlyList<FileChange> from) => shownFiles
        .SelectMany(shown => from.FirstOrDefault(file => file.Path == shown.Path) is not { } file ? []
            : shown.Units.Count == file.Units.Count ? file.Pieces
            : file.Pieces.Where(piece => shown.Units.Any(unit => piece.Touches(unit.OldLines, unit.NewLines))))
        .Distinct()
        .ToList();

    // Other steps' changes in the methods a step shows are theirs to approve.
    private IReadOnlyList<ChangePiece> StepPieces(WalkthroughStep step, IReadOnlyList<FileChange> shownFiles, IReadOnlyList<FileChange> from) => shownFiles
        .SelectMany(shown => from.FirstOrDefault(file => file.Path == shown.Path) is { } file
            ? _walkthrough!.PiecesOf(step, file, PiecesOf([shown], from))
            : [])
        .ToList();

    private IReadOnlyList<ChangePiece> ShownPieces() => _shownStep is { } step ? StepPieces(step, _shown, _shownFrom) : PiecesOf(_shown, _shownFrom);

    private IReadOnlyList<ChangePiece> ShownPiecesAt(string path, IReadOnlyList<LineSpan> oldLines, IReadOnlyList<LineSpan> newLines) =>
        PiecesAt(_shownFrom, path, oldLines, newLines).Intersect(ShownPieces()).ToList();

    // Approves the pieces, or takes the approval back when all of them were approved already.
    private void ToggleApproval(IReadOnlyList<ChangePiece> pieces)
    {
        var keys = pieces.Select(piece => piece.Key).ToList();
        if (keys.All(_approved.Contains))
        {
            _approved.ExceptWith(keys);
        }
        else
        {
            _approved.UnionWith(keys);
        }

        RefreshApprovals();
    }

    // A status, not a control: green once the step is done, gray while only part of it is, and empty before.
    // Green once a step is done; amber while its approved changes wait to be committed.
    private static void ShowStepStatus(Border mark, Approval status, bool awaitsCommit)
    {
        var done = awaitsCommit ? DiffColors.ApprovedNotCommitted : DiffColors.ApprovedButton;
        mark.Tag = status;
        mark.Background = status switch
        {
            Approval.Fully => done,
            Approval.Partly => DiffColors.Muted,
            _ => null,
        };
        mark.BorderBrush = status == Approval.Fully ? done : DiffColors.Muted;
    }

    private Approval ApprovalOf(IReadOnlyList<ChangePiece> pieces)
    {
        var approved = pieces.Count(piece => _approved.Contains(piece.Key));
        return approved == pieces.Count ? Approval.Fully : approved == 0 ? Approval.None : Approval.Partly;
    }

    private void RefreshApprovals()
    {
        foreach (var (mark, pieces) in _approvalMarks)
        {
            var approval = pieces.Count == 0 ? Approval.Committed : ApprovalOf(pieces);
            (mark.Data, mark.Stroke) = approval switch
            {
                Approval.Fully or Approval.Committed => (ApprovedMark, DiffColors.ApprovedEdge),
                Approval.Partly => (PartlyApprovedMark, DiffColors.PartlyApproved),
                _ => (null, null),
            };
            ToolTip.SetTip(mark, approval switch
            {
                Approval.Fully => "approved",
                Approval.Partly => "partly approved",
                Approval.Committed => "committed on the branch",
                _ => null,
            });
        }

        foreach (var (mark, step, pieces) in _stepMarks)
        {
            var commits = _progress?.Of(step.Id).Commits ?? [];
            var isCommitted = pieces.Count == 0 && (commits.Count > 0 || _branchBase is not null);
            var status = pieces.Count > 0
                ? ApprovalOf(pieces) switch
                {
                    Approval.Fully => Approval.Fully,
                    Approval.None when commits.Count == 0 => Approval.None,
                    _ => Approval.Partly,
                }
                : isCommitted || _progress?.Of(step.Id).IsRead == true ? Approval.Fully : Approval.None;
            ShowStepStatus(mark, status, awaitsCommit: pieces.Count > 0);
            ToolTip.SetTip(mark, (pieces.Count, status) switch
            {
                _ when isCommitted && commits.Count == 0 => "Committed on the branch",
                _ when isCommitted => $"Committed {string.Join(", ", commits)}",
                (> 0, Approval.Fully) => "All approved, not committed yet",
                (> 0, Approval.Partly) when commits.Count > 0 => "Partly committed",
                (> 0, Approval.Partly) => "Partly approved",
                (> 0, _) => "Not approved yet",
                (_, Approval.Fully) => "Read",
                _ => "Nothing to approve; opening it marks it read",
            });
        }

        var shown = ShownPieces();
        _approveShown.IsVisible = shown.Count > 0;
        _approveShown.Content = ApprovalOf(shown) == Approval.Fully ? "Unapprove all" : "Approve all";
        SuggestMessage();
        _compare.RefreshApprovals();

        var approvedCount = _files.Sum(file => file.Pieces.Count(piece => _approved.Contains(piece.Key)));
        _commit.Content = approvedCount == 0 ? "Commit" : $"Commit {approvedCount} approved";
        _commit.IsEnabled = approvedCount > 0 && !string.IsNullOrWhiteSpace(_message.Text);
    }

    /// <summary>
    /// Fills in the commit message while the reviewer has not written their own: a step's title, or else what the
    /// approved changes do. A step already committed has used its title, so changes made to it since are named instead.
    /// </summary>
    private void SuggestMessage()
    {
        if (!string.IsNullOrWhiteSpace(_message.Text) && _message.Text != _suggestedMessage)
        {
            return;
        }

        _message.Text = _suggestedMessage = _shownStep is { } step && _progress?.Of(step.Id).Commits.Count is not > 0
            ? CommitMessage.FromTitle(step.Title)
            : CommitMessage.Suggest(ApprovedChanges());
    }

    /// <summary>Each approved object with its file; a file without objects is listed on its own.</summary>
    private List<(FileChange File, UnitChange? Unit)> ApprovedChanges() => _files
        .Select(file => (File: file, Pieces: file.Pieces.Where(piece => _approved.Contains(piece.Key)).ToList()))
        .Where(file => file.Pieces.Count > 0)
        .SelectMany(file => file.File.Units
            .Where(unit => file.Pieces.Any(piece => piece.Touches(unit.OldLines, unit.NewLines)))
            .Select(unit => (file.File, (UnitChange?)unit))
            .DefaultIfEmpty((file.File, null)))
        .ToList();

    /// <summary>Commits the approved changes, leaving the files on disk and everything not approved as they are.</summary>
    public async Task CommitAsync()
    {
        if (!_commit.IsEffectivelyEnabled)
        {
            return;
        }

        var (root, files, keys, message) = (_request.RepositoryPath, _files, _approved.ToHashSet(StringComparer.Ordinal), _message.Text!.Trim());
        var step = _shownStep;
        // A commit made on a step belongs to it; one made under Changes, to every step whose changes it takes.
        var coveredSteps = step is not null
            ? [step.Id]
            : _stepMarks
                .Where(stepMark => stepMark.Pieces.Any(piece => keys.Contains(piece.Key)))
                .Select(stepMark => stepMark.Step.Id)
                .ToList();
        _commitPanel.IsEnabled = false;
        _isCommitting = true;
        SetStatus("Committing…");
        try
        {
            var commit = await Task.Run(async () =>
            {
                var repository = await GitRepository.OpenAsync(root, CancellationToken.None);
                var committer = new StepCommitter(repository, new ChangeReader(repository, TwinCatSplitters.All));
                return await committer.CommitAsync(files, keys, message, CancellationToken.None);
            });
            _lastCommit = $"{commit} {message}";
            _message.Text = "";
            foreach (var id in coveredSteps)
            {
                _progress?.AddCommit(id, commit);
            }

            await LoadAsync();
            if (step is not null)
            {
                SelectStepAfter(step);
            }
        }
        catch (GitException exception)
        {
            SetStatus(exception.Message, isError: true);
            RefreshApprovals();
        }
        finally
        {
            _isCommitting = false;
            _commitPanel.IsEnabled = true;
        }
    }

    /// <summary>
    /// The changes a step shows and where they come from. One waiting to be committed shows them against the last
    /// commit, as /walk describes it; against the branch base, the branch's own new lines would swallow them.
    /// </summary>
    private (IReadOnlyList<FileChange> From, IReadOnlyList<FileChange> Files) ViewOf(WalkthroughStep step)
    {
        var uncommitted = step.Pick(_uncommitted);
        var waitsForCommit = StepPieces(step, uncommitted, _uncommitted).Count > 0;
        return waitsForCommit ? (_uncommitted, uncommitted) : (_files, step.Pick(_files, _progress?.Of(step.Id).Commits.Count > 0));
    }

    // Once a step is committed, the review moves on to the next one.
    private void SelectStepAfter(WalkthroughStep step)
    {
        var items = _steps.Items.OfType<TreeViewItem>().SelectMany(chapter => chapter.Items.OfType<TreeViewItem>()).ToList();
        var index = items.FindIndex(item => (item.Tag as WalkthroughStep)?.Id == step.Id);
        if (index >= 0 && index + 1 < items.Count)
        {
            _steps.SelectedItem = items[index + 1];
        }
    }

    // On the Steps tab a selected step is shown; otherwise the file or unit selected under Changes.
    private void ShowSelection()
    {
        if (_tabs.SelectedIndex == 0 && (_steps.SelectedItem as TreeViewItem)?.Tag is WalkthroughStep step)
        {
            ShowStep(step);
        }
        else if ((_tree.SelectedItem as TreeViewItem)?.Tag is TreeSelection selection)
        {
            ShowFile(selection.File, selection.Unit);
        }
        else
        {
            (_shown, _shownStep, _shownFrom) = ([], null, _files);
            _compare.Show("", []);
            ShowExplanation(null);
        }

        RefreshApprovals();
        var editsAnotherFile = !_isRebuildingLists && _partEditor.Part is not null && !_shown.Any(file => file.Path == _editedPath);
        if (editsAnotherFile && _partEditor.HasUnsavedChanges)
        {
            SetStatus($"Save or close your edit of {_partEditor.Title} to see the diff");
        }
        else if (editsAnotherFile)
        {
            HideEditor();
        }
    }

    /// <summary>Opens the part on a line of a working file in place of the diff, if it can be edited.</summary>
    private void OpenEditor(string path, int line, int column)
    {
        var splitter = ChangeReader.SplitterFor(TwinCatSplitters.All, path);
        EditedPart? part;
        try
        {
            part = PartEdit.At(Path.Combine(_request.RepositoryPath, path), splitter, line);
        }
        catch (IOException exception)
        {
            SetStatus(exception.Message, isError: true);
            return;
        }

        if (part is null)
        {
            SetStatus("walk can't edit this line", isError: true);
            return;
        }

        var title = part.UnitName == WholeFileSplitter.UnitName
            ? Path.GetFileName(path)
            : $"{part.UnitKind} {part.UnitName} · {CompareRows.PartLabel(part.UnitKind, part.PartName)}";
        _editedPath = path;
        var baseText = BaseTextOf(path, part);
        _partEditor.ShowsBase = _compare.DiffLayout == DiffLayout.SideBySide && baseText.Length > 0;
        _partEditor.Open(part, splitter, title, baseText, line, column);
        (_compare.IsVisible, _partEditor.IsVisible) = (false, true);
    }

    // The part as it was before the change under review, or as it is now when the part didn't change.
    private string BaseTextOf(string path, EditedPart part) => _shownFrom
        .Where(file => file.Path == path)
        .SelectMany(file => file.Units)
        .Where(unit => unit.Kind == part.UnitKind && unit.Name == part.UnitName)
        .SelectMany(unit => unit.Parts)
        .FirstOrDefault(change => change.Name == part.PartName)?.OldText ?? part.Text;

    private async Task SaveEditAsync()
    {
        PartSaveResult result;
        try
        {
            result = _partEditor.Save();
        }
        catch (IOException exception)
        {
            SetStatus(exception.Message, isError: true);
            return;
        }

        if (result == PartSaveResult.Saved)
        {
            await ShowAgainAsync();
        }
    }

    /// <summary>Goes back to the diff, asking first about unsaved changes.</summary>
    /// <returns>Whether the editor closed; it stays open when the reviewer cancels or the save fails.</returns>
    private async Task<bool> CloseEditorAsync()
    {
        if (_partEditor.HasUnsavedChanges)
        {
            var answer = await ChoiceDialog.AskAsync(this, $"Save your changes to {_partEditor.Title}?", SaveAnswer, DiscardAnswer, "Cancel");
            if (answer == SaveAnswer)
            {
                await SaveEditAsync();
            }

            var keepsEdits = answer != DiscardAnswer && _partEditor.HasUnsavedChanges;
            if (keepsEdits)
            {
                return false;
            }
        }

        HideEditor();
        return true;
    }

    private void HideEditor()
    {
        var line = _partEditor.FileLine;
        _partEditor.Close();
        (_partEditor.IsVisible, _compare.IsVisible) = (false, true);
        _compare.GoTo(_editedPath, line);
        _compare.NewEditor.TextArea.Focus();
    }

    private void ShowFile(FileChange file, UnitChange? unit)
    {
        (_shown, _shownStep, _shownFrom) = ([unit is null ? file : file with { Units = [unit] }], null, _files);
        // The tree already says which file this is, and its rows name each method.
        _compare.Show("", CompareRows.ForFile(_shown[0], _compare.IgnoreWhitespace));
        ShowExplanation(null);
    }

    private void ShowStep(WalkthroughStep step)
    {
        var (from, files) = ViewOf(step);
        (_shown, _shownStep, _shownFrom) = (files, step, from);
        if (StepPieces(step, files, from).Count == 0)
        {
            _progress?.MarkRead(step.Id);
        }

        // The step's title is already in the list of steps and above its explanation.
        _compare.Show("", CompareRows.ForFiles(files, _compare.IgnoreWhitespace));
        ShowExplanation(step);

        // Each reviewed step becomes its own commit, so the step's title is a good start for the message.
        SuggestMessage();
    }

    private int StepNumber(WalkthroughStep step) => (_walkthrough?.Steps.ToList().IndexOf(step) ?? -1) + 1;

    // Folded, the explanation keeps only its title bar and the chat takes the rest of the column.
    private void ShowExplanationFolded()
    {
        var isFolded = _settings.IsExplanationCollapsed;
        _explanation.IsVisible = _guideSplitter.IsVisible = !isFolded;
        _guide.RowDefinitions[0].Height = isFolded ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        ((Avalonia.Controls.Shapes.Path)_collapseExplanation.Content!).Data = Geometry.Parse(isFolded ? "M3,6 L8,11 L13,6" : "M3,10 L8,5 L13,10");
        ToolTip.SetTip(_collapseExplanation, isFolded ? "Show the explanation again" : "Fold the explanation away to give the chat more room");
    }

    private void ShowExplanation(WalkthroughStep? step)
    {
        var panel = new StackPanel { Spacing = 10 };
        if (step is not null)
        {
            _explanationTitle.Text = $"{StepNumber(step)}. {step.Title}";
            panel.Children.Add(Markdown.Render(step.Explain));
            if (!string.IsNullOrWhiteSpace(step.Check))
            {
                panel.Children.Add(Markdown.Render($"### What to check\n\n{step.Check}"));
            }
        }
        else if (_walkthrough is not null)
        {
            _explanationTitle.Text = _walkthrough.Title;
            panel.Children.Add(Markdown.Render(_walkthrough.Overview));
        }
        else
        {
            _explanationTitle.Text = "Getting started";
            panel.Children.Add(Markdown.Render(
                "Open a walkthrough with **File > Open Walkthrough…** to review the changes step by step, or pick a file under **Changes** and ask about it below."));
        }

        _explanation.Content = panel;
        _explanation.Offset = default;
    }

    private const int MaxContextDiff = 40_000;

    /// <summary>What is on screen, as the chat tells Claude about it.</summary>
    private string DescribeShown(bool withDiff)
    {
        var text = new StringWriter();
        text.WriteLine(ShowsAgainstTheBase
            ? $"Repository {_request.RepositoryPath} on branch {_branchName}; the diff is where it left {_branchBase!.Branch} against the working folder: the changes committed on the branch, then the uncommitted ones."
            : $"Repository {_request.RepositoryPath} on branch {_branchName}; the diff is HEAD against the working folder.");
        if (_shownStep is { } step)
        {
            text.WriteLine($"Walkthrough \"{_walkthrough?.Title}\", step {StepNumber(step)}: {step.Title}");
            text.WriteLine(step.Explain.Trim());
            if (!string.IsNullOrWhiteSpace(step.Check))
            {
                text.WriteLine("What to check:");
                text.WriteLine(step.Check.Trim());
            }
        }
        else
        {
            text.WriteLine($"Looking at {string.Join(", ", _shown.Select(ChangeText.DescribePath))}");
        }

        if (!withDiff)
        {
            return text.ToString();
        }

        var diff = new StringWriter();
        new ChangeWriter(diff, useColor: false).WriteDetails(_shown);
        text.WriteLine(diff.GetStringBuilder().Length <= MaxContextDiff
            ? diff.ToString()
            : diff.ToString()[..MaxContextDiff] + "\n… (the diff goes on; read the files for the rest)");
        return text.ToString();
    }

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key, e.KeyModifiers)
        {
            case (Key.F7, KeyModifiers.Shift):
                e.Handled = true;
                if (_partEditor.IsVisible)
                {
                    _partEditor.PreviousChange();
                }
                else
                {
                    _compare.PreviousChange();
                }

                break;
            case (Key.F7, _):
                e.Handled = true;
                if (_partEditor.IsVisible)
                {
                    _partEditor.NextChange();
                }
                else
                {
                    _compare.NextChange();
                }

                break;
            case (Key.F5, _):
                e.Handled = true;
                await LoadAsync();
                break;
            case (Key.O, var modifiers) when modifiers == Program.CommandKey:
                e.Handled = true;
                await PickFolderAsync();
                break;
            case (Key.A, var modifiers) when modifiers == (Program.CommandKey | KeyModifiers.Shift):
                e.Handled = true;
                ToggleApproval(_files.SelectMany(file => file.Pieces).ToList());
                break;
            case (Key.Enter, var modifiers) when modifiers == Program.CommandKey:
                e.Handled = true;
                await CommitAsync();
                break;
        }
    }


    // Reads the changes again with the caret and scroll kept.
    private async Task ShowAgainAsync()
    {
        _compare.KeepPlace();
        try
        {
            await LoadAsync(quietly: true);
        }
        finally
        {
            _compare.ForgetPlace();
        }
    }

    private void SetStatus(string text, bool isError = false)
    {
        _status.Text = text;
        _statusBar.Background = isError ? DiffColors.StatusBarError : DiffColors.StatusBar;
    }

    private void Watch(string root)
    {
        if (_watcher is null || !string.Equals(_watcher.Path, root, StringComparison.OrdinalIgnoreCase))
        {
            _watcher?.Dispose();
            _watcher = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                EnableRaisingEvents = true,
            };
            _watcher.Changed += OnFolderChanged;
            _watcher.Created += OnFolderChanged;
            _watcher.Deleted += OnFolderChanged;
            _watcher.Renamed += OnFolderChanged;
        }

    }

    private void OnFolderChanged(object sender, FileSystemEventArgs e)
    {
        var relativePath = _watcher is null ? "" : Path.GetRelativePath(_watcher.Path, e.FullPath);
        // A folder's own timestamp changes whenever a file in it does; that file's event is enough.
        if (_watcher is null
            || !AffectsChanges(relativePath)
            || (e.ChangeType == WatcherChangeTypes.Changed && Directory.Exists(e.FullPath)))
        {
            return;
        }

        var isNewCommit = relativePath == Path.Combine(".git", "logs", "HEAD");
        Dispatcher.UIThread.Post(() =>
        {
            var isWalksOwnCommit = isNewCommit && _isCommitting;
            if (!isWalksOwnCommit)
            {
                RestartReloadTimer();
            }
        });
    }

    private void RestartReloadTimer()
    {
        _reloadTimer.Stop();
        _reloadTimer.Start();
    }

    /// <summary>
    /// Inside .git, only a commit or checkout (logged in logs/HEAD) matters.
    /// Build output is ignored, and so are the temporary files XAE keeps rewriting while a project is open, such as
    /// falcon.~u.
    /// </summary>
    private static bool AffectsChanges(string relativePath)
    {
        var segments = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (segments[0] == ".git")
        {
            return segments is [_, "logs", "HEAD"];
        }

        return !segments.Any(segment => IgnoredFolders.Contains(segment, StringComparer.OrdinalIgnoreCase))
            && !segments[^1].Contains(".~", StringComparison.Ordinal)
            && !segments[^1].EndsWith('~');
    }

    private sealed record TreeSelection(FileChange File, UnitChange? Unit)
    {
        public bool Matches(FileChange file, UnitChange? unit) =>
            string.Equals(File.Path, file.Path, StringComparison.Ordinal)
            && string.Equals(Unit?.Name, unit?.Name, StringComparison.Ordinal);
    }
}
