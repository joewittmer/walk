namespace Walk.Cli;

public sealed record DiffOptions(
    string RepositoryPath,
    bool StagedOnly,
    bool SummaryOnly,
    IReadOnlyList<string> Pathspecs)
{
    public const string Usage = """
        Usage:
          walk-cli diff [--repo <path>] [--staged] [--summary] [-- <pathspec>...]
              Uncommitted changes: HEAD against the working folder (untracked files included),
              or against the staged files with --staged.

        TwinCAT files are diffed per POU, method, property accessor, action and transition.
        --summary lists the changed units without their hunks.
        """;

    public static DiffOptions? Parse(IReadOnlyList<string> arguments, out string? error)
    {
        error = null;
        var repositoryPath = Directory.GetCurrentDirectory();
        var stagedOnly = false;
        var summaryOnly = false;
        var pathspecs = new List<string>();

        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            if (argument == "--")
            {
                pathspecs.AddRange(arguments.Skip(index + 1));
                break;
            }

            switch (argument)
            {
                case "--staged":
                    stagedOnly = true;
                    continue;
                case "--summary":
                    summaryOnly = true;
                    continue;
            }

            if (argument != "--repo")
            {
                error = $"Unknown argument: {argument}";
                return null;
            }

            if (index + 1 >= arguments.Count)
            {
                error = $"{argument} needs a value.";
                return null;
            }

            repositoryPath = arguments[++index];
        }

        return new DiffOptions(repositoryPath, stagedOnly, summaryOnly, pathspecs);
    }
}
