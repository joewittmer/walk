using Walk.Core;
using Walk.TwinCat;

namespace Walk.Tests;

[Category("Unit")]
public class TwinCatSplitterTests
{
    private readonly TwinCatSplitter _splitter = new();

    [Test]
    public void Test_Split_Pou_ReturnsPouMethodsPropertyAndAccessor()
    {
        // Arrange
        var content = Fixture.Read("FB_Conveyor.after.TcPOU");

        // Act
        var units = _splitter.Split("FB_Conveyor.TcPOU", content);

        // Assert
        Assert.That(units[0].Name, Is.EqualTo("FB_Conveyor"));
        Assert.That(units.Count(unit => unit.Kind == "Method"), Is.EqualTo(7));
        Assert.That(
            units.Select(unit => unit.Name),
            Does.Contain("FB_Conveyor.IsRunning").And.Contain("FB_Conveyor.IsRunning.Get"));
        Assert.That(units.Select(unit => unit.Name), Is.Unique);
    }

    [Test]
    public void Test_Split_Method_SeparatesDeclarationImplementationAndFolderPath()
    {
        // Arrange
        var content = Fixture.Read("FB_Conveyor.after.TcPOU");

        // Act
        var method = _splitter.Split("FB_Conveyor.TcPOU", content)
            .Single(unit => unit.Name == "FB_Conveyor.UpdateSpeed");

        // Assert
        Assert.That(method.Parts.Select(part => part.Name), Is.EqualTo(new[] { "declaration", "implementation" }));
        Assert.That(method.Parts[0].Text, Does.StartWith("METHOD PRIVATE UpdateSpeed"));
        Assert.That(method.Parts[1].Text, Does.StartWith("IF NOT _isRunning THEN"));
        Assert.That(method.Metadata["FolderPath"], Is.EqualTo(@"Helpers\"));
        Assert.That(method.Id, Is.EqualTo("{c0ffee00-0000-4000-8000-000000000004}"));
    }

    [Test]
    public void Test_Split_Method_OwnsItsLinesFromStartTagToEndTag()
    {
        // Arrange
        var content = Fixture.Read("FB_Conveyor.after.TcPOU");
        var methodLines = Enumerable.Range(38, 16);

        // Act
        var units = _splitter.Split("FB_Conveyor.TcPOU", content);

        // Assert
        var method = units.Single(unit => unit.Name == "FB_Conveyor.UpdateSpeed");
        Assert.That(methodLines, Is.All.Matches<int>(line => method.Lines.Any(span => span.Overlaps(line, line))));
        Assert.That(methodLines, Has.None.Matches<int>(line => units[0].Lines.Any(span => span.Overlaps(line, line))));
        Assert.That(method.Parts.Select(part => part.FirstLine), Is.EqualTo(new[] { 39, 45 }));
    }

    [Test]
    public void Test_Split_Pou_KeepsFolderTreeAsMetadata()
    {
        // Arrange
        var content = Fixture.Read("FB_Conveyor.after.TcPOU");

        // Act
        var pou = _splitter.Split("FB_Conveyor.TcPOU", content)[0];

        // Assert
        Assert.That(pou.Metadata["Folders"], Does.Contain(@"Diagnostics\"));
        Assert.That(pou.Metadata["SpecialFunc"], Is.EqualTo("None"));
    }

    [Test]
    public void Test_Split_Task_KeepsSettingsAsMetadata()
    {
        // Arrange
        var content = Fixture.Read("PlcTask.TcTTO");

        // Act
        var task = _splitter.Split("PlcTask.TcTTO", content).Single();

        // Assert
        Assert.That(task.Kind, Is.EqualTo("Task"));
        Assert.That(task.Parts, Is.Empty);
        Assert.That(task.Metadata["CycleTime"], Is.EqualTo("10000"));
    }

    [Test]
    public void Test_Split_GraphicalImplementation_IsOpaque()
    {
        // Arrange
        const string content = """
            <TcPlcObject>
              <POU Name="FB_Graphical" Id="{1}">
                <Declaration><![CDATA[FUNCTION_BLOCK FB_Graphical]]></Declaration>
                <Implementation><FBD><network /></FBD></Implementation>
              </POU>
            </TcPlcObject>
            """;

        // Act
        var pou = _splitter.Split("FB_Graphical.TcPOU", content).Single();

        // Assert
        Assert.That(pou.Parts[1].OpaqueNotice, Is.EqualTo(TwinCatSplitter.GraphicalNotice));
    }

    [Test]
    public void Test_Split_ConflictMarkers_FallsBackToWholeFile()
    {
        // Arrange
        const string content = "<TcPlcObject>\n<<<<<<< HEAD\n</TcPlcObject>";

        // Act
        var unit = _splitter.Split("FB_Broken.TcPOU", content).Single();

        // Assert
        Assert.That(unit.Name, Is.EqualTo(WholeFileSplitter.UnitName));
    }

    [Test]
    public void Test_Split_SafetyProject_ReportsOnlyTheCrcNotice()
    {
        // Act
        var unit = new SafetyProjectSplitter().Split("EL1918 Term 4.sds", "<safety/>").Single();

        // Assert
        Assert.That(unit.Parts.Single().OpaqueNotice, Is.EqualTo(SafetyProjectSplitter.Notice));
    }
}
