using Walk.Core;

namespace Walk.TwinCat;

public static class TwinCatSplitters
{
    public static IReadOnlyList<IFileSplitter> All { get; } = [new TwinCatSplitter(), new SafetyProjectSplitter()];
}
