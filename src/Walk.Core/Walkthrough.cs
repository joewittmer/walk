using System.Text.Json;

namespace Walk.Core;

/// <summary>
/// An agent's guided tour of the changes under review: chapters of steps, each explaining a few files or methods.
/// It is read from a JSON file the agent writes, so any agent can produce one.
/// </summary>
/// <param name="Session">The Claude Code session that wrote it, which walk's chat starts from a copy of.</param>
public sealed record Walkthrough(string Title, string Overview, IReadOnlyList<WalkthroughChapter> Chapters, string? Session = null)
{
    public IEnumerable<WalkthroughStep> Steps => Chapters.SelectMany(chapter => chapter.Steps);

    /// <summary>
    /// The step's own pieces among those it shows: the ones its lines take in. A piece no step's lines take in, as
    /// an agent's lines may be slightly off, stays with every step that shows it.
    /// </summary>
    public IReadOnlyList<ChangePiece> PiecesOf(WalkthroughStep step, FileChange file, IEnumerable<ChangePiece> shown) => shown
        .Where(piece => step.Takes(file, piece) || !Steps.Any(other => other.Takes(file, piece)))
        .ToList();

    public static Walkthrough Load(string path) =>
        JsonSerializer.Deserialize<Walkthrough>(File.ReadAllText(path), JsonSerializerOptions.Web)
        ?? throw new InvalidDataException($"{path} holds no walkthrough.");
}

public sealed record WalkthroughChapter(string Title, string? Summary, IReadOnlyList<WalkthroughStep> Steps);

/// <param name="Explain">Markdown: what the change does and why.</param>
/// <param name="Check">Markdown: what the reviewer should check before approving it.</param>
public sealed record WalkthroughStep(
    string Id,
    string Title,
    string Explain,
    string? Check,
    IReadOnlyList<StepSelection> Select)
{
    /// <summary>
    /// The changed files this step covers, each with the units it shows. Lines that match no changed unit, as an
    /// agent's may be slightly off, fall back to the whole file, unless the step was committed: then its changes are
    /// simply gone.
    /// </summary>
    public IReadOnlyList<FileChange> Pick(IReadOnlyList<FileChange> files, bool isCommitted = false) => Select
        .SelectMany(selection => files.Where(selection.Matches).Select(file => file with { Units = selection.UnitsOf(file, isCommitted) }))
        .Where(file => file.Units.Count > 0)
        .GroupBy(file => file.Path, StringComparer.Ordinal)
        .Select(group => group.First() with { Units = group.SelectMany(file => file.Units).Distinct().ToList() })
        .ToList();

    public bool Takes(FileChange file, ChangePiece piece) =>
        Select.Any(selection => selection.Matches(file) && selection.Takes(piece));
}

/// <summary>
/// A file, named by the end of its path, and optionally the changed lines of the step on each side, 1-based and
/// both ends included. Without lines the whole file belongs to the step; with them, the units on those lines do.
/// </summary>
public sealed record StepSelection(string File, IReadOnlyList<int[]>? Old = null, IReadOnlyList<int[]>? New = null)
{
    public bool Matches(FileChange file) =>
        file.Path.Equals(File, StringComparison.OrdinalIgnoreCase)
        || file.Path.EndsWith("/" + File.TrimStart('/'), StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<UnitChange> UnitsOf(FileChange file, bool isCommitted = false)
    {
        var (oldLines, newLines) = (Spans(Old), Spans(New));
        if (oldLines.Count + newLines.Count == 0)
        {
            return file.Units;
        }

        var units = file.Units.Where(unit =>
            unit.OldLines.Any(span => oldLines.Any(line => span.Overlaps(line.First, line.Last)))
            || unit.NewLines.Any(span => newLines.Any(line => span.Overlaps(line.First, line.Last))))
            .ToList();
        return units.Count > 0 || isCommitted ? units : file.Units;
    }

    /// <summary>Whether the piece is on the selection's lines; a file selected without lines takes in all of them.</summary>
    public bool Takes(ChangePiece piece)
    {
        var (oldLines, newLines) = (Spans(Old), Spans(New));
        return oldLines.Count + newLines.Count == 0 || piece.Touches(oldLines, newLines);
    }

    private static List<LineSpan> Spans(IReadOnlyList<int[]>? ranges) =>
        ranges?.Select(range => new LineSpan(range[0], range[^1])).ToList() ?? [];
}
