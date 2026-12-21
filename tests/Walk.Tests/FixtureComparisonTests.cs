using Walk.Core;
using Walk.TwinCat;

namespace Walk.Tests;

/// <summary>
/// FB_Conveyor before and after one change of each kind: a declaration edit, a modified, added, deleted and renamed
/// method, a method moved to another folder, an indentation-only edit and reordered methods.
/// </summary>
[Category("Unit")]
public class FixtureComparisonTests
{
    private readonly TwinCatSplitter _splitter = new();

    [Test]
    public void Test_Compare_Conveyor_ReturnsOneChangePerChangedUnit()
    {
        // Act
        var changes = CompareConveyor();

        // Assert
        Assert.That(
            changes.Select(change => $"{change.Change} {change.Kind} {change.Name}"),
            Is.EqualTo(new[]
            {
                "Modified POU FB_Conveyor",
                "Modified Method FB_Conveyor.UpdateSpeed",
                "Added Method FB_Conveyor.Ramp",
                "Renamed Method FB_Conveyor.ResetFaults",
                "Modified Method FB_Conveyor.LogState",
                "Modified Method FB_Conveyor.CheckLimits",
                "Deleted Method FB_Conveyor.Jog",
            }));
    }

    [Test]
    public void Test_Compare_Conveyor_PutsDeclarationAndFolderChangesOnThePou()
    {
        // Act
        var pou = CompareConveyor().Single(change => change.Name == "FB_Conveyor");

        // Assert
        var inserted = pou.Parts.Single().Hunks.SelectMany(hunk => hunk.Lines)
            .Where(line => line.Kind == DiffLineKind.Inserted)
            .Select(line => line.Text);
        Assert.That(inserted, Is.EqualTo(new[] { "    _targetSpeed : LREAL;" }));
        Assert.That(pou.MetadataChanges, Is.EqualTo(new[] { @"Folders: +Diagnostics\" }));
    }

    [Test]
    public void Test_Compare_Conveyor_ReportsBodyChangeInsideTheMethod()
    {
        // Act
        var method = CompareConveyor().Single(change => change.Name == "FB_Conveyor.UpdateSpeed");

        // Assert
        var part = method.Parts.Single();
        var hunk = part.Hunks.Single();
        Assert.That(part.Name, Is.EqualTo("implementation"));
        Assert.That((hunk.OldStart, hunk.NewStart), Is.EqualTo((2, 2)));
        Assert.That(
            hunk.Lines.Where(line => line.Kind != DiffLineKind.Context).Select(line => line.Kind + " " + line.Text),
            Is.EqualTo(new[]
            {
                "Deleted _speed := requestedSpeed;",
                "Inserted _targetSpeed := requestedSpeed;",
                "Inserted Ramp();",
            }));
    }

    [Test]
    public void Test_Compare_Conveyor_DescribesRenameMoveAndFormatting()
    {
        // Act
        var changes = CompareConveyor().ToDictionary(change => change.Name);

        // Assert
        Assert.That(changes["FB_Conveyor.ResetFaults"].OldName, Is.EqualTo("FB_Conveyor.ClearFaults"));
        Assert.That(changes["FB_Conveyor.LogState"].Parts, Is.Empty);
        Assert.That(
            changes["FB_Conveyor.LogState"].MetadataChanges,
            Is.EqualTo(new[] { @"FolderPath: ""Helpers\"" -> ""Diagnostics\""" }));
        Assert.That(
            changes["FB_Conveyor.CheckLimits"].Parts.Single().Notice,
            Is.EqualTo(UnitComparer.FormattingOnlyNotice));
    }

    [Test]
    public void Test_Compare_ConveyorStatusDut_ReturnsDeclarationHunk()
    {
        // Act
        var change = Compare("ST_ConveyorStatus.before.TcDUT", "ST_ConveyorStatus.after.TcDUT", "ST_ConveyorStatus.TcDUT")
            .Single();

        // Assert
        var lines = change.Parts.Single().Hunks.SelectMany(hunk => hunk.Lines)
            .Where(line => line.Kind != DiffLineKind.Context)
            .Select(line => line.Kind + " " + line.Text.Trim());
        Assert.That(lines, Is.EqualTo(new[] { "Deleted JogIsActive : BOOL;", "Inserted TargetSpeed : LREAL;" }));
    }

    private IReadOnlyList<UnitChange> CompareConveyor() =>
        Compare("FB_Conveyor.before.TcPOU", "FB_Conveyor.after.TcPOU", "FB_Conveyor.TcPOU");

    private IReadOnlyList<UnitChange> Compare(string beforeFixture, string afterFixture, string path) =>
        UnitComparer.Compare(
            _splitter.Split(path, Fixture.Read(beforeFixture)),
            _splitter.Split(path, Fixture.Read(afterFixture)));
}
