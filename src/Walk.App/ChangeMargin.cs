using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Walk.Core;

namespace Walk.App;

/// <summary>The lines of one side of an edit that differ from the other side, and the words that changed in them.</summary>
internal sealed record SideChanges(
    IReadOnlyDictionary<int, RowKind> Lines,
    IReadOnlyDictionary<int, IReadOnlyList<TextRange>> Words,
    IReadOnlySet<int> LinesAfterRemoval)
{
    public static readonly SideChanges None = new(new Dictionary<int, RowKind>(), new Dictionary<int, IReadOnlyList<TextRange>>(), new HashSet<int>());
}

/// <summary>How an edited part differs from the text it started from, line by line on each side.</summary>
internal sealed record EditChanges(SideChanges Old, SideChanges New, IReadOnlyList<int> Starts)
{
    public static readonly EditChanges None = new(SideChanges.None, SideChanges.None, []);

    public static EditChanges Between(string baseText, string text)
    {
        var (oldLines, newLines) = (new Dictionary<int, RowKind>(), new Dictionary<int, RowKind>());
        var (oldWords, newWords) = (new Dictionary<int, IReadOnlyList<TextRange>>(), new Dictionary<int, IReadOnlyList<TextRange>>());
        var linesAfterRemoval = new HashSet<int>();
        var starts = new List<int>();
        var nextLine = 1;
        var previousKind = RowKind.Unchanged;
        foreach (var row in TextDiff.SideBySide(baseText, text))
        {
            var isChange = row.Kind != RowKind.Unchanged;
            if (isChange && previousKind == RowKind.Unchanged)
            {
                starts.Add(row.NewLine ?? nextLine);
            }

            previousKind = row.Kind;
            if (row.NewLine is { } newLine)
            {
                nextLine = newLine + 1;
                if (isChange)
                {
                    newLines[newLine] = row.Kind;
                }
            }
            else
            {
                linesAfterRemoval.Add(nextLine);
            }

            if (isChange && row.OldLine is { } oldLine)
            {
                oldLines[oldLine] = row.Kind;
            }

            if (row is { Kind: RowKind.Changed, OldLine: { } changedOld, NewLine: { } changedNew })
            {
                var words = CompareView.WordsWorthMarking(row.OldText, row.NewText);
                (oldWords[changedOld], newWords[changedNew]) = (words.Old, words.New);
            }
        }

        return new EditChanges(
            new SideChanges(oldLines, oldWords, new HashSet<int>()),
            new SideChanges(newLines, newWords, linesAfterRemoval),
            starts.Distinct().ToList());
    }
}

/// <summary>
/// Marks a side's lines that differ from the other side, as an editor marks a file's changes: a bar beside each changed
/// or added line, and a wedge where lines were removed.
/// </summary>
internal sealed class ChangeMargin : AbstractMargin
{
    private const double MarkWidth = 4;
    private const double WedgeHeight = 8;

    public SideChanges Changes
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
    } = SideChanges.None;

    protected override Size MeasureOverride(Size availableSize) => new(MarkWidth + 4, 0);

    public override void Render(DrawingContext context)
    {
        var textView = TextView;
        if (textView is null || !textView.VisualLinesValid)
        {
            return;
        }

        foreach (var line in textView.VisualLines)
        {
            var number = line.FirstDocumentLine.LineNumber;
            var top = line.VisualTop - textView.VerticalOffset;
            if (Changes.Lines.TryGetValue(number, out var kind))
            {
                context.FillRectangle(ChangeTint.EdgeOf(kind), new Rect(0, top, MarkWidth, line.Height));
            }

            var followsRemovedLines = Changes.LinesAfterRemoval.Contains(number);
            var endsBeforeRemovedLines = number == textView.Document.LineCount && Changes.LinesAfterRemoval.Contains(number + 1);
            if (followsRemovedLines || endsBeforeRemovedLines)
            {
                var edge = followsRemovedLines ? top : top + line.Height;
                var wedge = new StreamGeometry();
                using (var geometry = wedge.Open())
                {
                    geometry.BeginFigure(new Point(0, edge - WedgeHeight / 2), true);
                    geometry.LineTo(new Point(MarkWidth + 4, edge));
                    geometry.LineTo(new Point(0, edge + WedgeHeight / 2));
                    geometry.EndFigure(true);
                }

                context.DrawGeometry(DiffColors.Error, null, wedge);
            }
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

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();
}

/// <summary>Tints a side's changed lines and their changed words in the diff's colors, so an edit reads like the diff.</summary>
internal sealed class ChangeTint(Func<SideChanges> changes) : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Background;

    public static IBrush EdgeOf(RowKind kind) => kind switch
    {
        RowKind.Inserted => DiffColors.InsertedEdge,
        RowKind.Deleted => DiffColors.DeletedEdge,
        _ => DiffColors.ChangedEdge,
    };

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        var side = changes();
        foreach (var line in textView.VisualLines)
        {
            var number = line.FirstDocumentLine.LineNumber;
            if (!side.Lines.TryGetValue(number, out var kind))
            {
                continue;
            }

            var top = line.VisualTop - textView.VerticalOffset;
            var tint = kind switch
            {
                RowKind.Inserted => DiffColors.Inserted,
                RowKind.Deleted => DiffColors.Deleted,
                _ => DiffColors.Changed,
            };
            drawingContext.FillRectangle(tint, new Rect(0, top, textView.Bounds.Width, line.Height));
            foreach (var word in side.Words.GetValueOrDefault(number) ?? [])
            {
                var segment = new TextSegment { StartOffset = line.FirstDocumentLine.Offset + word.Start, Length = word.Length };
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                {
                    drawingContext.FillRectangle(DiffColors.ChangedWord, rect);
                }
            }
        }
    }
}
