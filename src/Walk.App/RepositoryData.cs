namespace Walk.App;

/// <summary>
/// Where walk keeps what belongs to one repository, such as its walkthrough and the progress through it: a folder
/// named after the repository under ~/.walk, so nothing is written inside the clone. It is in the user's profile
/// rather than in AppData, which programs started from a packaged app such as Claude see a copy of.
/// </summary>
public static class RepositoryData
{
    public const string FolderVariable = "WALK_DATA";

    public static string Root => Environment.GetEnvironmentVariable(FolderVariable) is { Length: > 0 } folder
        ? folder
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".walk");

    public static string FolderFor(string repositoryRoot) => Path.Combine(Root, Path.GetFileName(repositoryRoot.TrimEnd('/', '\\')));

    /// <summary>The walkthrough /walk writes for the repository, opened when none is named.</summary>
    public static string WalkthroughFor(string repositoryRoot) => Path.Combine(FolderFor(repositoryRoot), "walkthrough.json");

    public static string ProgressFor(string repositoryRoot) => Path.Combine(FolderFor(repositoryRoot), "progress.json");
}
