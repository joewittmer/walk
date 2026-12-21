namespace Walk.Core;

/// <summary>
/// A short, plain-language commit message for the approved changes: what was done to which objects, such as
/// "update FB_Conveyor.UpdateSpeed and add FB_Conveyor.Ramp". Past a few objects it names the files instead.
/// </summary>
public static class CommitMessage
{
    private const int MostNamed = 3;
    private static readonly string[] TwinCatExtensions = [".tcpou", ".tcdut", ".tcgvl", ".tcio"];
    private static readonly string[] Verbs = ["add", "update", "rename", "remove"];

    /// <summary>A message in lowercase, like the repository's own commits, naming what was approved.</summary>
    /// <param name="changes">Each approved object with its file; a file without objects has none.</param>
    public static string Suggest(IReadOnlyList<(FileChange File, UnitChange? Unit)> changes) => Describe(changes).ToLowerInvariant();

    /// <summary>
    /// A step's title as its commit message, in lowercase and without a leading label such as "Close: ", since the
    /// repository's commits have no colon.
    /// </summary>
    public static string FromTitle(string title) => title[(title.IndexOf(": ", StringComparison.Ordinal) + 1)..].Trim().ToLowerInvariant();

    private static string Describe(IReadOnlyList<(FileChange File, UnitChange? Unit)> changes)
    {
        var named = changes.Select(change => change.Unit is { } unit && unit.Name != WholeFileSplitter.UnitName
                ? (Verb: Verb(unit.Change), Name: unit.OldName is null ? unit.Name : $"{unit.OldName} to {unit.Name}")
                : (Verb: Verb(change.File.Change), Name: FileName(change.File)))
            .Distinct()
            .ToList();
        if (named.Count > MostNamed)
        {
            var files = changes.Select(change => FileName(change.File)).Distinct().ToList();
            return files.Count > MostNamed ? $"update {files.Count} files" : $"update {Join(files)}";
        }

        return Join(named
            .GroupBy(change => change.Verb)
            .OrderBy(group => Array.IndexOf(Verbs, group.Key))
            .Select(group => $"{group.Key} {Join(group.Select(change => change.Name).ToList())}")
            .ToList());
    }

    private static string Verb(ChangeKind change) => change switch
    {
        ChangeKind.Added => "add",
        ChangeKind.Deleted => "remove",
        ChangeKind.Renamed => "rename",
        _ => "update",
    };

    // A TwinCAT file is named after the object it holds, so FB_Conveyor reads better than FB_Conveyor.TcPOU.
    private static string FileName(FileChange file) =>
        TwinCatExtensions.Contains(Path.GetExtension(file.Path).ToLowerInvariant())
            ? Path.GetFileNameWithoutExtension(file.Path)
            : Path.GetFileName(file.Path);

    private static string Join(IReadOnlyList<string> items) => items.Count <= 1
        ? string.Concat(items)
        : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";
}
