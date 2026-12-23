using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Rendering;
using Walk.Core;

namespace Walk.App;

public enum Approval
{
    None,
    Partly,
    Fully,

    /// <summary>Committed on the branch under review, so there is nothing to approve.</summary>
    Committed,
}

/// <summary>A line of a working file the reviewer asked to edit, with the column the caret was in.</summary>
public sealed class EditRequestEventArgs(string path, int line, int column) : EventArgs
{
    public string Path { get; } = path;

    public int Line { get; } = line;

    public int Column { get; } = column;
}

public sealed class ChangeBlockEventArgs(ChangeBlock block) : EventArgs
{
    public ChangeBlock Block { get; } = block;
}

/// <summary>
/// Two read-only editors side by side, each showing only its own lines. A band in the gap between them joins each
/// change block to its counterpart, and scrolling one side moves the other to the matching place. Long unchanged
/// runs are folded into one row, and clicking that row shows them on both sides.
/// </summary>
public sealed class CompareView : Grid
{
    private const double BandWidth = 40;

    // Below this share of unchanged text, a changed line counts as rewritten and its words are not highlighted.
    private const double MinimumSharedText = 0.3;

    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _position = new() { Foreground = DiffColors.Muted, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _previous = ArrowButton("M3,10 L8,5 L13,10", "Previous change");
    private readonly Button _next = ArrowButton("M3,6 L8,11 L13,6", "Next change");
    internal const string PencilGlyph = "M10.5,2.5 L13.5,5.5 L6,13 H3 V10 Z M8.5,4.5 L11.5,7.5";
    private static readonly Geometry Pencil = Geometry.Parse(PencilGlyph);

    private readonly Button _edit = ArrowButton(PencilGlyph, "Edit the part under the caret (F2)");
    private readonly ComboBox _diffLayout = new() { ItemsSource = new[] { "Side by side", "Unified" }, SelectedIndex = 0 };
    private readonly StackPanel _leading = new() { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 12, 0) };
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(16, 0, 0, 0) };
    private readonly RowNumberMargin _oldNumbers;
    private readonly RowNumberMargin _newNumbers;
    private readonly TextEditor _old;
    private readonly TextEditor _new;
    private readonly BandGutter _bands;
    private readonly Dictionary<int, (IReadOnlyList<TextRange> Old, IReadOnlyList<TextRange> New)> _changedWords = [];

    // The vertical offset each editor was last seen at or sent to, so a scroll this view caused is not followed back.
    private readonly Dictionary<TextEditor, double> _knownOffsets = [];
    private IReadOnlyList<CompareRow> _shownRows = [];
    private List<CompareRow> _rows = [];
    private CompareLayout _layout = new([]);
    private readonly Dictionary<int, IReadOnlyList<CodeColor>> _oldColors = [];
    private readonly Dictionary<int, IReadOnlyList<CodeColor>> _newColors = [];
    private IReadOnlyList<int> _changeStarts = [];
    private IReadOnlyList<(int First, int End)> _partWindows = [];
    private int _currentChange = -1;
    private bool _followingScroll;

    // The working-file line each line of the new side shows, so the caret stays on it when the files are shown again.
    private readonly List<(string Path, int Line)?> _fileLines = [];
    private ((string Path, int Line)? FileLine, int Column, double Offset)? _place;

    public CompareView()
    {
        RowDefinitions = new RowDefinitions("Auto,*");
        ColumnDefinitions = new ColumnDefinitions($"*,{BandWidth.ToString(CultureInfo.InvariantCulture)},*");
        _oldNumbers = new RowNumberMargin(this, isOldSide: true);
        _newNumbers = new RowNumberMargin(this, isOldSide: false);
        _old = CreateEditor(_oldNumbers, isOldSide: true);
        _new = CreateEditor(_newNumbers, isOldSide: false);
        _bands = new BandGutter(this) { ClipToBounds = true };
        _old.TextArea.TextView.ScrollOffsetChanged += (_, _) => FollowScroll(_old, _new);
        _new.TextArea.TextView.ScrollOffsetChanged += (_, _) => FollowScroll(_new, _old);
        _previous.Click += (_, _) => PreviousChange();
        _next.Click += (_, _) => NextChange();
        _edit.Click += (_, _) => EditAtCaret();
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e is { Key: Key.F2, KeyModifiers: KeyModifiers.None })
            {
                e.Handled = true;
                EditAtCaret();
            }
        });
        _diffLayout.SelectionChanged += (_, _) =>
        {
            ShowRows();
            ViewChanged?.Invoke(this, EventArgs.Empty);
        };

        _buttons.Children.AddRange([_edit, _diffLayout, _position, _previous, _next]);
        var header = new DockPanel();
        DockPanel.SetDock(_buttons, Dock.Right);
        DockPanel.SetDock(_leading, Dock.Left);
        header.Children.Add(_buttons);
        header.Children.Add(_leading);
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
        SetColumnSpan(titleBar, 3);
        Children.Add(titleBar);

        SetRow(_old, 1);
        SetRow(_bands, 1);
        SetRow(_new, 1);
        SetColumn(_bands, 1);
        SetColumn(_new, 2);
        Children.Add(_old);
        Children.Add(_bands);
        Children.Add(_new);
        foreach (var (editor, isOldSide) in new[] { (_old, true), (_new, false) })
        {
            var separators = new FileSeparators(this, editor, isOldSide) { IsHitTestVisible = false };
            SetRow(separators, 1);
            SetColumn(separators, GetColumn(editor));
            Children.Add(separators);
        }
    }

    public IReadOnlyList<CompareRow> Rows => _rows;

    public TextEditor NewEditor => _new;

    /// <summary>
    /// Whether lines that differ only in whitespace count as unchanged. The owner builds the rows, so it shows them
    /// again when this changes.
    /// </summary>
    public bool IgnoreWhitespace { get; set; }

    public double CodeFontSize
    {
        get => _new.FontSize;
        set
        {
            _old.FontSize = _new.FontSize = value;
            _oldNumbers.Refresh();
            _newNumbers.Refresh();
            _bands.InvalidateVisual();
        }
    }

    /// <summary>Takes the editor colors of the theme CodeHighlighting now uses; the code itself is colored as rows show.</summary>
    public void ApplyCodeTheme()
    {
        foreach (var editor in new[] { _old, _new })
        {
            editor.Background = CodeHighlighting.CodeBackground;
            editor.Foreground = CodeHighlighting.CodeText;
        }

        _oldNumbers.Refresh();
        _newNumbers.Refresh();
    }

    /// <summary>Side by side, or unified: one editor with each change's removed lines above its added lines.</summary>
    public DiffLayout DiffLayout
    {
        get => (DiffLayout)Math.Max(0, _diffLayout.SelectedIndex);
        set => _diffLayout.SelectedIndex = (int)value;
    }

    /// <summary>How many unchanged lines show around each change; longer runs fold into one row.</summary>
    public int ContextLines
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                ShowRows();
            }
        }
    } = CompareRows.ContextRows;

    /// <summary>Raised when the reviewer picks another layout; the view has already redrawn itself.</summary>
    public event EventHandler? ViewChanged;


    /// <summary>Keeps the caret on its file line, and the scroll where it is, while the files are shown again.</summary>
    public void KeepPlace()
    {
        var caret = _new.TextArea.Caret;
        _place = (FileLineOf(caret.Line - 1), caret.Column, _new.VerticalOffset);
    }

    public void ForgetPlace() => _place = null;

    private bool IsUnified => DiffLayout == DiffLayout.Unified;

    /// <summary>
    /// Says how far a change, given by its file and the lines of the file it covers on each side, is approved; null
    /// leaves the change without an arrow.
    /// </summary>
    public Func<string, IReadOnlyList<LineSpan>, IReadOnlyList<LineSpan>, Approval?>? ApprovalOf { get; set; }

    /// <summary>Raised when a change's arrow is clicked, to approve the change or take its approval back.</summary>
    public event EventHandler<ChangeBlockEventArgs>? ArrowClicked;

    /// <summary>Raised when a line of the new side is double-clicked, to edit it in its file.</summary>
    public event EventHandler<EditRequestEventArgs>? EditRequested;

    public IReadOnlyList<ChangeBlock> Blocks => _layout.Blocks;

    public Approval? ApprovalOfBlock(ChangeBlock block) => BlockLines(block) is ({ } path, var oldLines, var newLines)
        ? ApprovalOf?.Invoke(path, oldLines, newLines)
        : null;

    /// <summary>The file a change block is in, and the lines of the file it covers on each side.</summary>
    public (string? Path, IReadOnlyList<LineSpan> Old, IReadOnlyList<LineSpan> New) BlockLines(ChangeBlock block) =>
        CompareRows.FileLines(_rows, block.FirstRow);

    public void ClickArrow(ChangeBlock block) => ArrowClicked?.Invoke(this, new ChangeBlockEventArgs(block));

    /// <summary>Draws the arrows again after approvals changed.</summary>
    public void RefreshApprovals() => _bands.InvalidateVisual();

    /// <summary>Puts a control at the start of the header's buttons.</summary>
    /// <summary>Puts a control at the start of the title bar, above the gutter where each change is approved.</summary>
    public void AddBeforeTitle(Control control) => _leading.Children.Add(control);

    /// <summary>The syntax colors of a file's code lines, given its path and the lines in order, or null for none.</summary>
    public Func<string, bool, IReadOnlyDictionary<int, IReadOnlyList<CodeColor>>?>? ColorsOf { get; set; }

    public void Show(string title, IReadOnlyList<CompareRow> rows)
    {
        _title.Text = title;
        _shownRows = rows;
        ShowRows();
    }

    private void ShowRows()
    {
        var folded = CompareRows.Fold(_shownRows, ContextLines);
        _rows = (IsUnified ? CompareRows.Unify(folded) : folded).ToList();
        ColumnDefinitions[0].Width = IsUnified ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        _old.IsVisible = !IsUnified;
        Relayout();
        _currentChange = -1;
        _old.Text = SideText(isOldSide: true);
        _new.Text = SideText(isOldSide: false);
        ColorCode();
        FindFileLines();
        _edit.IsEnabled = _fileLines.Any(fileLine => fileLine is not null);

        // The editors have to measure the new text before they can scroll within it.
        UpdateLayout();
        if (_place is { } place)
        {
            ReturnTo(place);
            return;
        }

        ScrollToRow(0);
        if (_changeStarts.Count > 0)
        {
            // It opens at the top with the first change framed, and scrolls only when that change is out of sight.
            var textView = _new.TextArea.TextView;
            var isInSight = (_layout.LineOf(_changeStarts[0], isOldSide: false) + 1) * textView.DefaultLineHeight <= textView.Bounds.Height;
            MoveToChange(0, scroll: !isInSight);
        }
        else
        {
            UpdateNavigation();
        }
    }

    public void Clear() => Show("", []);

    // Each code row takes the colors of the file line it shows, from that file colored whole.
    private void ColorCode()
    {
        foreach (var (editor, isOldSide, colors) in new[] { (_old, true, _oldColors), (_new, false, _newColors) })
        {
            colors.Clear();
            var files = new Dictionary<(string Path, bool OldSide), IReadOnlyDictionary<int, IReadOnlyList<CodeColor>>?>();
            for (var index = 0; index < Math.Min(editor.Document.LineCount, _layout.Rows(isOldSide).Count); index++)
            {
                if (RowAt(index, isOldSide) is not { IsCode: true, Path: { } path } row)
                {
                    continue;
                }

                var (oldSide, line) = ShownLine(row, isOldSide);
                if (!files.TryGetValue((path, oldSide), out var file))
                {
                    file = ColorsOf?.Invoke(path, oldSide);
                    files[(path, oldSide)] = file;
                }

                if (file?.TryGetValue(line, out var lineColors) == true)
                {
                    colors[index] = lineColors;
                }
            }
        }
    }

    // The unified view shows a removed line on the new side too, so the line comes from whichever file the row has.
    private static (bool OldSide, int Line) ShownLine(CompareRow row, bool isOldSide) =>
        (isOldSide ? row.OldLine is not null : row.NewLine is null)
            ? (true, row.OldLine.GetValueOrDefault() + row.OldLineOffset)
            : (false, row.NewLine.GetValueOrDefault() + row.NewLineOffset);

    /// <summary>Replaces a folded row with the unchanged rows it stands for, on both sides.</summary>
    public void ExpandFold(int row)
    {
        if (row < 0 || row >= _rows.Count || _rows[row].FoldedRows is not { } hidden)
        {
            return;
        }

        var oldLine = _layout.LineOf(row, isOldSide: true);
        var newLine = _layout.LineOf(row, isOldSide: false);
        _rows.RemoveAt(row);
        _rows.InsertRange(row, hidden);
        Relayout();
        ReplaceLine(_old, oldLine, hidden.Select(hiddenRow => hiddenRow.OldText));
        ReplaceLine(_new, newLine, hidden.Select(hiddenRow => hiddenRow.NewText));
    }

    // Both editors get the same number of lines, so the shorter side can scroll as far as the longer one needs it to.
    // Expanding a fold adds the same lines to both sides, so the blank lines at the end stay right.
    private string SideText(bool isOldSide)
    {
        var lines = _layout.Rows(isOldSide)
            .Select(row => _rows[row])
            .Select(row => row switch
            {
                // A file's title is drawn over the gutter instead, as a separator between files.
                { Kind: CompareRowKind.Header, Level: HeaderLevel.File } => "",
                // A title is set in by a space, so its title bar has room around the name.
                { Kind: CompareRowKind.Header } => " " + (isOldSide ? row.OldText : row.NewText),
                _ => isOldSide ? row.OldText : row.NewText,
            });
        var missing = _layout.Rows(!isOldSide).Count - _layout.Rows(isOldSide).Count;
        return string.Join('\n', lines.Concat(Enumerable.Repeat("", Math.Max(0, missing))));
    }

    private void Relayout()
    {
        _layout = new CompareLayout(_rows, IsUnified);
        // Previous and Next skip the changes that have no arrow, as another step's changes in a step's methods.
        _changeStarts = CompareRows.ChangeStarts(_rows)
            .Where(start => ApprovalOf is null
                || CompareRows.FileLines(_rows, start) is not ({ } path, var oldLines, var newLines)
                || ApprovalOf(path, oldLines, newLines) is not null)
            .ToList();
        _partWindows = PartWindows(_rows);
        _changedWords.Clear();
        _oldNumbers.Refresh();
        _newNumbers.Refresh();
        _bands.InvalidateVisual();
    }

    /// <summary>The rows of each part, such as a method's Body, from its title bar to the next blank row or title.</summary>
    private static List<(int First, int End)> PartWindows(IReadOnlyList<CompareRow> rows)
    {
        var windows = new List<(int First, int End)>();
        for (var first = 0; first < rows.Count; first++)
        {
            if (rows[first] is { Kind: CompareRowKind.Header, Level: HeaderLevel.Part })
            {
                var end = first + 1;
                while (end < rows.Count && rows[end].Kind is not (CompareRowKind.Spacer or CompareRowKind.Header))
                {
                    end++;
                }

                windows.Add((first, end));
            }
        }

        return windows;
    }

    private static void ReplaceLine(TextEditor editor, int lineIndex, IEnumerable<string> lines)
    {
        var line = editor.Document.GetLineByNumber(lineIndex + 1);
        editor.Document.Replace(line.Offset, line.Length, string.Join('\n', lines));
    }


    private void FindFileLines()
    {
        _fileLines.Clear();
        _fileLines.AddRange(_layout.Rows(isOldSide: false).Select(index => _rows[index]).Select(row =>
            row is { IsCode: true, NewLine: { } line, Path: { } path, Kind: not CompareRowKind.Deleted }
                ? ((string Path, int Line)?)(path, line + row.NewLineOffset)
                : null));
    }

    private (string Path, int Line)? FileLineOf(int lineIndex) => lineIndex < _fileLines.Count ? _fileLines[lineIndex] : null;

    /// <summary>Puts the caret on a line of a working file, where the diff shows that line.</summary>
    public void GoTo(string path, int line)
    {
        var index = _fileLines.IndexOf((path, line));
        if (index >= 0)
        {
            _new.TextArea.Caret.Line = index + 1;
            _new.ScrollToLine(index + 1);
        }
    }

    /// <summary>
    /// Asks to edit the line under the caret, or when the caret isn't on a line of a working file, the first one in
    /// view.
    /// </summary>
    public void EditAtCaret()
    {
        var caret = _new.TextArea.Caret;
        var firstInView = _new.TextArea.TextView.GetDocumentLineByVisualTop(_new.VerticalOffset)?.LineNumber ?? 1;
        var line = FileLineOf(caret.Line - 1) is not null
            ? caret.Line - 1
            : Enumerable.Range(firstInView - 1, Math.Max(0, _fileLines.Count - firstInView + 1)).FirstOrDefault(index => FileLineOf(index) is not null, -1);
        RequestEdit(line, line == caret.Line - 1 ? caret.Column : 1);
    }

    /// <summary>Asks to edit the part whose title bar is on a line of the new side, from its first line.</summary>
    public void EditPartTitledAt(int lineIndex)
    {
        if (FirstEditableLineOfPart(lineIndex) is { } line)
        {
            RequestEdit(line, 1);
        }
    }

    // The first line of a working file in the part a title bar heads; a deleted part has none.
    private int? FirstEditableLineOfPart(int titleLine)
    {
        var sideRows = _layout.Rows(isOldSide: false);
        if (titleLine < 0 || titleLine >= sideRows.Count || _rows[sideRows[titleLine]] is not { Kind: CompareRowKind.Header, Level: HeaderLevel.Part })
        {
            return null;
        }

        for (var line = titleLine + 1; line < sideRows.Count && _rows[sideRows[line]].Kind is not (CompareRowKind.Spacer or CompareRowKind.Header); line++)
        {
            if (FileLineOf(line) is not null)
            {
                return line;
            }
        }

        return null;
    }

    /// <summary>Asks to edit the working-file line shown on a line of the new side, if it shows one.</summary>
    public void RequestEdit(int lineIndex, int column)
    {
        if (lineIndex >= 0 && FileLineOf(lineIndex) is var (path, line))
        {
            EditRequested?.Invoke(this, new EditRequestEventArgs(path, line, column));
        }
    }

    private void ReturnTo(((string Path, int Line)? FileLine, int Column, double Offset) place)
    {
        var line = place.FileLine is null ? -1 : Enumerable.Range(0, _fileLines.Count).FirstOrDefault(index => FileLineOf(index) == place.FileLine, -1);
        if (line >= 0)
        {
            _new.TextArea.Caret.Position = new TextViewPosition(line + 1, Math.Min(place.Column, _new.Document.GetLineByNumber(line + 1).Length + 1));
        }

        _new.ScrollToVerticalOffset(place.Offset);
        UpdateNavigation();
    }


    private void ExpandFoldUnderPointer(TextEditor editor, bool isOldSide, PointerPressedEventArgs e)
    {
        var sideRows = _layout.Rows(isOldSide);
        if (e.GetCurrentPoint(editor).Properties.IsLeftButtonPressed
            && editor.GetPositionFromPoint(e.GetPosition(editor)) is { } position
            && position.Line <= sideRows.Count)
        {
            ExpandFold(sideRows[position.Line - 1]);
        }
    }

    /// <summary>The changed words of a changed row, worked out the first time the row is drawn.</summary>
    private IReadOnlyList<TextRange> ChangedWords(int row, bool isOldSide)
    {
        if (!_changedWords.TryGetValue(row, out var words))
        {
            words = WordsWorthMarking(_rows[row].OldText, _rows[row].NewText, IgnoreWhitespace);
            _changedWords[row] = words;
        }

        return isOldSide ? words.Old : words.New;
    }

    /// <summary>The words that changed between two versions of a line, or none when so little is shared that the line was rewritten.</summary>
    internal static (IReadOnlyList<TextRange> Old, IReadOnlyList<TextRange> New) WordsWorthMarking(string oldText, string newText, bool ignoreWhitespace = false)
    {
        var words = TextDiff.ChangedWords(oldText, newText, ignoreWhitespace);
        var isRewritten = SharedText(oldText, words.Old) < MinimumSharedText || SharedText(newText, words.New) < MinimumSharedText;
        return isRewritten ? ([], []) : words;
    }

    private static double SharedText(string line, IReadOnlyList<TextRange> changedWords)
    {
        var total = line.Count(character => !char.IsWhiteSpace(character));
        var changed = changedWords.Sum(
            word => line.Substring(word.Start, word.Length).Count(character => !char.IsWhiteSpace(character)));
        return total == 0 ? 1 : 1 - (double)changed / total;
    }

    public void NextChange() => MoveToChange(_currentChange + 1);

    public void PreviousChange() => MoveToChange(_currentChange - 1);

    private void MoveToChange(int index, bool scroll = true)
    {
        if (index < 0 || index >= _changeStarts.Count)
        {
            return;
        }

        _currentChange = index;
        if (scroll)
        {
            ScrollToRow(_changeStarts[index]);
        }

        UpdateNavigation();
        _old.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        _new.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
    }

    private void UpdateNavigation()
    {
        _previous.IsEnabled = _currentChange > 0;
        _next.IsEnabled = _currentChange < _changeStarts.Count - 1;
        _position.Text = _changeStarts.Count == 0
            ? "no text changes"
            : $"change {Math.Max(_currentChange, 0) + 1} of {_changeStarts.Count}";
    }

    // Leaves a few rows of context above the row.
    private void ScrollToRow(int row)
    {
        var lineHeight = _new.TextArea.TextView.DefaultLineHeight;
        var newTop = Math.Max(0, _layout.LineOf(row, isOldSide: false) - CompareRows.ContextRows);
        ScrollTo(_new, newTop * lineHeight);
        ScrollTo(_old, _layout.MapLine(newTop, fromOldSide: false) * lineHeight);
    }

    private void FollowScroll(TextEditor source, TextEditor target)
    {
        _bands.InvalidateVisual();
        if (_followingScroll)
        {
            return;
        }

        _followingScroll = true;
        if (!_knownOffsets.TryGetValue(source, out var known) || Math.Abs(source.VerticalOffset - known) >= 0.5)
        {
            _knownOffsets[source] = source.VerticalOffset;
            var lineHeight = source.TextArea.TextView.DefaultLineHeight;
            var line = _layout.MapLine(source.VerticalOffset / lineHeight, fromOldSide: source == _old);
            ScrollTo(target, line * lineHeight);
        }

        SetOffset(target, horizontal: source.HorizontalOffset);
        _followingScroll = false;
    }

    // Records where the editor ended up, which may be short of the offset asked for, so its scroll event is not followed back.
    private void ScrollTo(TextEditor editor, double offset)
    {
        SetOffset(editor, vertical: Math.Max(0, offset));
        _knownOffsets[editor] = editor.VerticalOffset;
    }

    // AvaloniaEdit 12's ScrollToVerticalOffset and ScrollToHorizontalOffset only apply the template and do not
    // scroll, so the view moves the editor's own ScrollViewer.
    private static void SetOffset(TextEditor editor, double? horizontal = null, double? vertical = null)
    {
        editor.ApplyTemplate();
        if (editor.FindDescendantOfType<ScrollViewer>() is { } scrollViewer)
        {
            scrollViewer.Offset = new Vector(horizontal ?? scrollViewer.Offset.X, vertical ?? scrollViewer.Offset.Y);
        }
    }

    internal static Button ArrowButton(string glyph, string tip)
    {
        var button = new Button
        {
            Content = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(glyph),
                Stroke = AppTheme.Text,
                StrokeThickness = 1.6,
                Width = 16,
                Height = 16,
            },
            Padding = new Thickness(8, 6),
            IsEnabled = false,
        };
        ToolTip.SetTip(button, tip);
        return button;
    }

    private TextEditor CreateEditor(RowNumberMargin numbers, bool isOldSide)
    {
        var editor = new TextEditor
        {
            IsReadOnly = true,
            FontFamily = AppTheme.CodeFont,
            FontSize = AppSettings.DefaultCodeFontSize,
            Background = CodeHighlighting.CodeBackground,
            Foreground = CodeHighlighting.CodeText,
            ShowLineNumbers = false,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        editor.TextArea.LeftMargins.Insert(0, numbers);
        editor.TextArea.TextView.BackgroundRenderers.Add(new RowBackgroundRenderer(this, isOldSide));
        editor.TextArea.TextView.LineTransformers.Add(new CodeColorizer(isOldSide ? _oldColors : _newColors));
        editor.TextArea.TextView.LineTransformers.Add(new RowTextColorizer(this, isOldSide));
        editor.TextArea.TextView.AddHandler(
            PointerPressedEvent,
            (_, e) => ExpandFoldUnderPointer(editor, isOldSide, e),
            RoutingStrategies.Bubble,
            handledEventsToo: true);
        if (!isOldSide)
        {
            editor.TextArea.TextView.AddHandler(
                PointerPressedEvent,
                (_, e) =>
                {
                    if (e.GetCurrentPoint(editor).Properties.IsLeftButtonPressed && PartTitleUnder(editor, e) is { } titleLine)
                    {
                        e.Handled = true;
                        EditPartTitledAt(titleLine);
                    }
                },
                RoutingStrategies.Tunnel);
            editor.TextArea.TextView.PointerMoved += (_, e) =>
                editor.TextArea.TextView.Cursor = PartTitleUnder(editor, e) is null ? null : new Cursor(StandardCursorType.Hand);
            editor.TextArea.AddHandler(
                DoubleTappedEvent,
                (_, e) =>
                {
                    if (editor.GetPositionFromPoint(e.GetPosition(editor)) is { } position)
                    {
                        RequestEdit(position.Line - 1, position.Column);
                    }
                },
                RoutingStrategies.Bubble,
                handledEventsToo: true);
        }

        return editor;
    }

    // The line of an editable part's title bar under the pointer, which opens the part when clicked.
    private int? PartTitleUnder(TextEditor editor, PointerEventArgs e) =>
        editor.GetPositionFromPoint(e.GetPosition(editor)) is { } position && FirstEditableLineOfPart(position.Line - 1) is not null
            ? position.Line - 1
            : null;

    /// <summary>Where a run of lines of one editor sits, measured in another control.</summary>
    private static (double Top, double Bottom) Span(TextEditor editor, int start, int count, Visual relativeTo)
    {
        var textView = editor.TextArea.TextView;
        var origin = textView.TranslatePoint(default, relativeTo)?.Y ?? 0;
        var top = origin + start * textView.DefaultLineHeight - textView.VerticalOffset;
        return (top, top + count * textView.DefaultLineHeight);
    }

    /// <summary>
    /// Each file's title from the very left, over the line numbers, with a rule to the right edge: the line between
    /// one file and the next.
    /// </summary>
    private sealed class FileSeparators : Control
    {
        private static readonly Typeface Title = new(AppTheme.Font, FontStyle.Normal, FontWeight.SemiBold);
        private readonly CompareView _view;
        private readonly TextEditor _editor;
        private readonly bool _isOldSide;

        public FileSeparators(CompareView view, TextEditor editor, bool isOldSide)
        {
            (_view, _editor, _isOldSide) = (view, editor, isOldSide);
            editor.TextArea.TextView.ScrollOffsetChanged += (_, _) => InvalidateVisual();
            editor.TextArea.TextView.VisualLinesChanged += (_, _) => InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            var textView = _editor.TextArea.TextView;
            if (!_editor.IsVisible || !textView.VisualLinesValid)
            {
                return;
            }

            var origin = textView.TranslatePoint(default, this) ?? default;
            using var clip = context.PushClip(new Rect(0, origin.Y, Bounds.Width, Math.Max(0, textView.Bounds.Height)));
            foreach (var line in textView.VisualLines)
            {
                var index = line.FirstDocumentLine.LineNumber - 1;
                if (index >= _view._layout.Rows(_isOldSide).Count
                    || _view.RowAt(index, _isOldSide) is not { Kind: CompareRowKind.Header, Level: HeaderLevel.File } row)
                {
                    continue;
                }

                var top = origin.Y + line.VisualTop - textView.VerticalOffset;
                var title = new FormattedText(
                    _isOldSide ? row.OldText : row.NewText,
                    CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    Title,
                    _editor.FontSize,
                    DiffColors.FileTitle);
                var middle = Math.Round(top + line.Height / 2) + 0.5;
                context.DrawText(title, new Point(8, top + (line.Height - title.Height) / 2));
                context.DrawLine(new Pen(DiffColors.FileTitle, 1), new Point(16 + title.Width, middle), new Point(Bounds.Width, middle));
            }
        }
    }

    private CompareRow RowAt(int lineIndex, bool isOldSide) => _rows[_layout.Rows(isOldSide)[lineIndex]];

    private sealed class RowBackgroundRenderer(CompareView view, bool isOldSide) : IBackgroundRenderer
    {
        public KnownLayer Layer => KnownLayer.Background;

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            var sideRows = view._layout.Rows(isOldSide);
            foreach (var line in textView.VisualLines)
            {
                var index = line.FirstDocumentLine.LineNumber - 1;
                if (index >= sideRows.Count)
                {
                    continue;
                }

                var row = sideRows[index];
                var top = line.VisualTop - textView.VerticalOffset;
                if (view._rows[row].Kind == CompareRowKind.Header)
                {
                    DrawTitle(textView, drawingContext, line, view._rows[row].Level, top);
                    if (!isOldSide && view.FirstEditableLineOfPart(index) is not null)
                    {
                        DrawPencil(textView, drawingContext, line, top);
                    }

                    continue;
                }

                // Unified rows are each removed or added; side by side, a block's rows share its color.
                var kind = view.IsUnified ? view._rows[row].Kind : view._layout.BlockOf(row)?.Kind ?? view._rows[row].Kind;
                var brush = view.IsUnified && kind == CompareRowKind.Deleted ? DiffColors.Removed : DiffColors.Background(kind);
                if (brush is null)
                {
                    continue;
                }

                drawingContext.FillRectangle(brush, new Rect(0, top, textView.Bounds.Width, line.Height));
                if (view._rows[row].Kind == CompareRowKind.Changed)
                {
                    DrawChangedWords(textView, drawingContext, line.FirstDocumentLine.Offset, view.ChangedWords(row, isOldSide));
                }
            }

            DrawEmptyBlocks(textView, drawingContext);
            DrawPartWindows(textView, drawingContext);
            DrawCurrentChange(textView, drawingContext);
        }

        // The change that Previous and Next stand on, so it is clear which one is being read and approved.
        private void DrawCurrentChange(TextView textView, DrawingContext drawingContext)
        {
            if (view._currentChange < 0 || view._currentChange >= view._changeStarts.Count)
            {
                return;
            }

            var first = view._changeStarts[view._currentChange];
            var end = first;
            while (end < view._rows.Count && view._rows[end].IsChange)
            {
                end++;
            }

            var lineHeight = textView.DefaultLineHeight;
            var top = view._layout.LineOf(first, isOldSide) * lineHeight - textView.VerticalOffset;
            var bottom = view._layout.LineOf(end, isOldSide) * lineHeight - textView.VerticalOffset;
            var frame = new Rect(1, top + 1, Math.Max(0, textView.Bounds.Width - 2), Math.Max(0, bottom - top - 2));
            drawingContext.DrawRectangle(null, new Pen(DiffColors.CurrentChange, 2), frame, 3, 3);
        }

        // A part gets the title bar of its window; an object's name stands on its own above it.
        private static void DrawTitle(TextView textView, DrawingContext drawingContext, VisualLine line, HeaderLevel level, double top)
        {
            var bar = new Rect(0, top, textView.Bounds.Width, line.Height);
            switch (level)
            {
                case HeaderLevel.Part:
                    using (drawingContext.PushClip(bar))
                    {
                        drawingContext.DrawRectangle(DiffColors.PartTitleBar, null, bar.WithHeight(bar.Height + 8), 6, 6);
                    }

                    drawingContext.DrawLine(new Pen(DiffColors.PartEdge), bar.BottomLeft, bar.BottomRight);
                    break;
            }
        }

        // A part that can be edited shows a pencil at the right of its title bar.
        private static void DrawPencil(TextView textView, DrawingContext drawingContext, VisualLine line, double top)
        {
            var size = Math.Min(16, line.Height);
            var origin = new Point(textView.Bounds.Width - size - 8, top + (line.Height - size) / 2);
            using (drawingContext.PushTransform(Matrix.CreateScale(size / 16, size / 16) * Matrix.CreateTranslation(origin.X, origin.Y)))
            {
                drawingContext.DrawGeometry(null, new Pen(DiffColors.PartTitle, 1.4), Pencil);
            }
        }

        // Each part is framed as a window, as XAE shows a declaration and an implementation.
        private void DrawPartWindows(TextView textView, DrawingContext drawingContext)
        {
            var lineHeight = textView.DefaultLineHeight;
            foreach (var (first, end) in view._partWindows)
            {
                var top = view._layout.LineOf(first, isOldSide) * lineHeight - textView.VerticalOffset;
                var bottom = view._layout.LineOf(end, isOldSide) * lineHeight - textView.VerticalOffset;
                if (bottom >= 0 && top <= textView.Bounds.Height)
                {
                    var frame = new Rect(0.5, top + 0.5, Math.Max(0, textView.Bounds.Width - 1), Math.Max(0, bottom - top - 1));
                    drawingContext.DrawRectangle(null, new Pen(DiffColors.PartEdge), frame, 6, 6);
                }
            }
        }

        // A block with no lines on this side shows as a thin line where its lines would be.
        private void DrawEmptyBlocks(TextView textView, DrawingContext drawingContext)
        {
            foreach (var block in view._layout.Blocks)
            {
                var (start, count) = isOldSide ? (block.OldStart, block.OldCount) : (block.NewStart, block.NewCount);
                var top = start * textView.DefaultLineHeight - textView.VerticalOffset;
                if (count == 0 && top > -2 && top < textView.Bounds.Height + 2)
                {
                    drawingContext.FillRectangle(DiffColors.Edge(block.Kind), new Rect(0, top - 1, textView.Bounds.Width, 2));
                }
            }
        }

        private static void DrawChangedWords(
            TextView textView,
            DrawingContext drawingContext,
            int lineOffset,
            IReadOnlyList<TextRange> words)
        {
            foreach (var word in words)
            {
                var segment = new TextSegment { StartOffset = lineOffset + word.Start, Length = word.Length };
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                {
                    drawingContext.FillRectangle(DiffColors.ChangedWord, rect);
                }
            }
        }
    }

    /// <summary>Colors the code rows only, so headers, notices and folds keep their plain text.</summary>
    /// <summary>Folded rows are muted, and titles bold, so the code stands apart from what labels it.</summary>
    private sealed class RowTextColorizer(CompareView view, bool isOldSide) : DocumentColorizingTransformer
    {
        private static readonly Typeface Bold = new(AppTheme.CodeFont, FontStyle.Normal, FontWeight.Bold);

        protected override void ColorizeLine(DocumentLine line)
        {
            var index = line.LineNumber - 1;
            if (index >= view._layout.Rows(isOldSide).Count || line.Length == 0)
            {
                return;
            }

            switch (view.RowAt(index, isOldSide).Kind)
            {
                case CompareRowKind.Folded:
                    ChangeLinePart(line.Offset, line.EndOffset, element => element.TextRunProperties.SetForegroundBrush(DiffColors.Muted));
                    break;
                case CompareRowKind.Header:
                    var level = view.RowAt(index, isOldSide).Level;
                    ChangeLinePart(line.Offset, line.EndOffset, element =>
                    {
                        element.TextRunProperties.SetForegroundBrush(level switch
                        {
                            HeaderLevel.File => DiffColors.FileTitle,
                            HeaderLevel.Part => DiffColors.PartTitle,
                            _ => DiffColors.HeaderText,
                        });
                        element.TextRunProperties.SetTypeface(Bold);
                    });
                    break;
            }
        }
    }

    /// <summary>
    /// The gap between the editors, where a band joins each change block on one side to its lines on the other. At the
    /// top of each band an arrow pointing to the left approves the change for the next commit, as Rider and
    /// TcProjectCompare offer to take a change across.
    /// </summary>
    private sealed class BandGutter(CompareView view) : Control
    {
        private const double ArrowSize = 18;

        private static readonly Geometry TakeLeft = Geometry.Parse("M8,4 L4,9 L8,14 M13,4 L9,9 L13,14");
        private static readonly Geometry Check = Geometry.Parse("M4,9.5 L7.5,13 L14,5.5");
        private static readonly Geometry Dash = Geometry.Parse("M5,9 L13,9");
        private static readonly Pen Glyph = new(Brushes.White, 1.8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        private static readonly Pen CommittedGlyph = new(DiffColors.Muted, 1.8, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        private readonly List<(Rect Area, ChangeBlock Block)> _arrows = [];

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            Cursor = ArrowAt(e.GetPosition(this)) is null ? Cursor.Default : new Cursor(StandardCursorType.Hand);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && ArrowAt(e.GetPosition(this)) is { } block)
            {
                e.Handled = true;
                view.ClickArrow(block);
            }
        }

        private ChangeBlock? ArrowAt(Point point) => _arrows.FirstOrDefault(arrow => arrow.Area.Contains(point)).Block;

        public override void Render(DrawingContext context)
        {
            var width = Bounds.Width;
            _arrows.Clear();
            foreach (var block in view._layout.Blocks)
            {
                // Unified, both edges of the band follow the one editor, so it runs straight down beside the change.
                var (oldTop, oldBottom) = Span(view.IsUnified ? view._new : view._old, block.OldStart, block.OldCount, this);
                var (newTop, newBottom) = Span(view._new, block.NewStart, block.NewCount, this);
                if (Math.Max(oldBottom, newBottom) < 0 || Math.Min(oldTop, newTop) > Bounds.Height)
                {
                    continue;
                }

                var approval = view.ApprovalOfBlock(block);

                var band = new StreamGeometry();
                using (var figure = band.Open())
                {
                    figure.BeginFigure(new Point(0, oldTop), isFilled: true);
                    figure.CubicBezierTo(new Point(width / 2, oldTop), new Point(width / 2, newTop), new Point(width, newTop));
                    figure.LineTo(new Point(width, newBottom));
                    figure.CubicBezierTo(new Point(width / 2, newBottom), new Point(width / 2, oldBottom), new Point(0, oldBottom));
                    figure.EndFigure(isClosed: true);
                }

                var (fill, edge) = approval switch
                {
                    Approval.Fully => (DiffColors.Approved, new Pen(DiffColors.ApprovedEdge, 2)),
                    Approval.Committed => (DiffColors.Committed, new Pen(DiffColors.Muted)),
                    _ => (DiffColors.Background(block.Kind), new Pen(DiffColors.Edge(block.Kind))),
                };
                context.DrawGeometry(fill, null, band);
                context.DrawGeometry(null, edge, Curve(width, oldTop, newTop));
                context.DrawGeometry(null, edge, Curve(width, oldBottom, newBottom));

                if (approval is { } state)
                {
                    DrawArrow(context, block, state, Math.Min(oldTop, newTop), Math.Max(oldBottom, newBottom));
                }
            }
        }

        // The arrow sits at the top of its band, and stays in view while any of the band is. Unified, there is no
        // other side to take the change to, so it is a checkbox as in JetBrains: ticked once approved, a dash when
        // only some of it is.
        private void DrawArrow(DrawingContext context, ChangeBlock block, Approval approval, double top, double bottom)
        {
            var y = Math.Min(Math.Max(top + 1, 2), Math.Max(bottom - ArrowSize, top + 1));
            var area = new Rect((Bounds.Width - ArrowSize) / 2, y, ArrowSize, ArrowSize);
            var (fill, outline) = approval switch
            {
                Approval.Fully => (DiffColors.ApprovedButton, DiffColors.ApprovedEdge),
                Approval.Partly => (view.IsUnified ? null : DiffColors.ArrowButton, DiffColors.PartlyApproved),
                Approval.Committed => (null, DiffColors.Muted),
                _ => (view.IsUnified ? null : DiffColors.ArrowButton, view.IsUnified ? DiffColors.HeaderText : DiffColors.Edge(block.Kind)),
            };
            var glyph = (approval, view.IsUnified) switch
            {
                (Approval.Fully or Approval.Committed, _) => Check,
                (Approval.Partly, true) => Dash,
                (_, true) => null,
                _ => TakeLeft,
            };

            context.DrawRectangle(fill, new Pen(outline, view.IsUnified ? 1.5 : 1), area.Deflate(view.IsUnified ? 2 : 0), 3, 3);
            if (glyph is not null)
            {
                using (context.PushTransform(Matrix.CreateTranslation(area.X, area.Y)))
                {
                    context.DrawGeometry(null, approval == Approval.Committed ? CommittedGlyph : Glyph, glyph);
                }
            }

            if (approval != Approval.Committed)
            {
                _arrows.Add((area, block));
            }
        }

        private static StreamGeometry Curve(double width, double left, double right)
        {
            var curve = new StreamGeometry();
            using var figure = curve.Open();
            figure.BeginFigure(new Point(0, left), isFilled: false);
            figure.CubicBezierTo(new Point(width / 2, left), new Point(width / 2, right), new Point(width, right));
            figure.EndFigure(isClosed: false);
            return curve;
        }
    }

    /// <summary>
    /// Line numbers of the original text, so headers, notices and folds get no number. Unified, the one editor shows
    /// two columns: the line in HEAD, then the line in the working file.
    /// </summary>
    private sealed class RowNumberMargin(CompareView view, bool isOldSide) : AbstractMargin
    {
        private static readonly Typeface NumberTypeface = new(AppTheme.CodeFont);

        public void Refresh()
        {
            InvalidateMeasure();
            InvalidateVisual();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var largest = view._rows.Select(row => Math.Max(row.OldLine ?? 0, row.NewLine ?? 0)).DefaultIfEmpty(0).Max();
            var digits = Math.Max(3, largest.ToString(CultureInfo.InvariantCulture).Length);
            var column = Format(new string('9', digits)).Width;
            return new Size(view.IsUnified ? 2 * column + 26 : column + 16, 0);
        }

        public override void Render(DrawingContext context)
        {
            var textView = TextView;
            if (textView is null || !textView.VisualLinesValid)
            {
                return;
            }

            foreach (var line in textView.VisualLines)
            {
                var index = line.FirstDocumentLine.LineNumber - 1;
                if (index >= view._layout.Rows(isOldSide).Count)
                {
                    continue;
                }

                var row = view.RowAt(index, isOldSide);
                var top = line.VisualTop - textView.VerticalOffset;
                if (view.IsUnified)
                {
                    DrawNumber(context, row.OldLine, (Bounds.Width - 10) / 2, top);
                    DrawNumber(context, row.NewLine, Bounds.Width - 10, top);
                }
                else
                {
                    DrawNumber(context, LineNumber(row), Bounds.Width - 10, top);
                }
            }
        }

        private void DrawNumber(DrawingContext context, int? number, double right, double top)
        {
            if (number is not null)
            {
                var text = Format(number.Value.ToString(CultureInfo.InvariantCulture));
                context.DrawText(text, new Point(right - text.Width, top));
            }
        }

        protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
        {
            if (oldTextView is not null)
            {
                oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
            }

            base.OnTextViewChanged(oldTextView, newTextView);
            if (newTextView is not null)
            {
                newTextView.VisualLinesChanged += OnVisualLinesChanged;
            }
        }

        private int? LineNumber(CompareRow row) => isOldSide ? row.OldLine : row.NewLine;

        private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

        private FormattedText Format(string text) => new(
            text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, NumberTypeface, view.CodeFontSize, CodeHighlighting.LineNumbers);
    }
}
