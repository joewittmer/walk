using System.Diagnostics;
using System.Text;
using Walk.Core;
using Walk.TwinCat;

namespace Walk.Tests;

[Category("Integration")]
public class StepCommitterTests
{
    private const string ConveyorPath = "PlcProgram/Conveyor/FB_Conveyor.TcPOU";
    private const string StatusPath = "PlcProgram/DUTs/ST_ConveyorStatus.TcDUT";
    private const string NewPath = "PlcProgram/DUTs/E_ConveyorMode.TcDUT";

    private static readonly UTF8Encoding _withByteOrderMark = new(true);

    private string _root = "";

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "walk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        Git("init", "--quiet");
        Git("config", "user.name", "test");
        Git("config", "user.email", "test@example.invalid");
        WriteFile(ConveyorPath, Fixture.Read("FB_Conveyor.before.TcPOU"));
        WriteFile(StatusPath, Fixture.Read("ST_ConveyorStatus.after.TcDUT"));
        Git("add", ".");
        Git("commit", "--quiet", "-m", "before");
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
    public async Task Test_CommitAsync_OneApprovedMethod_CommitsOnlyThatMethod()
    {
        // Arrange
        WriteFile(ConveyorPath, Fixture.Read("FB_Conveyor.after.TcPOU"));
        var workingBytes = File.ReadAllBytes(Path.Combine(_root, ConveyorPath));
        var (committer, reader) = await CreateAsync();
        var conveyor = (await reader.ReadUncommittedAsync(false, [], CancellationToken.None)).Single();
        var renamed = conveyor.Units.Single(unit => unit.Name == "FB_Conveyor.ResetFaults");
        var approved = conveyor.Pieces.Where(piece => piece.Touches(renamed.OldLines, renamed.NewLines)).ToList();

        // Act
        await committer.CommitAsync([conveyor], approved.Select(piece => piece.Key).ToHashSet(), "rename clear faults", CancellationToken.None);

        // Assert
        var remaining = (await reader.ReadUncommittedAsync(false, [], CancellationToken.None)).Single();
        Assert.That(remaining.Units.Select(unit => unit.Name), Does.Not.Contain("FB_Conveyor.ResetFaults"));
        Assert.That(remaining.Units.Select(unit => unit.Name), Does.Contain("FB_Conveyor.Ramp"));
        Assert.That(File.ReadAllBytes(Path.Combine(_root, ConveyorPath)), Is.EqualTo(workingBytes));
        Assert.That(remaining.Pieces.SelectMany(piece => piece.Hunks).Select(hunk => hunk.OldStart), Has.None.EqualTo(1));
        Assert.That(GitOutput("log", "-1", "--format=%s"), Is.EqualTo("rename clear faults\n"));
    }

    [Test]
    public async Task Test_CommitAsync_LineAddedBelowAnUnapprovedAddition_CommitsItInItsPlace()
    {
        // Arrange
        WriteFile("notes.txt", "one\ntwo\nthree\nfour\nfive\n");
        Git("add", "notes.txt");
        Git("commit", "--quiet", "-m", "notes");
        WriteFile("notes.txt", "one\nnot approved\nnot approved\ntwo\nthree\nfour\napproved\nfive\n");
        var (committer, reader) = await CreateAsync();
        var notes = (await reader.ReadUncommittedAsync(false, [], CancellationToken.None)).Single();
        var approved = notes.Pieces.Single(piece => piece.Touches([], [new LineSpan(7, 7)]));

        // Act
        await committer.CommitAsync([notes], new HashSet<string> { approved.Key }, "add approved", CancellationToken.None);

        // Assert
        Assert.That(GitOutput("show", "HEAD:notes.txt"), Is.EqualTo("one\ntwo\nthree\nfour\napproved\nfive\n"));
    }

    [Test]
    public async Task Test_CommitAsync_MovedMethodBesideApprovedChange_CommitsTheMoveWhole()
    {
        // Arrange
        WriteFile(ConveyorPath, Fixture.Read("FB_Conveyor.after.TcPOU"));
        var (committer, reader) = await CreateAsync();
        var conveyor = (await reader.ReadUncommittedAsync(false, [], CancellationToken.None)).Single();
        var pou = conveyor.Units.Single(unit => unit.Name == "FB_Conveyor");
        var approved = conveyor.Pieces.Where(piece => piece.Touches(pou.OldLines, pou.NewLines)).ToList();

        // Act
        await committer.CommitAsync([conveyor], approved.Select(piece => piece.Key).ToHashSet(), "declare target speed", CancellationToken.None);

        // Assert
        var committed = new TwinCatSplitter().Split(ConveyorPath, GitOutput("show", $"HEAD:{ConveyorPath}"));
        Assert.That(committed.Select(unit => unit.Name), Has.One.EqualTo("FB_Conveyor.Start"));
        Assert.That(committed.Select(unit => unit.Name), Has.One.EqualTo("FB_Conveyor.Stop"));
        Assert.That(committed[0].Parts[0].Text, Does.Contain("_targetSpeed"));
    }

    [Test]
    public async Task Test_CommitAsync_MethodAddedBelowAChangedMethod_CommitsTheNewMethodOnItsOwn()
    {
        // Arrange
        var jogEnd = "        <ST><![CDATA[_speed := 0.1;\n]]></ST>\n      </Implementation>\n    </Method>\n".ReplaceLineEndings("\r\n");
        var creep = ("    <Method Name=\"Creep\" Id=\"{c0ffee00-0000-4000-8000-000000000009}\" FolderPath=\"Commands\\\">\n"
            + "      <Declaration><![CDATA[METHOD Creep\n]]></Declaration>\n      <Implementation>\n"
            + "        <ST><![CDATA[_speed := 0.05;\n]]></ST>\n      </Implementation>\n    </Method>\n").ReplaceLineEndings("\r\n");
        var before = Fixture.Read("FB_Conveyor.before.TcPOU");
        WriteFile(ConveyorPath, before
            .Replace("METHOD Jog\r\n", "METHOD Jog : BOOL\r\n", StringComparison.Ordinal)
            .Replace(jogEnd, jogEnd + creep, StringComparison.Ordinal));
        var (committer, reader) = await CreateAsync();
        var conveyor = (await reader.ReadUncommittedAsync(false, [], CancellationToken.None)).Single();
        var added = conveyor.Units.Single(unit => unit.Name == "FB_Conveyor.Creep");
        var approved = conveyor.Pieces.Where(piece => piece.Touches(added.OldLines, added.NewLines)).ToList();

        // Act
        await committer.CommitAsync([conveyor], approved.Select(piece => piece.Key).ToHashSet(), "add creep", CancellationToken.None);

        // Assert
        Assert.That(conveyor.Pieces, Has.Count.EqualTo(2));
        Assert.That(
            GitOutput("show", $"HEAD:{ConveyorPath}").TrimStart('\uFEFF').ReplaceLineEndings("\n"),
            Is.EqualTo(before.Replace(jogEnd, jogEnd + creep, StringComparison.Ordinal).ReplaceLineEndings("\n")));
    }

    [Test]
    public async Task Test_CommitAsync_OneUnitAtATime_EveryStepReadableAndNothingLeftOver()
    {
        // Arrange
        WriteFile(ConveyorPath, Fixture.Read("FB_Conveyor.after.TcPOU"));
        var (committer, reader) = await CreateAsync();
        var steps = new List<string>();

        // Act
        for (var files = await reader.ReadUncommittedAsync(false, [], CancellationToken.None);
            files.Count > 0 && steps.Count < 20;
            files = await reader.ReadUncommittedAsync(false, [], CancellationToken.None))
        {
            var file = files.Single();
            var unit = file.Units[0];
            var keys = file.Pieces.Where(piece => piece.Touches(unit.OldLines, unit.NewLines)).Select(piece => piece.Key);
            await committer.CommitAsync(files, keys.ToHashSet(), unit.Name, CancellationToken.None);
            steps.Add(unit.Name);

            var committed = new TwinCatSplitter().Split(ConveyorPath, GitOutput("show", $"HEAD:{ConveyorPath}"));
            Assert.That(committed[0].Name, Is.EqualTo("FB_Conveyor"), $"after committing {unit.Name}");
        }

        // Assert
        Assert.That(steps, Has.Count.InRange(2, 7));
        Assert.That(GitOutput("status", "--porcelain"), Is.Empty);
    }

    [Test]
    public async Task Test_CommitAsync_AddedAndDeletedFiles_CommitsThemWhole()
    {
        // Arrange
        WriteFile(NewPath, Fixture.Read("ST_ConveyorStatus.before.TcDUT"));
        File.Delete(Path.Combine(_root, StatusPath));
        var (committer, reader) = await CreateAsync();
        var files = await reader.ReadUncommittedAsync(false, [], CancellationToken.None);

        // Act
        await committer.CommitAsync(
            files,
            files.SelectMany(file => file.Pieces).Select(piece => piece.Key).ToHashSet(),
            "move the status type",
            CancellationToken.None);

        // Assert
        Assert.That(GitOutput("ls-tree", "-r", "--name-only", "HEAD"), Does.Contain(NewPath).And.Not.Contain(StatusPath));
        Assert.That(GitOutput("status", "--porcelain"), Is.Empty);
    }

    [Test]
    public async Task Test_CommitAsync_SomethingAlreadyStaged_RefusesAndLeavesIndexAlone()
    {
        // Arrange
        WriteFile(ConveyorPath, Fixture.Read("FB_Conveyor.after.TcPOU"));
        WriteFile(StatusPath, Fixture.Read("ST_ConveyorStatus.before.TcDUT"));
        Git("add", StatusPath);
        var (committer, reader) = await CreateAsync();
        var files = await reader.ReadUncommittedAsync(false, [], CancellationToken.None);
        var keys = files.SelectMany(file => file.Pieces).Select(piece => piece.Key).ToHashSet();

        // Act
        var failure = Assert.ThrowsAsync<GitException>(() => committer.CommitAsync(files, keys, "everything", CancellationToken.None));

        // Assert
        Assert.That(failure!.Message, Does.Contain(StatusPath));
        Assert.That(GitOutput("diff", "--cached", "--name-only"), Is.EqualTo(StatusPath + "\n"));
        Assert.That(GitOutput("log", "--format=%s"), Is.EqualTo("before\n"));
    }

    [Test]
    public async Task Test_CommitAsync_ApprovedChangeEditedAgain_LeavesItOut()
    {
        // Arrange
        WriteFile(StatusPath, Fixture.Read("ST_ConveyorStatus.before.TcDUT"));
        var (committer, reader) = await CreateAsync();
        var files = await reader.ReadUncommittedAsync(false, [], CancellationToken.None);
        var keys = files.SelectMany(file => file.Pieces).Select(piece => piece.Key).ToHashSet();
        WriteFile(StatusPath, Fixture.Read("ST_ConveyorStatus.before.TcDUT").Replace("BOOL", "INT", StringComparison.Ordinal));

        // Act
        var failure = Assert.ThrowsAsync<GitException>(() => committer.CommitAsync(files, keys, "status", CancellationToken.None));

        // Assert
        Assert.That(failure!.Message, Does.Contain("Nothing approved"));
        Assert.That(GitOutput("log", "--format=%s"), Is.EqualTo("before\n"));
    }

    [Test]
    public async Task Test_CommitAsync_OneOfTwoChangedFilesApproved_LeavesTheOtherUncommitted()
    {
        // Arrange
        WriteFile(ConveyorPath, Fixture.Read("FB_Conveyor.after.TcPOU"));
        WriteFile("Notes [draft].txt", "not approved\n");
        var (committer, reader) = await CreateAsync();
        var files = await reader.ReadUncommittedAsync(false, [], CancellationToken.None);
        var keys = files.Single(file => file.Path == ConveyorPath).Pieces.Select(piece => piece.Key).ToHashSet();

        // Act
        await committer.CommitAsync(files, keys, "conveyor", CancellationToken.None);

        // Assert
        Assert.That(GitOutput("status", "--porcelain"), Is.EqualTo("?? \"Notes [draft].txt\"\n").Or.EqualTo("?? Notes [draft].txt\n"));
    }

    [Test]
    public async Task Test_ReadFilesAsync_SeveralRevisions_ReadsEachAsGitShowDoes()
    {
        // Arrange
        WriteFile("Notes [draft].txt", "staged\n");
        Git("add", "Notes [draft].txt");
        var repository = await GitRepository.OpenAsync(_root, CancellationToken.None);

        // Act
        var texts = await repository.ReadFilesAsync(
            [("HEAD", StatusPath), (GitRepository.Index, "Notes [draft].txt"), ("HEAD", ConveyorPath)],
            CancellationToken.None);

        // Assert
        Assert.That(texts[0], Is.EqualTo(await repository.ReadFileAsync("HEAD", StatusPath, CancellationToken.None)));
        Assert.That(texts[1], Is.EqualTo(await repository.ReadFileAsync(GitRepository.Index, "Notes [draft].txt", CancellationToken.None)));
        Assert.That(texts[2], Is.EqualTo(await repository.ReadFileAsync("HEAD", ConveyorPath, CancellationToken.None)));
    }

    [Test]
    public async Task Test_ReadFilesAsync_MissingFile_Throws()
    {
        // Arrange
        var repository = await GitRepository.OpenAsync(_root, CancellationToken.None);

        // Act
        var failure = Assert.ThrowsAsync<GitException>(() => repository.ReadFilesAsync([("HEAD", "missing.txt")], CancellationToken.None));

        // Assert
        Assert.That(failure!.Message, Does.Contain("HEAD:missing.txt"));
    }

    private async Task<(StepCommitter Committer, ChangeReader Reader)> CreateAsync()
    {
        var repository = await GitRepository.OpenAsync(_root, CancellationToken.None);
        var reader = new ChangeReader(repository, TwinCatSplitters.All);
        return (new StepCommitter(repository, reader), reader);
    }

    // TwinCAT writes its files with a byte order mark and CRLF line endings, as the fixtures have them.
    private void WriteFile(string path, string content)
    {
        var fullPath = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content, _withByteOrderMark);
    }

    private void Git(params string[] arguments) => GitOutput(arguments);

    private string GitOutput(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)!;
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.That(process.ExitCode, Is.Zero, error);
        return output;
    }
}
