using System.Security.Cryptography;
using System.Text;

namespace Walk.Core;

/// <summary>
/// A part of a file's change that is approved and committed on its own: a group of hunks, or the whole file when it
/// was added, deleted or moved, or changed without text hunks. The key stays the same while the change does, so an
/// approval outlives a reload and is dropped once the change is edited.
/// </summary>
public sealed record ChangePiece(string Key, IReadOnlyList<GitHunk> Hunks)
{
    public bool IsWholeFile => Hunks.Count == 0;

    public bool Touches(IReadOnlyList<LineSpan> oldLines, IReadOnlyList<LineSpan> newLines) =>
        IsWholeFile || Hunks.Any(hunk => hunk.Touches(oldLines, newLines));

    /// <summary>The piece with its removed lines placed on the file as it was before the earlier hunks; see <see cref="GitHunk.OnLinesBefore"/>.</summary>
    public ChangePiece OnLinesBefore(IReadOnlyList<GitHunk> earlier) =>
        earlier.Count == 0 ? this : this with { Hunks = Hunks.Select(hunk => hunk.OnLinesBefore(earlier)).ToList() };

    public static ChangePiece WholeFile(string path, ChangeKind change, string content) => new(
        $"{path}\n{change}\n{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)))}",
        []);

    /// <summary>
    /// Groups a file's hunks. Each hunk first takes the place, of those that give the same file, where it touches the
    /// fewest units. A hunk that still crosses from one unit into another, as git's line diff does when a method
    /// moves, goes together with every other hunk on those units, so a commit never holds half a unit.
    /// </summary>
    /// <param name="beforeLines">The old file's lines, for placing hunks that only remove lines.</param>
    /// <param name="afterLines">The new file's lines, for placing hunks that only add lines.</param>
    public static IReadOnlyList<ChangePiece> Group(
        IReadOnlyList<GitHunk> hunks,
        IReadOnlyList<ReviewUnit> before,
        IReadOnlyList<ReviewUnit> after,
        IReadOnlyList<string> beforeLines,
        IReadOnlyList<string> afterLines)
    {
        hunks = hunks
            .Select(hunk => hunk.Places(hunk.OldCount == 0 ? afterLines : beforeLines, hunks)
                .MinBy(place => TouchedUnits(place, before, after).Count)!)
            .ToList();
        var touched = hunks.Select(hunk => TouchedUnits(hunk, before, after)).ToList();
        var groups = Enumerable.Range(0, hunks.Count).ToArray();
        int GroupOf(int index) => groups[index] == index ? index : groups[index] = GroupOf(groups[index]);

        for (var crossing = 0; crossing < hunks.Count; crossing++)
        {
            if (touched[crossing].Count < 2)
            {
                continue;
            }

            for (var other = 0; other < hunks.Count; other++)
            {
                if (touched[other].Overlaps(touched[crossing]))
                {
                    groups[GroupOf(other)] = GroupOf(crossing);
                }
            }
        }

        return Enumerable.Range(0, hunks.Count)
            .GroupBy(GroupOf)
            .Select(group => group.Select(index => hunks[index]).ToList())
            .Select(group => new ChangePiece(string.Join("\n", group.Select(hunk => hunk.Key)), group))
            .ToList();
    }

    // A unit is the same unit in both versions when it keeps its id, so a moved or renamed method joins up.
    private static HashSet<string> TouchedUnits(GitHunk hunk, IReadOnlyList<ReviewUnit> before, IReadOnlyList<ReviewUnit> after) =>
        before.Where(unit => hunk.Touches(unit.Lines, []))
            .Concat(after.Where(unit => hunk.Touches([], unit.Lines)))
            .Select(unit => unit.Id ?? unit.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
}
