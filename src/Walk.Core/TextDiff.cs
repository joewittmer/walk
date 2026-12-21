using DiffPlex;
using DiffPlex.Model;

namespace Walk.Core;

public enum DiffLineKind
{
    Context,
    Deleted,
    Inserted,
}

public sealed record DiffLine(DiffLineKind Kind, string Text);

public enum RowKind
{
    Unchanged,
    Changed,
    Deleted,
    Inserted,
}

/// <summary>One row of a side-by-side view. A side whose line number is null is padding.</summary>
public sealed record SideBySideRow(RowKind Kind, int? OldLine, string OldText, int? NewLine, string NewText);

public sealed record TextRange(int Start, int Length);

/// <summary>A unified-diff hunk. Line numbers are 1-based within the compared text.</summary>
public sealed record DiffHunk(int OldStart, int OldCount, int NewStart, int NewCount, IReadOnlyList<DiffLine> Lines);

public static class TextDiff
{
    public const int DefaultContextLines = 3;

    public static IReadOnlyList<DiffHunk> Compute(string oldText, string newText, int contextLines = DefaultContextLines)
    {
        var result = Differ.Instance.CreateDiffs(oldText, newText, false, false, LineChunker.Instance);
        var blocks = result.DiffBlocks;
        var hunks = new List<DiffHunk>();

        var first = 0;
        while (first < blocks.Count)
        {
            var last = first;
            while (last + 1 < blocks.Count
                && blocks[last + 1].DeleteStartA - OldEnd(blocks[last]) <= 2 * contextLines)
            {
                last++;
            }

            hunks.Add(BuildHunk(result, first, last, contextLines));
            first = last + 1;
        }

        return hunks;
    }

    /// <summary>
    /// Lines up two texts for a side-by-side view. A deleted line and an inserted line at the same place share a row
    /// as a change. Padding fills the shorter side, so both sides always have the same number of rows. Ignoring
    /// whitespace compares lines with all whitespace removed, but each row still shows its lines as they are.
    /// </summary>
    public static IReadOnlyList<SideBySideRow> SideBySide(string oldText, string newText, bool ignoreWhitespace = false)
    {
        IChunker chunker = ignoreWhitespace ? WhitespaceFreeLineChunker.Instance : LineChunker.Instance;
        var blocks = Differ.Instance.CreateDiffs(oldText, newText, false, false, chunker).DiffBlocks;
        var oldLines = SplitLines(oldText);
        var newLines = SplitLines(newText);
        var endOfText = new DiffBlock(oldLines.Count, 0, newLines.Count, 0);
        var rows = new List<SideBySideRow>();

        var oldIndex = 0;
        var newIndex = 0;
        foreach (var block in blocks.Append(endOfText))
        {
            for (; oldIndex < block.DeleteStartA; oldIndex++, newIndex++)
            {
                rows.Add(new SideBySideRow(
                    RowKind.Unchanged, oldIndex + 1, oldLines[oldIndex], newIndex + 1, newLines[newIndex]));
            }

            for (var offset = 0; offset < Math.Max(block.DeleteCountA, block.InsertCountB); offset++)
            {
                var hasOld = offset < block.DeleteCountA;
                var hasNew = offset < block.InsertCountB;
                var kind = hasOld && hasNew ? RowKind.Changed : hasOld ? RowKind.Deleted : RowKind.Inserted;
                rows.Add(new SideBySideRow(
                    kind,
                    hasOld ? oldIndex + offset + 1 : null,
                    hasOld ? oldLines[oldIndex + offset] : "",
                    hasNew ? newIndex + offset + 1 : null,
                    hasNew ? newLines[newIndex + offset] : ""));
            }

            oldIndex += block.DeleteCountA;
            newIndex += block.InsertCountB;
        }

        return rows;
    }

    /// <summary>
    /// The words that differ between two versions of a line, as character ranges in each version. Ignoring
    /// whitespace leaves out ranges that are only whitespace.
    /// </summary>
    public static (IReadOnlyList<TextRange> Old, IReadOnlyList<TextRange> New) ChangedWords(
        string oldLine,
        string newLine,
        bool ignoreWhitespace = false)
    {
        var result = Differ.Instance.CreateDiffs(oldLine, newLine, false, false, WordChunker.Instance);
        var oldRanges = ToRanges(result.PiecesOld, result.DiffBlocks.Select(block => (block.DeleteStartA, block.DeleteCountA)));
        var newRanges = ToRanges(result.PiecesNew, result.DiffBlocks.Select(block => (block.InsertStartB, block.InsertCountB)));
        return ignoreWhitespace
            ? (WithoutBlankRanges(oldLine, oldRanges), WithoutBlankRanges(newLine, newRanges))
            : (oldRanges, newRanges);
    }

    private static List<TextRange> WithoutBlankRanges(string line, IEnumerable<TextRange> ranges) => ranges
        .Where(range => !string.IsNullOrWhiteSpace(line.Substring(range.Start, range.Length)))
        .ToList();

    public static IReadOnlyList<string> SplitLines(string text)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (normalized.EndsWith('\n'))
        {
            normalized = normalized[..^1];
        }

        return normalized.Length == 0 ? [] : normalized.Split('\n');
    }

    /// <summary>True when the texts differ only in whitespace, the kind of change XAE makes when it rewrites a file.</summary>
    public static bool DiffersOnlyInWhitespace(string oldText, string newText) =>
        string.Equals(WithoutWhitespace(oldText), WithoutWhitespace(newText), StringComparison.Ordinal);

    private static string WithoutWhitespace(string text) =>
        string.Concat(text.Where(character => !char.IsWhiteSpace(character)));

    private static int OldEnd(DiffBlock block) => block.DeleteStartA + block.DeleteCountA;

    private static DiffHunk BuildHunk(DiffResult result, int firstBlock, int lastBlock, int contextLines)
    {
        var oldLines = result.PiecesOld;
        var newLines = result.PiecesNew;
        var blocks = result.DiffBlocks;

        var oldStart = Math.Max(0, blocks[firstBlock].DeleteStartA - contextLines);
        var oldEnd = Math.Min(oldLines.Count, OldEnd(blocks[lastBlock]) + contextLines);
        var newStart = oldStart + blocks[firstBlock].InsertStartB - blocks[firstBlock].DeleteStartA;

        var lines = new List<DiffLine>();
        var oldIndex = oldStart;
        for (var index = firstBlock; index <= lastBlock; index++)
        {
            var block = blocks[index];
            for (; oldIndex < block.DeleteStartA; oldIndex++)
            {
                lines.Add(new DiffLine(DiffLineKind.Context, oldLines[oldIndex]));
            }

            for (var offset = 0; offset < block.DeleteCountA; offset++)
            {
                lines.Add(new DiffLine(DiffLineKind.Deleted, oldLines[block.DeleteStartA + offset]));
            }

            for (var offset = 0; offset < block.InsertCountB; offset++)
            {
                lines.Add(new DiffLine(DiffLineKind.Inserted, newLines[block.InsertStartB + offset]));
            }

            oldIndex = OldEnd(block);
        }

        for (; oldIndex < oldEnd; oldIndex++)
        {
            lines.Add(new DiffLine(DiffLineKind.Context, oldLines[oldIndex]));
        }

        var oldCount = oldEnd - oldStart;
        var newCount = lines.Count(line => line.Kind != DiffLineKind.Deleted);
        return new DiffHunk(StartLine(oldStart, oldCount), oldCount, StartLine(newStart, newCount), newCount, lines);
    }

    // As in unified diff, an empty range starts at the line before it.
    private static int StartLine(int index, int count) => count == 0 ? index : index + 1;

    private static List<TextRange> ToRanges(IReadOnlyList<string> pieces, IEnumerable<(int Start, int Count)> blocks)
    {
        var offsets = new int[pieces.Count + 1];
        for (var index = 0; index < pieces.Count; index++)
        {
            offsets[index + 1] = offsets[index] + pieces[index].Length;
        }

        return blocks
            .Where(block => block.Count > 0)
            .Select(block => new TextRange(offsets[block.Start], offsets[block.Start + block.Count] - offsets[block.Start]))
            .ToList();
    }

    /// <summary>Splits a line into identifiers, runs of whitespace and single symbols, which join back into the line.</summary>
    private sealed class WordChunker : IChunker
    {
        public static readonly WordChunker Instance = new();

        public IReadOnlyList<string> Chunk(string text)
        {
            var words = new List<string>();
            var start = 0;
            while (start < text.Length)
            {
                var end = start + 1;
                if (IsWordCharacter(text[start]) || char.IsWhiteSpace(text[start]))
                {
                    var isWhiteSpace = char.IsWhiteSpace(text[start]);
                    while (end < text.Length && (isWhiteSpace ? char.IsWhiteSpace(text[end]) : IsWordCharacter(text[end])))
                    {
                        end++;
                    }
                }

                words.Add(text[start..end]);
                start = end;
            }

            return words;
        }

        private static bool IsWordCharacter(char character) => char.IsLetterOrDigit(character) || character == '_';
    }

    private sealed class LineChunker : IChunker
    {
        public static readonly LineChunker Instance = new();

        public IReadOnlyList<string> Chunk(string text) => SplitLines(text);
    }

    private sealed class WhitespaceFreeLineChunker : IChunker
    {
        public static readonly WhitespaceFreeLineChunker Instance = new();

        public IReadOnlyList<string> Chunk(string text) => SplitLines(text).Select(WithoutWhitespace).ToList();
    }
}
