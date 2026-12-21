using NUnit.Framework;
using Walk.Core;

namespace Walk.Tests;

[TestFixture]
public sealed class CommitMessageTests
{
    private static readonly FileChange Conveyor = File("PlcProgram/Conveyor/FB_Conveyor.TcPOU");

    [TestCase("Close: the master stops at zero, then the stands press", "the master stops at zero, then the stands press")]
    [TestCase("The press and align helpers", "the press and align helpers")]
    [Category("Unit")]
    public void Test_FromTitle_StepTitle_IsLowercaseWithoutItsLabel(string title, string expected)
    {
        // Act
        var message = CommitMessage.FromTitle(title);

        // Assert
        Assert.That(message, Is.EqualTo(expected));
    }

    [Test]
    [Category("Unit")]
    public void Test_Suggest_ChangedAndAddedMethods_GroupsThemByWhatWasDone()
    {
        // Arrange
        var changes = new List<(FileChange, UnitChange?)>
        {
            (Conveyor, Unit("FB_Conveyor.UpdateSpeed", ChangeKind.Modified)),
            (Conveyor, Unit("FB_Conveyor.Ramp", ChangeKind.Added)),
            (Conveyor, Unit("FB_Conveyor.Stop", ChangeKind.Modified)),
        };

        // Act
        var message = CommitMessage.Suggest(changes);

        // Assert
        Assert.That(message, Is.EqualTo("add fb_conveyor.ramp and update fb_conveyor.updatespeed and fb_conveyor.stop"));
    }

    [Test]
    [Category("Unit")]
    public void Test_Suggest_RenamedMethodAndPlainFile_NamesBothNamesAndTheFile()
    {
        // Arrange
        var changes = new List<(FileChange, UnitChange?)>
        {
            (Conveyor, Unit("FB_Conveyor.ClearFaults", ChangeKind.Renamed, "FB_Conveyor.ResetFaults")),
            (File("docs/notes.md"), null),
        };

        // Act
        var message = CommitMessage.Suggest(changes);

        // Assert
        Assert.That(message, Is.EqualTo("update notes.md and rename fb_conveyor.resetfaults to fb_conveyor.clearfaults"));
    }

    [Test]
    [Category("Unit")]
    public void Test_Suggest_ManyObjects_NamesTheirFilesInstead()
    {
        // Arrange
        var runner = File("PlcProgram/FB_Runner.TcPOU");
        var changes = new List<(FileChange, UnitChange?)>
        {
            (Conveyor, Unit("FB_Conveyor.A", ChangeKind.Modified)),
            (Conveyor, Unit("FB_Conveyor.B", ChangeKind.Modified)),
            (runner, Unit("FB_Runner.C", ChangeKind.Modified)),
            (runner, Unit("FB_Runner.D", ChangeKind.Added)),
        };

        // Act
        var message = CommitMessage.Suggest(changes);

        // Assert
        Assert.That(message, Is.EqualTo("update fb_conveyor and fb_runner"));
    }

    private static FileChange File(string path) => new(path, null, ChangeKind.Modified, [], []);

    private static UnitChange Unit(string name, ChangeKind change, string? oldName = null) =>
        new("Method", name, oldName, change, [], [], [], []);
}
