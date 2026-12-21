using Walk.Core;
using Walk.TwinCat;

namespace Walk.Tests;

[Category("Unit")]
public class WalkthroughTests
{
    private const string ConveyorPath = "PlcProgram/Conveyor/FB_Conveyor.TcPOU";

    [Test]
    public void Test_Load_StepsFile_ReadsChaptersStepsAndSelections()
    {
        // Arrange
        var path = Path.Combine(Path.GetTempPath(), $"walk-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """
            {
              "title": "Conveyor ramp",
              "overview": "Why the conveyor ramps.",
              "session": "7c9e6679-7425-40de-944b-e07fc1f90ae7",
              "chapters": [
                {
                  "title": "Ramp",
                  "steps": [
                    { "id": "s01", "title": "Ramp the speed", "explain": "UpdateSpeed calls Ramp.", "check": "- The ramp ends.",
                      "select": [ { "file": "FB_Conveyor.TcPOU", "new": [[49, 50]] } ] }
                  ]
                }
              ]
            }
            """);

        // Act
        var walkthrough = Walkthrough.Load(path);
        File.Delete(path);

        // Assert
        var step = walkthrough.Steps.Single();
        Assert.That((walkthrough.Title, step.Id, step.Title, step.Check), Is.EqualTo(("Conveyor ramp", "s01", "Ramp the speed", "- The ramp ends.")));
        Assert.That(walkthrough.Session, Is.EqualTo("7c9e6679-7425-40de-944b-e07fc1f90ae7"));
        Assert.That(step.Select.Single().New!.Single(), Is.EqualTo(new[] { 49, 50 }));
    }

    [Test]
    public void Test_Pick_ChangedLines_ShowsOnlyTheUnitsOnThem()
    {
        // Arrange
        var step = Step(new StepSelection("FB_Conveyor.TcPOU", New: [[49, 50]]));

        // Act
        var picked = step.Pick([ConveyorChange()]);

        // Assert
        Assert.That(picked.Single().Units.Select(unit => unit.Name), Is.EqualTo(new[] { "FB_Conveyor.UpdateSpeed" }));
    }

    [Test]
    public void Test_Pick_FileWithoutLines_ShowsAllItsUnitsAndSkipsOtherFiles()
    {
        // Arrange
        var step = Step(new StepSelection("Conveyor/FB_Conveyor.TcPOU"), new StepSelection("FB_Missing.TcPOU"));
        var conveyor = ConveyorChange();

        // Act
        var picked = step.Pick([conveyor]);

        // Assert
        Assert.That(picked.Single().Units, Is.EqualTo(conveyor.Units));
    }

    [Test]
    public void Test_Pick_DeletedUnitByOldLines_ShowsTheDeletedUnit()
    {
        // Arrange
        var step = Step(new StepSelection("FB_Conveyor.TcPOU", Old: [[80, 82]]));

        // Act
        var picked = step.Pick([ConveyorChange()]);

        // Assert
        Assert.That(picked.Single().Units.Select(unit => unit.Name), Does.Contain("FB_Conveyor.Jog"));
    }

    [Test]
    public void Test_PiecesOf_PiecesOfTwoStepsInOneMethod_KeepsEachStepsOwnAndSharesTheUnclaimed()
    {
        // Arrange
        var (first, second, unclaimed) = (Piece(10, 2), Piece(20, 3), Piece(30, 1));
        var file = new FileChange(ConveyorPath, null, ChangeKind.Modified, [], [first, second, unclaimed]);
        var firstStep = new WalkthroughStep("s01", "First", "", null, [new StepSelection("FB_Conveyor.TcPOU", New: [[10, 11]])]);
        var secondStep = new WalkthroughStep("s02", "Second", "", null, [new StepSelection("FB_Conveyor.TcPOU", New: [[21, 21]])]);
        var walkthrough = new Walkthrough("Conveyor", "", [new WalkthroughChapter("Ramp", null, [firstStep, secondStep])]);

        // Act
        var firstPieces = walkthrough.PiecesOf(firstStep, file, file.Pieces);
        var secondPieces = walkthrough.PiecesOf(secondStep, file, file.Pieces);

        // Assert
        Assert.That(firstPieces, Is.EqualTo(new[] { first, unclaimed }));
        Assert.That(secondPieces, Is.EqualTo(new[] { second, unclaimed }));
    }

    private static ChangePiece Piece(int newStart, int newCount) => new(
        $"piece {newStart}",
        [new GitHunk(ConveyorPath, "", newStart, 0, newStart, newCount, $"@@ -{newStart},0 +{newStart},{newCount} @@\n")]);

    private static WalkthroughStep Step(params StepSelection[] selections) => new("s01", "A step", "", null, selections);

    private static FileChange ConveyorChange()
    {
        var splitter = new TwinCatSplitter();
        var before = splitter.Split(ConveyorPath, Fixture.Read("FB_Conveyor.before.TcPOU"));
        var after = splitter.Split(ConveyorPath, Fixture.Read("FB_Conveyor.after.TcPOU"));
        return new FileChange(ConveyorPath, null, ChangeKind.Modified, UnitComparer.Compare(before, after), []);
    }
}
