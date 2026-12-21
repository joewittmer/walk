namespace Walk.App;

/// <summary>
/// The repository whose uncommitted changes, HEAD against the working folder, are reviewed, optionally with a
/// walkthrough that explains them step by step. Each reviewed step is committed from here, so what is already
/// staged plays no part.
/// </summary>
public sealed record CompareRequest(string RepositoryPath, string? WalkthroughPath = null)
{
    public const string Usage = "walk [<repo path>] [--walkthrough <file>]";

    /// <summary>Reads the command line. On an error it returns the default request and sets error.</summary>
    public static CompareRequest Parse(IReadOnlyList<string> args, out string? error)
    {
        var defaults = new CompareRequest(Environment.CurrentDirectory);
        var request = defaults;
        error = null;

        for (var index = 0; index < args.Count; index++)
        {
            var argument = args[index];
            switch (argument)
            {
                case "--repo" or "--walkthrough" when index + 1 >= args.Count:
                    error = $"{argument} needs a value. Usage: {Usage}";
                    return defaults;
                case "--repo":
                    request = request with { RepositoryPath = args[++index] };
                    break;
                case "--walkthrough":
                    request = request with { WalkthroughPath = Path.GetFullPath(args[++index]) };
                    break;
                case var option when option.StartsWith('-'):
                    error = $"Unknown option {argument}. Usage: {Usage}";
                    return defaults;
                default:
                    request = request with { RepositoryPath = argument };
                    break;
            }
        }

        return request;
    }
}
