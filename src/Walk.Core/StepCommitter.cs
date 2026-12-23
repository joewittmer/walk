namespace Walk.Core;

/// <summary>
/// Commits the approved pieces of the uncommitted changes and nothing else. It stages through the index alone, so
/// the files on disk are never touched, and leaves the index as it was when anything fails.
/// </summary>
public sealed class StepCommitter(GitRepository repository, ChangeReader reader)
{
    // Naming more files than this to git could pass the longest command line Windows takes, so then all are read.
    private const int MostFilesNamed = 100;

    /// <summary>
    /// Reads the files with approved pieces again and commits the pieces whose keys are approved. A piece edited since
    /// it was approved has a new key, so it is left out.
    /// </summary>
    /// <param name="files">The changes as read when the pieces were approved.</param>
    /// <returns>The new commit's short id.</returns>
    public async Task<string> CommitAsync(
        IReadOnlyList<FileChange> files,
        IReadOnlySet<string> approvedKeys,
        string message,
        CancellationToken cancellationToken)
    {
        var staged = await repository.StagedPathsAsync(cancellationToken);
        if (staged.Count > 0)
        {
            throw new GitException(
                $"{staged.Count} file(s) are already staged, such as {staged[0]}. Commit or unstage them first.");
        }

        var approvedPaths = files
            .Where(file => file.Pieces.Any(piece => approvedKeys.Contains(piece.Key)))
            .SelectMany(file => new[] { file.Path, file.OldPath })
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var pathspecs = approvedPaths.Count <= MostFilesNamed ? approvedPaths.Select(path => $":(literal){path}").ToList() : [];
        var approved = (await reader.ReadUncommittedAsync(false, pathspecs, cancellationToken))
            .SelectMany(file => file.Pieces.Where(piece => approvedKeys.Contains(piece.Key)), (file, piece) => (file, piece))
            .ToList();
        if (approved.Count == 0)
        {
            throw new GitException("Nothing approved is left to commit.");
        }

        var hunks = approved.SelectMany(item => item.piece.Hunks).ToList();
        var wholeFiles = approved.Where(item => item.piece.IsWholeFile).Select(item => item.file).ToList();
        var removed = wholeFiles.Where(file => file.Change == ChangeKind.Deleted).Select(file => file.Path)
            .Concat(wholeFiles.Select(file => file.OldPath).OfType<string>())
            .ToList();
        var added = wholeFiles.Where(file => file.Change != ChangeKind.Deleted).Select(file => file.Path).ToList();
        var touched = hunks.Select(hunk => hunk.Path).Concat(removed).Concat(added).Distinct(StringComparer.Ordinal).ToList();

        try
        {
            if (hunks.Count > 0)
            {
                await repository.ApplyToIndexAsync(GitHunk.Patch(hunks), cancellationToken);
                await CheckStillReadableAsync(hunks.Select(hunk => hunk.Path).Distinct(StringComparer.Ordinal), cancellationToken);
            }

            if (added.Count > 0)
            {
                await repository.AddAsync(added, cancellationToken);
            }

            if (removed.Count > 0)
            {
                await repository.RemoveFromIndexAsync(removed, cancellationToken);
            }

            await repository.CommitAsync(message, cancellationToken);
        }
        catch (GitException)
        {
            await repository.UnstageAsync(touched, CancellationToken.None);
            throw;
        }

        return await repository.ShortHeadAsync(cancellationToken);
    }

    // A file split into units on disk must still split once only some of its changes are staged.
    private async Task CheckStillReadableAsync(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        var pathList = paths.ToList();
        var stagedTexts = await repository.ReadFilesAsync(pathList.Select(path => (GitRepository.Index, path)).ToList(), cancellationToken);
        foreach (var (path, stagedText) in pathList.Zip(stagedTexts))
        {
            var splitter = reader.SplitterFor(path);
            var working = splitter.Split(path, await repository.ReadWorkingFileAsync(path, cancellationToken));
            var staged = splitter.Split(path, stagedText);
            if (!IsWholeFile(working) && IsWholeFile(staged))
            {
                throw new GitException(
                    $"Committing only the approved changes would leave {path} unreadable. Approve the changes around them too.");
            }
        }
    }

    private static bool IsWholeFile(IReadOnlyList<ReviewUnit> units) => units is [{ Name: WholeFileSplitter.UnitName }];
}
