using Walk.Core;

namespace Walk.Tests;

[Category("Unit")]
public class GitParsingTests
{
    [Test]
    public void Test_ParseNameStatus_RenameAndModify_ReturnsBothPaths()
    {
        // Arrange
        const string output = "R097\0old/FB_A.TcPOU\0new/FB_A.TcPOU\0M\0POUs/MAIN.TcPOU\0";

        // Act
        var paths = GitRepository.ParseNameStatus(output);

        // Assert
        Assert.That(paths, Is.EqualTo(new[]
        {
            new ChangedPath(ChangeKind.Renamed, "new/FB_A.TcPOU", "old/FB_A.TcPOU"),
            new ChangedPath(ChangeKind.Modified, "POUs/MAIN.TcPOU"),
        }));
    }

    [Test]
    public void Test_PairMovedFiles_DeletedAndUntrackedWithSameName_ReturnsRename()
    {
        // Arrange
        ChangedPath[] paths =
        [
            new(ChangeKind.Deleted, "POUs/Old/FB_A.TcPOU"),
            new(ChangeKind.Added, "POUs/New/FB_A.TcPOU"),
            new(ChangeKind.Added, "POUs/New/FB_B.TcPOU"),
        ];

        // Act
        var paired = ChangeReader.PairMovedFiles(paths);

        // Assert
        Assert.That(paired, Is.EqualTo(new[]
        {
            new ChangedPath(ChangeKind.Renamed, "POUs/New/FB_A.TcPOU", "POUs/Old/FB_A.TcPOU"),
            new ChangedPath(ChangeKind.Added, "POUs/New/FB_B.TcPOU"),
        }));
    }

    [Test]
    public void Test_OnLinesBefore_LineAddedAboveAndLineAddedEarlier_PlacesOnlyTheOlderLine()
    {
        // Arrange
        GitHunk[] earlier = [Hunk(1, 0, 2, 1)];
        var removesOlderLine = Hunk(5, 1, 4, 0);
        var removesEarlierLine = Hunk(2, 1, 1, 0);

        // Act
        var older = removesOlderLine.OnLinesBefore(earlier);
        var added = removesEarlierLine.OnLinesBefore(earlier);

        // Assert
        Assert.That((older.OldStart, older.OldCount, added.OldCount), Is.EqualTo((4, 1, 0)));
    }

    private static GitHunk Hunk(int oldStart, int oldCount, int newStart, int newCount) =>
        new("a.txt", "", oldStart, oldCount, newStart, newCount, $"@@ -{oldStart},{oldCount} +{newStart},{newCount} @@\n");
}
