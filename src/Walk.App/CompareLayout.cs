namespace Walk.App;

/// <summary>A run of changed rows and the lines it covers on each side. One side may have no lines at all.</summary>
public sealed record ChangeBlock(int FirstRow, int RowCount, int OldStart, int OldCount, int NewStart, int NewCount)
{
    public CompareRowKind Kind => OldCount == 0 ? CompareRowKind.Inserted
        : NewCount == 0 ? CompareRowKind.Deleted
        : CompareRowKind.Changed;
}

/// <summary>
/// Each side's own lines, with no padding, and the change blocks that pair them. Outside the blocks the two sides
/// match line for line; inside a block they can differ in length, so scrolling maps one side onto the other.
/// A unified layout puts every row on both sides, so a single editor shows them all.
/// </summary>
public sealed class CompareLayout
{
    private readonly List<int> _oldRows = [];
    private readonly List<int> _newRows = [];
    private readonly List<ChangeBlock> _blocks = [];
    private readonly List<(int Old, int New)> _anchors = [(0, 0)];
    private readonly int[] _oldLinesBefore;
    private readonly int[] _newLinesBefore;
    private readonly ChangeBlock?[] _blockOfRow;

    public CompareLayout(IReadOnlyList<CompareRow> rows, bool isUnified = false)
    {
        _oldLinesBefore = new int[rows.Count + 1];
        _newLinesBefore = new int[rows.Count + 1];
        _blockOfRow = new ChangeBlock?[rows.Count];
        for (var row = 0; row < rows.Count; row++)
        {
            _oldLinesBefore[row] = _oldRows.Count;
            _newLinesBefore[row] = _newRows.Count;
            if (isUnified || rows[row].Kind != CompareRowKind.Inserted)
            {
                _oldRows.Add(row);
            }

            if (isUnified || rows[row].Kind != CompareRowKind.Deleted)
            {
                _newRows.Add(row);
            }
        }

        _oldLinesBefore[rows.Count] = _oldRows.Count;
        _newLinesBefore[rows.Count] = _newRows.Count;
        foreach (var start in CompareRows.ChangeStarts(rows))
        {
            var end = start;
            while (end < rows.Count && rows[end].IsChange)
            {
                end++;
            }

            var block = new ChangeBlock(
                start,
                end - start,
                _oldLinesBefore[start],
                _oldLinesBefore[end] - _oldLinesBefore[start],
                _newLinesBefore[start],
                _newLinesBefore[end] - _newLinesBefore[start]);
            _blocks.Add(block);
            Array.Fill(_blockOfRow, block, start, end - start);
            _anchors.Add((block.OldStart, block.NewStart));
            _anchors.Add((block.OldStart + block.OldCount, block.NewStart + block.NewCount));
        }

        _anchors.Add((_oldRows.Count, _newRows.Count));
    }

    public IReadOnlyList<ChangeBlock> Blocks => _blocks;

    /// <summary>The row shown on each line of one side.</summary>
    public IReadOnlyList<int> Rows(bool isOldSide) => isOldSide ? _oldRows : _newRows;

    public ChangeBlock? BlockOf(int row) => _blockOfRow[row];

    /// <summary>The line where a row sits on one side; for a row missing on that side, the line it would come before.</summary>
    public int LineOf(int row, bool isOldSide) => isOldSide ? _oldLinesBefore[row] : _newLinesBefore[row];

    /// <summary>
    /// The line on the other side that lines up with a line, which may be fractional. Inside a change block of
    /// different lengths the position is spread evenly, and across a block missing from the source side it jumps.
    /// </summary>
    public double MapLine(double line, bool fromOldSide)
    {
        for (var index = 0; index < _anchors.Count - 1; index++)
        {
            var (from, to) = Anchor(index, fromOldSide);
            var (nextFrom, nextTo) = Anchor(index + 1, fromOldSide);
            if (nextFrom > from && line < nextFrom)
            {
                return to + (line - from) * (nextTo - to) / (nextFrom - from);
            }
        }

        var (lastFrom, lastTo) = Anchor(_anchors.Count - 1, fromOldSide);
        return lastTo + line - lastFrom;
    }

    private (double From, double To) Anchor(int index, bool fromOldSide) => fromOldSide
        ? (_anchors[index].Old, _anchors[index].New)
        : (_anchors[index].New, _anchors[index].Old);
}
