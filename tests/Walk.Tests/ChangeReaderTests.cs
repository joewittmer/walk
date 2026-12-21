using System.Diagnostics;
using Walk.Core;
using Walk.TwinCat;

namespace Walk.Tests;

[Category("Integration")]
public class ChangeReaderTests
{
    private const string ConveyorPath = "PlcProgram/Conveyor/FB_Conveyor.TcPOU";
    private const string StatusPath = "PlcProgram/DUTs/ST_ConveyorStatus.TcDUT";
    private const string MovedStatusPath = "PlcProgram/HMI/ST_ConveyorStatus.TcDUT";

    private string _root = "";

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "walk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        Git("init", "--quiet", "--initial-branch=main");
        WriteFile(ConveyorPath, Fixture.Read("FB_Conveyor.before.TcPOU"));
        WriteFile(StatusPath, Fixture.Read("ST_ConveyorStatus.after.TcDUT"));
        Git("add", ".");
        Git("-c", "user.name=test", "-c", "user.email=test@example.invalid", "commit", "--quiet", "-m", "before");
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, true);
    }

    [Test]
    public async Task Test_ReadUncommittedAsync_ModifiedAndMovedFiles_ReturnsMethodsAndMove()
    {
        // Arrange
        WriteFile(ConveyorPath, Fixture.Read("FB_Conveyor.after.TcPOU"));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_root, MovedStatusPath))!);
        File.Move(Path.Combine(_root, StatusPath), Path.Combine(_root, MovedStatusPath));
        var reader = await CreateReaderAsync();

        // Act
        var files = await reader.ReadUncommittedAsync(false, [], CancellationToken.None);

        // Assert
        var conveyor = files.Single(file => file.Path == ConveyorPath);
        Assert.That(conveyor.Units.Select(unit => unit.Name), Does.Contain("FB_Conveyor.Ramp"));
        var moved = files.Single(file => file.Path == MovedStatusPath);
        Assert.That((moved.Change, moved.OldPath, moved.Units.Count), Is.EqualTo((ChangeKind.Renamed, StatusPath, 0)));
    }

    [Test]
    public async Task Test_ReadUncommittedAsync_StagedOnly_IgnoresUnstagedEdits()
    {
        // Arrange
        WriteFile(ConveyorPath, Fixture.Read("FB_Conveyor.after.TcPOU"));
        Git("add", ConveyorPath);
        WriteFile(StatusPath, Fixture.Read("ST_ConveyorStatus.before.TcDUT"));
        var reader = await CreateReaderAsync();

        // Act
        var files = await reader.ReadUncommittedAsync(true, [], CancellationToken.None);

        // Assert
        Assert.That(files.Select(file => file.Path), Is.EqualTo(new[] { ConveyorPath }));
        Assert.That(files[0].Units, Has.Count.EqualTo(7));
    }

    [Test]
    public async Task Test_ReadBranchAsync_CommittedChangeAndCleanup_OnlyTheCleanupIsApproved()
    {
        // Arrange
        WriteFile("Notes.txt", "one\ntwo\nthree\nfour\nfive\n");
        Commit("notes");
        Git("checkout", "--quiet", "-b", "feature");
        WriteFile("Notes.txt", "one\nadded on the branch\nTWO\nthree\nfour\nfive\n");
        Commit("on the branch");
        WriteFile("Notes.txt", "one\nadded on the branch\nTWO\nthree\nfive\n");
        var repository = await GitRepository.OpenAsync(_root, CancellationToken.None);
        var reader = new ChangeReader(repository, TwinCatSplitters.All);

        // Act
        var branchBase = await repository.BranchBaseAsync(CancellationToken.None);
        var files = await reader.ReadBranchAsync(branchBase!.Commit, CancellationToken.None);

        // Assert
        Assert.That(branchBase.Commits, Has.Count.EqualTo(1));
        var notes = files.Single(file => file.Path == "Notes.txt");
        var cleanup = notes.Pieces.Single();
        Assert.That(cleanup.Touches([new LineSpan(4, 4)], []), Is.True, "the removed line, as the base numbers it");
        Assert.That(cleanup.Touches([new LineSpan(2, 2)], [new LineSpan(2, 3)]), Is.False, "the committed change");
    }

    [Test]
    public async Task Test_BranchBaseAsync_OnTheBaseBranch_HasNoCommits()
    {
        // Arrange
        var repository = await GitRepository.OpenAsync(_root, CancellationToken.None);

        // Act
        var branchBase = await repository.BranchBaseAsync(CancellationToken.None);

        // Assert
        Assert.That(branchBase!.Commits, Is.Empty);
    }

    private void Commit(string message)
    {
        Git("add", ".");
        Git("-c", "user.name=test", "-c", "user.email=test@example.invalid", "commit", "--quiet", "-m", message);
    }

    private async Task<ChangeReader> CreateReaderAsync()
    {
        var repository = await GitRepository.OpenAsync(_root, CancellationToken.None);
        return new ChangeReader(repository, TwinCatSplitters.All);
    }

    private void WriteFile(string path, string content)
    {
        var fullPath = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    private void Git(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git") { WorkingDirectory = _root, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.That(process.ExitCode, Is.Zero, error);
    }
}
