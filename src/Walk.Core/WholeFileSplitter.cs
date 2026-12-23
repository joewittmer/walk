namespace Walk.Core;

public sealed class WholeFileSplitter : IFileSplitter
{
    public const string UnitName = "(whole file)";

    public static readonly WholeFileSplitter Instance = new();

    public bool CanSplit(string path) => true;

    public IReadOnlyList<ReviewUnit> Split(string path, string content)
    {
        var part = content.Contains('\0')
            ? new UnitPart("content", content, "binary file changed")
            : new UnitPart("content", content, Source: Range.All);

        return [new ReviewUnit("File", UnitName, null, [part], new Dictionary<string, string>(), LineSpan.WholeFile)];
    }
}
