namespace Walk.Core;

/// <summary>A run of 1-based line numbers in a file, both ends included.</summary>
public sealed record LineSpan(int First, int Last)
{
    public static readonly IReadOnlyList<LineSpan> WholeFile = [new LineSpan(1, int.MaxValue)];

    public bool Overlaps(int first, int last) => first <= Last && First <= last;
}
