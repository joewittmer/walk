using System.Diagnostics;
using System.Text;

namespace Walk.Core;

public sealed record ChangedPath(ChangeKind Change, string Path, string? OldPath = null);

/// <param name="Branch">The branch the checked-out one goes into, such as origin/develop.</param>
/// <param name="Commit">Where the checked-out branch left it.</param>
/// <param name="Commits">The commits since then, newest first, each as its short id and subject.</param>
public sealed record BranchBase(string Branch, string Commit, IReadOnlyList<string> Commits);

public sealed class GitException(string message) : Exception(message);

/// <summary>
/// A repository through the git command line, so it behaves like the user's own terminal. Besides reading, it can
/// stage and commit; it never touches the files on disk, switches branches, fetches or pushes.
/// </summary>
public sealed class GitRepository
{
    /// <summary>The revision text that reads a file from the index (the staged version).</summary>
    public const string Index = "";

    private GitRepository(string root)
    {
        Root = root;
    }

    public string Root { get; }

    /// <summary>Whether a folder is in a repository: it or a folder above it holds .git, a folder or a worktree's file.</summary>
    public static bool IsInRepository(string path)
    {
        for (var folder = new DirectoryInfo(Path.GetFullPath(path)); folder is not null; folder = folder.Parent)
        {
            if (Path.Exists(Path.Combine(folder.FullName, ".git")))
            {
                return true;
            }
        }

        return false;
    }

    public static async Task<GitRepository> OpenAsync(string path, CancellationToken cancellationToken)
    {
        var root = await RunAsync(path, cancellationToken, "rev-parse", "--show-toplevel");
        return new GitRepository(Path.GetFullPath(root.Trim()));
    }

    /// <summary>The checked-out branch, or the short commit id when no branch is checked out.</summary>
    public async Task<string> CurrentBranchAsync(CancellationToken cancellationToken)
    {
        var branch = (await RunAsync(Root, cancellationToken, "branch", "--show-current")).Trim();
        return branch.Length > 0 ? branch : (await RunAsync(Root, cancellationToken, "rev-parse", "--short", "HEAD")).Trim();
    }

    /// <summary>
    /// Where the checked-out branch left the branch it goes into: the first of develop and main, on origin or else
    /// here, that it shares history with. Null when there is none.
    /// </summary>
    public async Task<BranchBase?> BranchBaseAsync(CancellationToken cancellationToken)
    {
        foreach (var branch in (string[])["origin/develop", "develop", "origin/main", "main", "origin/master", "master"])
        {
            try
            {
                var commit = (await RunAsync(Root, cancellationToken, "merge-base", "HEAD", branch)).Trim();
                var commits = await RunAsync(Root, cancellationToken, "log", "--format=%h %s", $"{commit}..HEAD");
                return new BranchBase(branch, commit, commits.Split('\n', StringSplitOptions.RemoveEmptyEntries));
            }
            catch (GitException)
            {
            }
        }

        return null;
    }

    /// <summary>
    /// The hunks between the revisions, or of the one revision against the working folder, for the given tracked
    /// files. Pathspecs, if any, keep git from comparing the rest.
    /// </summary>
    public async Task<IReadOnlyList<GitHunk>> HunksAsync(
        IReadOnlyList<string> revisions,
        IEnumerable<string> paths,
        IReadOnlyList<string> pathspecs,
        CancellationToken cancellationToken)
    {
        var output = await RunRawAsync(
            Root,
            null,
            cancellationToken,
            [
                "-c", "core.quotePath=false", "diff", "-U0", "--no-color", "--no-ext-diff", "--no-textconv", "--no-renames",
                "--src-prefix=a/", "--dst-prefix=b/", .. revisions, "--", .. pathspecs,
            ]);
        return GitHunk.Parse(Encoding.Latin1.GetString(output), paths);
    }

    public async Task<IReadOnlyList<string>> StagedPathsAsync(CancellationToken cancellationToken)
    {
        var output = await RunAsync(Root, cancellationToken, "diff", "--cached", "--name-only", "-z");
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Stages a patch of <c>-U0</c> hunks, leaving the working folder alone.</summary>
    public Task ApplyToIndexAsync(string patch, CancellationToken cancellationToken) => RunRawAsync(
        Root,
        Encoding.Latin1.GetBytes(patch),
        cancellationToken,
        "apply", "--cached", "--unidiff-zero", "--whitespace=nowarn", "-");

    public Task AddAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
        RunAsync(Root, cancellationToken, ["add", "--", .. paths]);

    public Task RemoveFromIndexAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
        RunAsync(Root, cancellationToken, ["rm", "--cached", "--quiet", "--", .. paths]);

    /// <summary>Puts the index entries of these paths back to HEAD.</summary>
    public Task UnstageAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
        RunAsync(Root, cancellationToken, ["reset", "--quiet", "--", .. paths]);

    public Task CommitAsync(string message, CancellationToken cancellationToken) =>
        RunAsync(Root, cancellationToken, "commit", "--quiet", "-m", message);

    public async Task<string> ShortHeadAsync(CancellationToken cancellationToken) =>
        (await RunAsync(Root, cancellationToken, "rev-parse", "--short", "HEAD")).Trim();

    public Task<string> ReadFileAsync(string revision, string path, CancellationToken cancellationToken) =>
        RunAsync(Root, cancellationToken, "show", $"{revision}:{path}");

    /// <summary>Reads files as ReadFileAsync does, all of them with one git, as starting each git takes a while.</summary>
    public async Task<IReadOnlyList<string>> ReadFilesAsync(
        IReadOnlyList<(string Revision, string Path)> files,
        CancellationToken cancellationToken)
    {
        if (files.Count == 0)
        {
            return [];
        }

        var requests = Encoding.UTF8.GetBytes(string.Concat(files.Select(file => $"{file.Revision}:{file.Path}\n")));
        var output = await RunRawAsync(Root, requests, cancellationToken, "cat-file", "--batch");
        var texts = new List<string>();
        var position = 0;
        foreach (var (revision, path) in files)
        {
            // Each file comes as "<object> blob <size>", its content and a newline; one that isn't there, as "<request> missing".
            var headerEnd = Array.IndexOf(output, (byte)'\n', position);
            var header = Encoding.UTF8.GetString(output, position, headerEnd - position);
            if (header.Split(' ') is not [_, "blob", var size])
            {
                throw new GitException($"git cat-file could not read {revision}:{path}: {header}");
            }

            texts.Add(Text(output.AsSpan(headerEnd + 1, int.Parse(size))));
            position = headerEnd + 1 + int.Parse(size) + 1;
        }

        return texts;
    }

    public async Task<string> ReadWorkingFileAsync(string path, CancellationToken cancellationToken) =>
        await File.ReadAllTextAsync(System.IO.Path.Combine(Root, path), cancellationToken);

    /// <summary>Runs <c>git diff --name-status</c> with the given revisions or options, such as <c>--cached</c>.</summary>
    public async Task<IReadOnlyList<ChangedPath>> DiffNameStatusAsync(
        IReadOnlyList<string> revisions,
        IReadOnlyList<string> pathspecs,
        CancellationToken cancellationToken)
    {
        string[] arguments = ["diff", "--name-status", "-z", "-M", .. revisions, "--", .. pathspecs];
        var output = await RunAsync(Root, cancellationToken, arguments);
        return ParseNameStatus(output);
    }

    public async Task<IReadOnlyList<string>> UntrackedFilesAsync(
        IReadOnlyList<string> pathspecs,
        CancellationToken cancellationToken)
    {
        string[] arguments = ["ls-files", "--others", "--exclude-standard", "-z", "--", .. pathspecs];
        var output = await RunAsync(Root, cancellationToken, arguments);
        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    public static IReadOnlyList<ChangedPath> ParseNameStatus(string output)
    {
        var fields = output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var paths = new List<ChangedPath>();

        for (var index = 0; index < fields.Length; index++)
        {
            var status = fields[index][0];
            if (status is 'R' or 'C')
            {
                var oldPath = fields[++index];
                var newPath = fields[++index];
                paths.Add(status == 'R'
                    ? new ChangedPath(ChangeKind.Renamed, newPath, oldPath)
                    : new ChangedPath(ChangeKind.Added, newPath));
                continue;
            }

            var change = status switch
            {
                'A' => ChangeKind.Added,
                'D' => ChangeKind.Deleted,
                _ => ChangeKind.Modified,
            };
            paths.Add(new ChangedPath(change, fields[++index]));
        }

        return paths;
    }

    /// <summary>Runs git and returns its output as UTF-8 text, without a leading byte order mark.</summary>
    private static async Task<string> RunAsync(
        string workingDirectory,
        CancellationToken cancellationToken,
        params string[] arguments)
    {
        return Text(await RunRawAsync(workingDirectory, null, cancellationToken, arguments));
    }

    private static string Text(ReadOnlySpan<byte> output)
    {
        var text = Encoding.UTF8.GetString(output);
        return text.StartsWith('\ufeff') ? text[1..] : text;
    }

    private static async Task<byte[]> RunRawAsync(
        string workingDirectory,
        byte[]? input,
        CancellationToken cancellationToken,
        params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = input is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = new UTF8Encoding(false),
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("--no-optional-locks");
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new GitException("git could not be started.");
        using var output = new MemoryStream();
        var reading = process.StandardOutput.BaseStream.CopyToAsync(output, cancellationToken);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        if (input is not null)
        {
            await process.StandardInput.BaseStream.WriteAsync(input, cancellationToken);
            process.StandardInput.Close();
        }

        await process.WaitForExitAsync(cancellationToken);
        await reading;

        if (process.ExitCode != 0)
        {
            throw new GitException($"git {string.Join(' ', arguments)} failed: {(await error).Trim()}");
        }

        return output.ToArray();
    }
}
