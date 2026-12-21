using Walk.Core;

namespace Walk.TwinCat;

/// <summary>TwinSAFE projects are never explained or diffed; a change only asks for the CRC to be confirmed.</summary>
public sealed class SafetyProjectSplitter : IFileSplitter
{
    public const string Notice = "safety project changed, confirm the CRC in the TwinSAFE editor";

    public bool CanSplit(string path) => path.EndsWith(".sds", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<ReviewUnit> Split(string path, string content) =>
    [
        new ReviewUnit(
            "Safety project",
            WholeFileSplitter.UnitName,
            null,
            [new UnitPart("content", content, Notice)],
            new Dictionary<string, string>(),
            LineSpan.WholeFile),
    ];
}
