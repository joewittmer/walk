using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using Walk.Core;

namespace Walk.App;

/// <summary>
/// Edits one part of a working file, such as a method's body, in place of the diff. It holds the part's own text,
/// not the diff's, so typing changes nothing else, and its undo history lasts through saves until it closes. Side by
/// side, the part as the diff's old side has it stays beside the editor, and both mark how they differ.
/// </summary>
public sealed class PartEditor : DockPanel
{
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _state = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0) };
    private readonly Button _save = CompareView.ArrowButton("M2.5,2.5 H11 L13.5,5 V13.5 H2.5 Z M5,2.5 V6 H10 V2.5 M5,13.5 V9.5 H11 V13.5", "");
    private readonly Button _undo = CompareView.ArrowButton("M6,3 L3,6 L6,9 M3,6 H10 A3.5,3.5 0 0 1 10,13 H7", "");
    private readonly Button _redo = CompareView.ArrowButton("M10,3 L13,6 L10,9 M13,6 H6 A3.5,3.5 0 0 0 6,13 H9", "");
    private readonly Button _previous = CompareView.ArrowButton("M3,10 L8,5 L13,10", "Previous change (Shift+F7)");
    private readonly Button _next = CompareView.ArrowButton("M3,6 L8,11 L13,6", "Next change (F7)");
    private readonly Button _revert = CompareView.ArrowButton("M4.5,4.5 A5,5 0 1 1 3,8.5 M4.5,1.5 V4.5 H7.5", "Replace the text with the old side's, as one step you can undo");
    private readonly Button _reload = new() { Content = "Reload", IsVisible = false };
    private readonly Button _done = new() { Content = "Done" };
    private readonly TextEditor _editor;
    private readonly TextEditor _base;
    private readonly ChangeMargin _newMarks = new();
    private readonly ChangeMargin _oldMarks = new();
    private readonly Dictionary<int, IReadOnlyList<CodeColor>> _colors = [];
    private readonly Dictionary<int, IReadOnlyList<CodeColor>> _baseColors = [];
    private EditChanges _changes = EditChanges.None;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private IFileSplitter _splitter = WholeFileSplitter.Instance;
    private string _baseText = "";

    public PartEditor()
    {
        _editor = CreateEditor(_newMarks, _colors, () => _changes.New);
        _base = CreateEditor(_oldMarks, _baseColors, () => _changes.Old);
        _base.IsReadOnly = true;
        _base.Margin = new Thickness(0, 0, 4, 0);
        _editor.TextArea.Caret.PositionChanged += (_, _) => ShowButtons();
        _editor.TextChanged += (_, _) =>
        {
            _refresh.Stop();
            _refresh.Start();
        };
        _refresh.Tick += (_, _) =>
        {
            _refresh.Stop();
            Refresh();
        };
        _save.Click += (_, _) => SaveRequested?.Invoke(this, EventArgs.Empty);
        _undo.Click += (_, _) => _editor.Undo();
        _redo.Click += (_, _) => _editor.Redo();
        _previous.Click += (_, _) => PreviousChange();
        _next.Click += (_, _) => NextChange();
        _revert.Click += (_, _) => Revert();
        _reload.Click += (_, _) => Reload();
        _done.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        ToolTip.SetTip(_save, $"Save ({KeyName}+S)");
        ToolTip.SetTip(_undo, $"Undo ({KeyName}+Z)");
        ToolTip.SetTip(_redo, $"Redo ({KeyName}+Y)");
        ToolTip.SetTip(_reload, "Replace your edits with the file as it is now");
        ToolTip.SetTip(_done, "Go back to the diff (Esc)");
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children = { _state, _reload, _save, _undo, _redo, Separator(), _previous, _next, Separator(), _revert, Separator(), _done },
        };
        var header = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);
        header.Children.Add(_title);
        var titleBar = new Border
        {
            Child = header,
            Background = AppTheme.RaisedBrush,
            BorderBrush = AppTheme.Edge,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 4),
        };
        SetDock(titleBar, Dock.Top);
        Children.Add(titleBar);
        Grid.SetColumn(_editor, 1);
        Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), Children = { _base, _editor } });
        ApplyCodeTheme(AppSettings.DefaultCodeFontSize);
    }

    public event EventHandler? SaveRequested;

    public event EventHandler? CloseRequested;

    public EditedPart? Part { get; private set; }

    public TextEditor Editor => _editor;

    /// <summary>The part as the diff's old side has it, shown beside the editor side by side.</summary>
    public TextEditor Base => _base;

    public bool ShowsBase
    {
        get => _base.IsVisible;
        set
        {
            _base.IsVisible = value;
            Grid.SetColumn(_editor, value ? 1 : 0);
            Grid.SetColumnSpan(_editor, value ? 1 : 2);
        }
    }

    public string Title => _title.Text ?? "";

    public string State => _state.Text ?? "";

    public IReadOnlyDictionary<int, RowKind> ChangedLines => _changes.New.Lines;

    /// <summary>Whether the text differs from the file as last opened, saved or reloaded; undoing back to it counts as no change.</summary>
    public bool HasUnsavedChanges => Part is not null && !_editor.Document.UndoStack.IsOriginalFile;

    /// <summary>The line of the file the caret is on.</summary>
    public int FileLine => (Part?.FirstLine ?? 1) + _editor.TextArea.Caret.Line - 1;

    private static string KeyName => Program.CommandKey == KeyModifiers.Meta ? "Cmd" : "Ctrl";

    // An editor types the line ending it sees elsewhere in the text, or the system's into a single line.
    private string Text => _editor.Text.Replace("\r\n", "\n", StringComparison.Ordinal);

    public void ApplyCodeTheme(double fontSize)
    {
        foreach (var editor in new[] { _base, _editor })
        {
            editor.FontSize = fontSize;
            editor.Background = CodeHighlighting.CodeBackground;
            editor.Foreground = CodeHighlighting.CodeText;
            editor.LineNumbersForeground = CodeHighlighting.LineNumbers;
        }

        if (Part is not null)
        {
            Refresh();
        }
    }

    /// <summary>Opens a part with the caret on a line of its file, its changes marked against the base.</summary>
    public void Open(EditedPart part, IFileSplitter splitter, string title, string baseText, int fileLine, int column)
    {
        (Part, _splitter, _baseText) = (part, splitter, baseText);
        _title.Text = title;
        _reload.IsVisible = false;
        _editor.Document = new TextDocument(part.Text);
        _base.Document = new TextDocument(baseText);
        Recolor(_baseColors, baseText);
        var line = Math.Clamp(fileLine - part.FirstLine + 1, 1, _editor.Document.LineCount);
        _editor.TextArea.Caret.Position = new TextViewPosition(line, Math.Min(column, _editor.Document.GetLineByNumber(line).Length + 1));
        Refresh();

        // An editor shown for the first time joins the window only when it is next laid out.
        Dispatcher.UIThread.Post(
            () =>
            {
                _editor.ScrollToLine(line);
                _base.ScrollToLine(Math.Min(line, _base.Document.LineCount));
                _editor.TextArea.Focus();
            },
            DispatcherPriority.Loaded);
    }

    public PartSaveResult Save()
    {
        var (result, saved) = PartEdit.Save(Part!, _splitter, Text);
        if (result == PartSaveResult.Saved)
        {
            Part = saved;
            _editor.Document.UndoStack.MarkAsOriginalFile();
        }

        _reload.IsVisible = result == PartSaveResult.ChangedOnDisk;
        ShowState(result switch
        {
            PartSaveResult.ChangedOnDisk => "The file changed outside walk, so this wasn't saved",
            PartSaveResult.CannotHoldText => "Not saved: TwinCAT can't keep ]]> in code",
            _ => null,
        });
        return result;
    }

    public void Close()
    {
        Part = null;
        _refresh.Stop();
        _editor.Document = new TextDocument();
        _base.Document = new TextDocument();
    }

    /// <summary>Replaces the text with the old side's, as one step that can be undone; nothing is written until a save.</summary>
    public void Revert() => _editor.Document.Text = _baseText;

    public void NextChange() => GoToLine(_changes.Starts.FirstOrDefault(start => start > _editor.TextArea.Caret.Line));

    public void PreviousChange() => GoToLine(_changes.Starts.LastOrDefault(start => start < _editor.TextArea.Caret.Line));

    private void GoToLine(int line)
    {
        if (line > 0)
        {
            line = Math.Min(line, _editor.Document.LineCount);
            _editor.TextArea.Caret.Position = new TextViewPosition(line, 1);
            _editor.ScrollToLine(line);
            _base.ScrollToLine(Math.Min(line, _base.Document.LineCount));
        }
    }

    /// <summary>Replaces the text with the part as the file now has it, as one step that can be undone.</summary>
    private void Reload()
    {
        if (PartEdit.Reopen(Part!, _splitter) is not { } current)
        {
            ShowState("The file no longer has this part");
            return;
        }

        Part = current;
        _editor.Document.Text = current.Text;
        _editor.Document.UndoStack.MarkAsOriginalFile();
        _reload.IsVisible = false;
        ShowState();
    }

    private void Refresh()
    {
        var text = Text;
        Recolor(_colors, text);
        _changes = EditChanges.Between(_baseText, text);
        (_oldMarks.Changes, _newMarks.Changes) = (_changes.Old, _changes.New);
        _editor.TextArea.TextView.Redraw();
        _base.TextArea.TextView.Redraw();
        ShowState();
    }

    private void Recolor(Dictionary<int, IReadOnlyList<CodeColor>> lineColors, string text)
    {
        lineColors.Clear();
        var colors = CodeHighlighting.ColorsOf(Part!.FullPath, Part.UnitName == WholeFileSplitter.UnitName, text) ?? [];
        for (var index = 0; index < colors.Count; index++)
        {
            lineColors[index] = colors[index];
        }
    }

    private void ShowState(string? problem = null)
    {
        _state.Text = problem ?? (HasUnsavedChanges ? "Unsaved changes" : "Saved");
        _state.Foreground = problem is null ? DiffColors.Muted : DiffColors.Error;
        ShowButtons();
    }

    private void ShowButtons()
    {
        var caretLine = _editor.TextArea.Caret.Line;
        _save.IsEnabled = HasUnsavedChanges;
        _undo.IsEnabled = _editor.CanUndo;
        _redo.IsEnabled = _editor.CanRedo;
        _previous.IsEnabled = _changes.Starts.Any(start => start < caretLine);
        _next.IsEnabled = _changes.Starts.Any(start => start > caretLine);
        _revert.IsEnabled = Part is not null && Text != _baseText;
    }

    private static Border Separator() => new() { Width = 1, Height = 18, Background = AppTheme.Edge, Margin = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center };

    private static TextEditor CreateEditor(ChangeMargin marks, Dictionary<int, IReadOnlyList<CodeColor>> colors, Func<SideChanges> changes)
    {
        var editor = new TextEditor
        {
            FontFamily = AppTheme.CodeFont,
            FontSize = AppSettings.DefaultCodeFontSize,
            ShowLineNumbers = true,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        editor.TextArea.LeftMargins.Add(marks);
        editor.TextArea.TextView.BackgroundRenderers.Add(new ChangeTint(changes));
        editor.TextArea.TextView.LineTransformers.Add(new CodeColorizer(colors));
        return editor;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key, e.KeyModifiers)
        {
            case (Key.S, var modifiers) when modifiers == Program.CommandKey:
                e.Handled = true;
                SaveRequested?.Invoke(this, EventArgs.Empty);
                break;
            case (Key.Z, var modifiers) when modifiers == (Program.CommandKey | KeyModifiers.Shift):
                e.Handled = true;
                _editor.Redo();
                break;
            case (Key.Escape, KeyModifiers.None):
                e.Handled = true;
                CloseRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
    }
}
