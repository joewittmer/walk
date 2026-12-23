namespace Walk.Core;

/// <summary>Reads the changes in a repository and splits each changed file into unit changes.</summary>
public sealed class ChangeReader(GitRepository repository, IReadOnlyList<IFileSplitter> splitters)
{
    /// <summary>Compares HEAD with the working folder, untracked files included, or with the index when stagedOnly.</summary>
    public async Task<IReadOnlyList<FileChange>> ReadUncommittedAsync(
        bool stagedOnly,
        IReadOnlyList<string> pathspecs,
        CancellationToken cancellationToken)
    {
        if (stagedOnly)
        {
            var staged = await repository.DiffNameStatusAsync(["--cached"], pathspecs, cancellationToken);
            return await ReadAsync(
                staged,
                null,
                path => repository.ReadFileAsync("HEAD", path, cancellationToken),
                path => repository.ReadFileAsync(GitRepository.Index, path, cancellationToken));
        }

        var tracked = await repository.DiffNameStatusAsync(["HEAD"], pathspecs, cancellationToken);
        var untracked = await repository.UntrackedFilesAsync(pathspecs, cancellationToken);
        var paths = tracked.Concat(untracked.Select(path => new ChangedPath(ChangeKind.Added, path))).ToList();
        var hunks = tracked.Count == 0
            ? []
            : await repository.HunksAsync(["HEAD"], tracked.Select(path => path.Path), cancellationToken);

        return await ReadAsync(
            PairMovedFiles(paths),
            hunks,
            path => repository.ReadFileAsync("HEAD", path, cancellationToken),
            path => repository.ReadWorkingFileAsync(path, cancellationToken));
    }

    /// <summary>
    /// Compares where the branch started with the working folder, untracked files included, as a pull request with
    /// its cleanup on top. Only the uncommitted changes have pieces, placed on the base's lines; the rest was
    /// committed on the branch. A file the cleanup puts back as it was at the base shows its uncommitted change.
    /// </summary>
    public async Task<IReadOnlyList<FileChange>> ReadBranchAsync(string baseCommit, CancellationToken cancellationToken)
    {
        var uncommitted = await ReadUncommittedAsync(false, [], cancellationToken);
        var tracked = await repository.DiffNameStatusAsync([baseCommit], [], cancellationToken);
        var untracked = await repository.UntrackedFilesAsync([], cancellationToken);
        var paths = PairMovedFiles(tracked.Concat(untracked.Select(path => new ChangedPath(ChangeKind.Added, path))).ToList());

        var modified = uncommitted.Where(file => file.Change == ChangeKind.Modified).Select(file => file.Path).ToList();
        var committed = modified.Count == 0 ? [] : await repository.HunksAsync([baseCommit, "HEAD"], modified, cancellationToken);
        var piecesByPath = uncommitted.ToDictionary(
            file => file.Path,
            file => file.Pieces.Select(piece => piece.OnLinesBefore(committed.Where(hunk => hunk.Path == file.Path).ToList())).ToList(),
            StringComparer.Ordinal);

        var files = await ReadAsync(
            paths,
            null,
            path => repository.ReadFileAsync(baseCommit, path, cancellationToken),
            path => repository.ReadWorkingFileAsync(path, cancellationToken));
        var rangePaths = paths.Select(path => path.Path).ToHashSet(StringComparer.Ordinal);
        return files
            .Select(file => file with { Pieces = piecesByPath.GetValueOrDefault(file.Path) ?? [] })
            .Concat(uncommitted.Where(file => !rangePaths.Contains(file.Path)))
            .ToList();
    }

    /// <summary>
    /// Git only detects a move once the new file is staged. Until then a moved file is a deletion plus an
    /// untracked file; pair them when exactly one of each has the same file name.
    /// </summary>
    public static IReadOnlyList<ChangedPath> PairMovedFiles(IReadOnlyList<ChangedPath> paths)
    {
        var result = paths.ToList();
        var deletedByName = paths.Where(path => path.Change == ChangeKind.Deleted)
            .GroupBy(path => Path.GetFileName(path.Path), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single(), StringComparer.OrdinalIgnoreCase);
        var addedByName = paths.Where(path => path.Change == ChangeKind.Added)
            .GroupBy(path => Path.GetFileName(path.Path), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1)
            .Select(group => group.Single());

        foreach (var added in addedByName)
        {
            if (!deletedByName.TryGetValue(Path.GetFileName(added.Path), out var deleted))
            {
                continue;
            }

            result.Remove(deleted);
            result[result.IndexOf(added)] = new ChangedPath(ChangeKind.Renamed, added.Path, deleted.Path);
        }

        return result;
    }

    public static IFileSplitter SplitterFor(IReadOnlyList<IFileSplitter> splitters, string path) =>
        splitters.FirstOrDefault(candidate => candidate.CanSplit(path)) ?? WholeFileSplitter.Instance;

    public IFileSplitter SplitterFor(string path) => SplitterFor(splitters, path);

    /// <param name="hunks">The uncommitted hunks of the tracked files, or null when nothing can be committed.</param>
    private async Task<IReadOnlyList<FileChange>> ReadAsync(
        IReadOnlyList<ChangedPath> paths,
        IReadOnlyList<GitHunk>? hunks,
        Func<string, Task<string>> readBefore,
        Func<string, Task<string>> readAfter)
    {
        var changes = new List<FileChange>();
        foreach (var path in paths)
        {
            var splitter = SplitterFor(path.Path);
            var beforePath = path.OldPath ?? path.Path;
            var beforeText = path.Change == ChangeKind.Added ? "" : await readBefore(beforePath);
            var afterText = path.Change == ChangeKind.Deleted ? "" : await readAfter(path.Path);

            IReadOnlyList<ReviewUnit> before = path.Change == ChangeKind.Added ? [] : splitter.Split(beforePath, beforeText);
            IReadOnlyList<ReviewUnit> after = path.Change == ChangeKind.Deleted ? [] : splitter.Split(path.Path, afterText);

            var fileHunks = path.Change == ChangeKind.Modified
                ? hunks?.Where(hunk => hunk.Path == path.Path).ToList() ?? []
                : [];
            IReadOnlyList<ChangePiece> pieces = hunks is null ? []
                : fileHunks.Count > 0 ? ChangePiece.Group(fileHunks, before, after, beforeText.Split('\n'), afterText.Split('\n'))
                : [ChangePiece.WholeFile(path.Path, path.Change, afterText)];

            changes.Add(new FileChange(path.Path, path.OldPath, path.Change, UnitComparer.Compare(before, after), pieces));
        }

        return changes;
    }
}
