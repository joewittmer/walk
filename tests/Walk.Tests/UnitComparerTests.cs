using Walk.Core;
using Walk.TwinCat;

namespace Walk.Tests;

[Category("Unit")]
public class UnitComparerTests
{
    private const string FirstId = "{00000000-0000-0000-0000-00000000000a}";
    private const string SecondId = "{00000000-0000-0000-0000-00000000000b}";

    private readonly TwinCatSplitter _splitter = new();

    [Test]
    public void Test_Compare_MethodsReordered_ReturnsNoChanges()
    {
        // Arrange
        var before = Fixture.Pou(("First", FirstId, @"A\", "x := 1;\n"), ("Second", SecondId, @"A\", "y := 2;\n"));
        var after = Fixture.Pou(("Second", SecondId, @"A\", "y := 2;\n"), ("First", FirstId, @"A\", "x := 1;\n"));

        // Act
        var changes = Compare(before, after);

        // Assert
        Assert.That(changes, Is.Empty);
    }

    [Test]
    public void Test_Compare_MethodMovedToAnotherFolder_ReportsOneNonCodeLine()
    {
        // Arrange
        var before = Fixture.Pou(("First", FirstId, @"States\Idle\", "x := 1;\n"));
        var after = Fixture.Pou(("First", FirstId, @"States\Execute\", "x := 1;\n"));

        // Act
        var change = Compare(before, after).Single();

        // Assert
        Assert.That(change.Parts, Is.Empty);
        Assert.That(change.MetadataChanges, Is.EqualTo(new[] { @"FolderPath: ""States\Idle\"" -> ""States\Execute\""" }));
    }

    [Test]
    public void Test_Compare_MethodRenamedWithSameId_ReportsRename()
    {
        // Arrange
        var before = Fixture.Pou(("OldName", FirstId, @"A\", "x := 1;\n"));
        var after = Fixture.Pou(("NewName", FirstId, @"A\", "x := 1;\n"));

        // Act
        var change = Compare(before, after).Single(unit => unit.Kind == "Method");

        // Assert
        Assert.That(change.Change, Is.EqualTo(ChangeKind.Renamed));
        Assert.That((change.OldName, change.Name), Is.EqualTo(("FB_Test.OldName", "FB_Test.NewName")));
    }

    [Test]
    public void Test_Compare_IndentationOnly_ReportsFormattingOnly()
    {
        // Arrange
        var before = Fixture.Pou(("First", FirstId, @"A\", "IF x THEN\ny := 1;\nEND_IF\n"));
        var after = Fixture.Pou(("First", FirstId, @"A\", "IF x THEN\n    y := 1;\nEND_IF\n"));

        // Act
        var part = Compare(before, after).Single().Parts.Single();

        // Assert
        Assert.That(part.Notice, Is.EqualTo(UnitComparer.FormattingOnlyNotice));
        Assert.That(part.Hunks, Is.Empty);
    }

    [Test]
    public void Test_Compare_MethodAddedAndDeleted_ReportsBoth()
    {
        // Arrange
        var before = Fixture.Pou(("Gone", FirstId, @"A\", "x := 1;\n"));
        var after = Fixture.Pou(("Fresh", SecondId, @"A\", "y := 2;\n"));

        // Act
        var changes = Compare(before, after);

        // Assert
        Assert.That(
            changes.Select(change => (change.Name, change.Change)),
            Is.EqualTo(new[] { ("FB_Test.Fresh", ChangeKind.Added), ("FB_Test.Gone", ChangeKind.Deleted) }));
    }

    private IReadOnlyList<UnitChange> Compare(string before, string after) =>
        UnitComparer.Compare(_splitter.Split("FB_Test.TcPOU", before), _splitter.Split("FB_Test.TcPOU", after));
}
