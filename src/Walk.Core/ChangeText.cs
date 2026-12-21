namespace Walk.Core;

/// <summary>Short descriptions of changes, shared by the command line and the app.</summary>
public static class ChangeText
{
    public static (int Inserted, int Deleted) CountLines(UnitChange unit)
    {
        var lines = unit.Parts.SelectMany(part => part.Hunks).SelectMany(hunk => hunk.Lines).ToList();
        return (lines.Count(line => line.Kind == DiffLineKind.Inserted),
            lines.Count(line => line.Kind == DiffLineKind.Deleted));
    }

    public static string DescribePath(FileChange file) =>
        file.OldPath is null ? file.Path : $"{file.Path} (from {file.OldPath})";

    public static string DescribeEmptyFile(FileChange file) => file.Change == ChangeKind.Renamed
        ? "moved, no code changes"
        : "no code changes (layout only, such as line ids or XML formatting)";

    public static string DescribeUnit(UnitChange unit)
    {
        var name = unit.Name == WholeFileSplitter.UnitName ? unit.Name : $"{unit.Kind} {unit.Name}";
        return unit.OldName is null ? name : $"{name} (renamed from {unit.OldName})";
    }

    public static string Symbol(ChangeKind change) => change switch
    {
        ChangeKind.Added => "A",
        ChangeKind.Deleted => "D",
        ChangeKind.Renamed => "R",
        _ => "M",
    };

    public static string Describe(ChangeKind change) => change.ToString().ToLowerInvariant();
}
