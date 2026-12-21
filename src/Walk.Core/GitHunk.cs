using System.Text;
using System.Text.RegularExpressions;

namespace Walk.Core;

/// <summary>
/// One hunk of <c>git diff -U0</c>, kept byte for byte (each byte one Latin-1 character), so it can be staged on its
/// own with its line endings and byte order mark intact.
/// </summary>
/// <param name="FileHeader">The <c>diff --git</c> lines git wrote before the file's first hunk.</param>
/// <param name="Text">The hunk's <c>@@</c> line and its lines.</param>
public sealed partial record GitHunk(
    string Path,
    string FileHeader,
    int OldStart,
    int OldCount,
    int NewStart,
    int NewCount,
    string Text)
{
    /// <summary>The file and the lines changed, so a hunk keeps its identity when lines above it come or go.</summary>
    public string Key => $"{Path}\n{Text[(Text.IndexOf('\n') + 1)..]}";

    /// <summary>The hunk's removed and added lines as text, without their markers.</summary>
    public (string Old, string New) Lines()
    {
        var oldLines = new StringBuilder();
        var newLines = new StringBuilder();
        foreach (var line in Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(Text)).Split('\n').Skip(1))
        {
            var target = line.StartsWith('-') ? oldLines : line.StartsWith('+') ? newLines : null;
            target?.Append(line.AsSpan(1).TrimEnd('\r')).Append('\n');
        }

        return (oldLines.ToString().TrimEnd('\n'), newLines.ToString().TrimEnd('\n'));
    }

    /// <summary>Whether the hunk removes any of the old lines or adds any of the new lines.</summary>
    public bool Touches(IReadOnlyList<LineSpan> oldLines, IReadOnlyList<LineSpan> newLines) =>
        (OldCount > 0 && oldLines.Any(span => span.Overlaps(OldStart, OldStart + OldCount - 1)))
        || (NewCount > 0 && newLines.Any(span => span.Overlaps(NewStart, NewStart + NewCount - 1)));

    /// <summary>
    /// The hunk with its removed lines placed on the file as it was before the earlier hunks, which made the file
    /// those lines are in. Removed lines that the earlier hunks added have no place there and are left out. The hunk
    /// is then for finding where it is shown, not for staging.
    /// </summary>
    public GitHunk OnLinesBefore(IReadOnlyList<GitHunk> earlier)
    {
        var lines = Enumerable.Range(OldStart, OldCount).Select(line => LineBefore(line, earlier)).OfType<int>().ToList();
        return lines.Count == 0
            ? this with { OldCount = 0 }
            : this with { OldStart = lines.Min(), OldCount = lines.Max() - lines.Min() + 1 };
    }

    private static int? LineBefore(int line, IReadOnlyList<GitHunk> earlier)
    {
        var shift = 0;
        foreach (var hunk in earlier)
        {
            if (line >= hunk.NewStart && line < hunk.NewStart + hunk.NewCount)
            {
                return null;
            }

            if (hunk.NewStart + Math.Max(hunk.NewCount, 1) - 1 < line)
            {
                shift += hunk.NewCount - hunk.OldCount;
            }
        }

        return line - shift;
    }

    /// <summary>
    /// The places a hunk that only adds or only removes lines can also sit and give the same file, nearest first:
    /// it moves past a line that repeats its own first or last line. Git may start a new method inside the closing
    /// lines of the one above it, and moved down past them it no longer touches that method.
    /// </summary>
    /// <param name="lines">The file the hunk's lines are in: the new file for added lines, the old one for removed.</param>
    /// <param name="others">The file's other hunks, which a hunk never moves past.</param>
    public IEnumerable<GitHunk> Places(IReadOnlyList<string> lines, IReadOnlyList<GitHunk> others)
    {
        yield return this;
        if ((OldCount == 0) == (NewCount == 0) || Text.Contains("\n\\", StringComparison.Ordinal))
        {
            yield break;
        }

        var (start, count) = OldCount == 0 ? (NewStart, NewCount) : (OldStart, OldCount);
        bool IsFree(int line) => line >= 1 && line <= lines.Count
            && !others.Any(other => other != this && (OldCount == 0
                ? other.NewStart <= line && line <= other.NewStart + Math.Max(other.NewCount, 1) - 1
                : other.OldStart <= line && line <= other.OldStart + Math.Max(other.OldCount, 1) - 1));
        bool IsSame(int line, int other) => lines[line - 1].TrimEnd('\r') == lines[other - 1].TrimEnd('\r');

        var block = SplitKeepingNewlines(Text).Skip(1).ToList();
        var (down, downBlock) = (0, block.ToList());
        var (up, upBlock) = (0, block.ToList());
        while (true)
        {
            var canGoDown = IsFree(start + count + down) && IsSame(start + count + down, start + down);
            var canGoUp = IsFree(start - up - 1) && IsSame(start - up - 1, start + count - up - 1);
            if (!canGoDown && !canGoUp)
            {
                yield break;
            }

            if (canGoDown)
            {
                down++;
                downBlock.Add(downBlock[0]);
                downBlock.RemoveAt(0);
                yield return MovedBy(down, downBlock);
            }

            if (canGoUp)
            {
                up++;
                upBlock.Insert(0, upBlock[^1]);
                upBlock.RemoveAt(upBlock.Count - 1);
                yield return MovedBy(-up, upBlock);
            }
        }
    }

    private GitHunk MovedBy(int lines, IReadOnlyList<string> block)
    {
        var (oldStart, newStart) = (OldStart + lines, NewStart + lines);
        return this with
        {
            OldStart = oldStart,
            NewStart = newStart,
            Text = $"@@ -{oldStart},{OldCount} +{newStart},{NewCount} @@\n" + string.Concat(block),
        };
    }

    /// <summary>
    /// A patch of the given hunks that <c>git apply --unidiff-zero</c> takes. Without context lines git places an
    /// added line by its new line number, so each hunk is numbered as if the patch's hunks were the only changes.
    /// </summary>
    public static string Patch(IEnumerable<GitHunk> hunks) => string.Concat(hunks
        .GroupBy(hunk => hunk.Path, StringComparer.Ordinal)
        .Select(file => file.First().FileHeader + string.Concat(OnlyThese(file.OrderBy(hunk => hunk.OldStart)).Select(hunk => hunk.Text))));

    // -U0 numbers an addition's new side from the line after its old line, and a removal's from the line before.
    private static IEnumerable<GitHunk> OnlyThese(IEnumerable<GitHunk> hunks)
    {
        var shift = 0;
        foreach (var hunk in hunks)
        {
            var newStart = hunk.OldStart + shift + (hunk.OldCount == 0 ? 1 : 0) - (hunk.NewCount == 0 ? 1 : 0);
            yield return hunk with
            {
                NewStart = newStart,
                Text = $"@@ -{hunk.OldStart},{hunk.OldCount} +{newStart},{hunk.NewCount} @@\n" + hunk.Text[(hunk.Text.IndexOf('\n') + 1)..],
            };
            shift += hunk.NewCount - hunk.OldCount;
        }
    }

    /// <summary>Reads the hunks of the given files out of <c>git diff -U0</c> output decoded as Latin-1.</summary>
    public static IReadOnlyList<GitHunk> Parse(string output, IEnumerable<string> paths)
    {
        var pathsByHeader = paths.Distinct(StringComparer.Ordinal).ToDictionary(
            path => $"diff --git a/{AsLatin1(path)} b/{AsLatin1(path)}",
            path => path,
            StringComparer.Ordinal);
        var hunks = new List<GitHunk>();
        string? path = null;
        var header = new StringBuilder();
        var hunk = new StringBuilder();
        Match? range = null;

        void EndHunk()
        {
            if (path is not null && range is not null)
            {
                hunks.Add(new GitHunk(
                    path,
                    header.ToString(),
                    int.Parse(range.Groups[1].Value),
                    range.Groups[2].Success ? int.Parse(range.Groups[2].Value) : 1,
                    int.Parse(range.Groups[3].Value),
                    range.Groups[4].Success ? int.Parse(range.Groups[4].Value) : 1,
                    hunk.ToString()));
            }

            hunk.Clear();
            range = null;
        }

        foreach (var line in SplitKeepingNewlines(output))
        {
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                EndHunk();
                path = pathsByHeader.GetValueOrDefault(line.TrimEnd('\n'));
                header.Clear().Append(line);
            }
            else if (line.StartsWith("@@ ", StringComparison.Ordinal))
            {
                EndHunk();
                range = HunkRange().Match(line);
                hunk.Append(line);
            }
            else if (range is null)
            {
                header.Append(line);
            }
            else
            {
                hunk.Append(line);
            }
        }

        EndHunk();
        return hunks;
    }

    private static string AsLatin1(string text) => Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(text));

    private static IEnumerable<string> SplitKeepingNewlines(string text)
    {
        var start = 0;
        while (start < text.Length)
        {
            var end = text.IndexOf('\n', start);
            end = end < 0 ? text.Length : end + 1;
            yield return text[start..end];
            start = end;
        }
    }

    [GeneratedRegex(@"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@")]
    private static partial Regex HunkRange();
}
