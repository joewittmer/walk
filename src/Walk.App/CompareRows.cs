using Walk.Core;
using Walk.TwinCat;

namespace Walk.App;

public enum CompareRowKind
{
    Header,
    Notice,
    Unchanged,
    Changed,
    Deleted,
    Inserted,
    Folded,
    Spacer,
}

/// <summary>What a header names: a file, an object such as a method in it, or a part of that object.</summary>
public enum HeaderLevel
{
    File,
    Unit,
    Part,
}

/// <summary>
/// One row of the compare view. A side whose line number is null shows padding, a header, a notice, a fold or the
/// blank row between two objects.
/// A folded row carries the unchanged rows it stands for. Line numbers count within the part, as XAE counts them;
/// adding the offset gives the line in the file named by Path.
/// </summary>
public sealed record CompareRow(
    CompareRowKind Kind,
    int? OldLine,
    string OldText,
    int? NewLine,
    string NewText,
    IReadOnlyList<CompareRow>? FoldedRows = null,
    int OldLineOffset = 0,
    int NewLineOffset = 0,
    string? Path = null,
    HeaderLevel Level = HeaderLevel.Unit)
{
    public bool IsChange => Kind is CompareRowKind.Changed or CompareRowKind.Deleted or CompareRowKind.Inserted;

    public bool IsCode => IsChange || Kind == CompareRowKind.Unchanged;
}

/// <summary>Lays out the changed parts of units one after another, each under a header, for both sides at once.</summary>
public static class CompareRows
{
    public const int ContextRows = 3;
    public const int MinimumFoldedRows = 4;

    /// <summary>
    /// The file under a title naming its object, such as POU FB_Runner, then its changed parts and objects one after
    /// another with a blank row between two. The file's own object needs no title of its own, so its Variables and
    /// Body come straight under the file's.
    /// </summary>
    public static IReadOnlyList<CompareRow> ForFile(FileChange file, bool ignoreWhitespace = false)
    {
        var rows = new List<CompareRow> { Header(FileTitle(file), HeaderLevel.File) };
        if (file.Units.Count == 0)
        {
            rows.Add(Notice(ChangeText.DescribeEmptyFile(file)));
        }

        foreach (var (unit, index) in file.Units.Select((unit, index) => (unit, index)))
        {
            if (index > 0)
            {
                rows.Add(Spacer);
            }

            var isFileObject = unit.Name == Path.GetFileNameWithoutExtension(file.Path);
            rows.AddRange(ForUnit(unit, ignoreWhitespace, file.Path, withTitle: !isFileObject));
        }

        return rows;
    }

    /// <summary>Several files one after another, as a walkthrough step shows them.</summary>
    public static IReadOnlyList<CompareRow> ForFiles(IReadOnlyList<FileChange> files, bool ignoreWhitespace = false) => files.Count == 0
        ? [Notice("none of this step's files has uncommitted changes")]
        : files.SelectMany((file, index) => ForFile(file, ignoreWhitespace).Prepend(Spacer).Skip(index == 0 ? 1 : 0)).ToList();

    /// <summary>
    /// What the file holds, then its folder in parentheses: POU FB_Runner for a TwinCAT object, else the file's name.
    /// Every file here changed, so only an added, deleted or moved one says how.
    /// </summary>
    public static string FileTitle(FileChange file)
    {
        var kind = Path.GetExtension(file.Path).ToLowerInvariant() switch
        {
            ".tcpou" => "POU",
            ".tcdut" => "DUT",
            ".tcgvl" => "GVL",
            ".tcio" => "Interface",
            _ => null,
        };
        var name = kind is null ? Path.GetFileName(file.Path) : $"{kind} {Path.GetFileNameWithoutExtension(file.Path)}";
        var details = new[]
        {
            Path.GetDirectoryName(file.Path)?.Replace('\\', '/'),
            file.OldPath is not null ? $"moved from {file.OldPath}" : file.Change is ChangeKind.Added or ChangeKind.Deleted ? ChangeText.Describe(file.Change) : null,
        }.Where(detail => !string.IsNullOrEmpty(detail));
        return details.Any() ? $"{name} ({string.Join(" · ", details)})" : name;
    }

    /// <summary>An object's kind and full name, such as Method FB_Backgauge.Execute.</summary>
    public static string UnitTitle(UnitChange unit)
    {
        var name = $"{unit.Kind} {unit.Name}";
        return unit.OldName is not null ? $"{name} (renamed from {unit.OldName})"
            : unit.Change is ChangeKind.Added or ChangeKind.Deleted ? $"{name} ({ChangeText.Describe(unit.Change)})"
            : name;
    }

    public static string WithoutOwner(string unitName) =>
        unitName.IndexOf('.', StringComparison.Ordinal) is var dot and >= 0 ? unitName[(dot + 1)..] : unitName;

    public static IReadOnlyList<CompareRow> ForUnit(UnitChange unit, bool ignoreWhitespace = false, string? path = null, bool withTitle = true)
    {
        var isWholeFile = unit.Name == WholeFileSplitter.UnitName;
        var rows = new List<CompareRow>();
        if (!isWholeFile && withTitle)
        {
            rows.Add(Header(UnitTitle(unit), HeaderLevel.Unit));
        }

        rows.AddRange(unit.MetadataChanges.Select(change => Notice($"non-code change: {change}")));
        foreach (var (part, index) in unit.Parts.Select((part, index) => (part, index)))
        {
            if (!isWholeFile)
            {
                rows.AddRange(index > 0 ? [Spacer, Header(PartLabel(unit.Kind, part.Name), HeaderLevel.Part)] : [Header(PartLabel(unit.Kind, part.Name), HeaderLevel.Part)]);
            }

            rows.AddRange(ForPart(part, ignoreWhitespace, path));
        }

        return rows;
    }

    /// <summary>
    /// The name a part is shown under: an object with code has its Variables and its Body, while a type or a
    /// variable list has only its Declaration.
    /// </summary>
    public static string PartLabel(string unitKind, string partName) => (HasCode(unitKind), partName) switch
    {
        (true, TwinCatSplitter.Declaration) => "Variables",
        (true, TwinCatSplitter.Implementation) => "Body",
        _ => char.ToUpperInvariant(partName[0]) + partName[1..],
    };

    private static bool HasCode(string unitKind) => unitKind is "POU" or "Method" or "Action" or "Transition" or "Get" or "Set";

    private static IEnumerable<CompareRow> ForPart(PartChange part, bool ignoreWhitespace, string? path)
    {
        if (part.Notice is not null)
        {
            yield return Notice(part.Notice);
        }

        // A formatting-only change is still shown, so the reviewer can see what XAE rewrote.
        if (part.Notice is null or UnitComparer.FormattingOnlyNotice)
        {
            foreach (var row in TextDiff.SideBySide(part.OldText, part.NewText, ignoreWhitespace))
            {
                yield return FromSideBySide(row, part, path);
            }
        }
    }

    /// <summary>The choices of how many unchanged lines to show around each change, as SourceTree offers them.</summary>
    public static readonly (string Name, int Lines)[] ContextChoices =
        [("1 line", 1), ("3 lines", 3), ("5 lines", 5), ("10 lines", 10), ("25 lines", 25), ("All lines", int.MaxValue)];

    /// <summary>Folds each long run of unchanged rows into one row, keeping the given rows of context next to each change.</summary>
    public static IReadOnlyList<CompareRow> Fold(IReadOnlyList<CompareRow> rows, int contextRows = ContextRows)
    {
        var folded = new List<CompareRow>();
        var start = 0;
        while (start < rows.Count)
        {
            if (rows[start].Kind != CompareRowKind.Unchanged)
            {
                folded.Add(rows[start++]);
                continue;
            }

            var end = start;
            while (end < rows.Count && rows[end].Kind == CompareRowKind.Unchanged)
            {
                end++;
            }

            var keepBefore = start > 0 && rows[start - 1].IsChange ? Math.Min(contextRows, end - start) : 0;
            var keepAfter = end < rows.Count && rows[end].IsChange ? Math.Min(contextRows, end - start) : 0;
            var hiddenCount = end - start - keepBefore - keepAfter;
            if (hiddenCount < MinimumFoldedRows)
            {
                folded.AddRange(rows.Skip(start).Take(end - start));
            }
            else
            {
                folded.AddRange(rows.Skip(start).Take(keepBefore));
                folded.Add(Folded(rows.Skip(start + keepBefore).Take(hiddenCount).ToList()));
                folded.AddRange(rows.Skip(end - keepAfter).Take(keepAfter));
            }

            start = end;
        }

        return folded;
    }

    /// <summary>
    /// The rows of a unified diff, for one editor: each run of changes shows its removed lines, then its added lines.
    /// Every row carries its shown text on both sides.
    /// </summary>
    public static IReadOnlyList<CompareRow> Unify(IReadOnlyList<CompareRow> rows)
    {
        var unified = new List<CompareRow>();
        var start = 0;
        while (start < rows.Count)
        {
            if (!rows[start].IsChange)
            {
                unified.Add(rows[start++]);
                continue;
            }

            var end = start;
            while (end < rows.Count && rows[end].IsChange)
            {
                end++;
            }

            var run = rows.Skip(start).Take(end - start).ToList();
            unified.AddRange(run.Where(row => row.OldLine is not null)
                .Select(row => row with { Kind = CompareRowKind.Deleted, NewLine = null, NewText = row.OldText }));
            unified.AddRange(run.Where(row => row.NewLine is not null)
                .Select(row => row with { Kind = CompareRowKind.Inserted, OldLine = null, OldText = row.NewText }));
            start = end;
        }

        return unified;
    }

    /// <summary>The file, and its lines on each side, that the run of changed rows starting at this row covers.</summary>
    public static (string? Path, IReadOnlyList<LineSpan> Old, IReadOnlyList<LineSpan> New) FileLines(IReadOnlyList<CompareRow> rows, int start)
    {
        var run = rows.Skip(start).TakeWhile(row => row.IsChange).ToList();
        var oldLines = run.Where(row => row.OldLine is not null).Select(row => row.OldLine!.Value + row.OldLineOffset).ToList();
        var newLines = run.Where(row => row.NewLine is not null).Select(row => row.NewLine!.Value + row.NewLineOffset).ToList();
        return (run.FirstOrDefault()?.Path, SpanOf(oldLines), SpanOf(newLines));
    }

    private static IReadOnlyList<LineSpan> SpanOf(List<int> lines) => lines.Count == 0 ? [] : [new LineSpan(lines.Min(), lines.Max())];

    /// <summary>The first row of each run of changed rows, for jumping from one change to the next.</summary>
    public static IReadOnlyList<int> ChangeStarts(IReadOnlyList<CompareRow> rows) => Enumerable.Range(0, rows.Count)
        .Where(index => rows[index].IsChange && (index == 0 || !rows[index - 1].IsChange))
        .ToList();

    private static CompareRow Header(string text, HeaderLevel level) => new(CompareRowKind.Header, null, text, null, text, Level: level);

    private static CompareRow Spacer => new(CompareRowKind.Spacer, null, "", null, "");

    private static CompareRow Notice(string text) => new(CompareRowKind.Notice, null, text, null, text);

    private static CompareRow Folded(IReadOnlyList<CompareRow> hidden)
    {
        var text = $"⋯ {hidden.Count} unchanged lines";
        return new(CompareRowKind.Folded, null, text, null, text, hidden);
    }

    private static CompareRow FromSideBySide(SideBySideRow row, PartChange part, string? path) => new(
        row.Kind switch
        {
            RowKind.Changed => CompareRowKind.Changed,
            RowKind.Deleted => CompareRowKind.Deleted,
            RowKind.Inserted => CompareRowKind.Inserted,
            _ => CompareRowKind.Unchanged,
        },
        row.OldLine,
        row.OldText,
        row.NewLine,
        row.NewText,
        null,
        part.OldFirstLine - 1,
        part.NewFirstLine - 1,
        path);
}
