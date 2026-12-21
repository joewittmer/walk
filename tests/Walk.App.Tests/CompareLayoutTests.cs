using Walk.App;

namespace Walk.App.Tests;

[Category("Unit")]
public class CompareLayoutTests
{
    // Old: a, b, c, d, e. New: a, B, x, y, e. The block pairs b with B, and pads c and d against x and y.
    private static readonly CompareRow[] ReplacedWithMore =
    [
        Row(CompareRowKind.Unchanged, 1, 1),
        Row(CompareRowKind.Changed, 2, 2),
        Row(CompareRowKind.Inserted, null, 3),
        Row(CompareRowKind.Inserted, null, 4),
        Row(CompareRowKind.Unchanged, 3, 5),
    ];

    // Old: a, b, c. New: a, x, y, b, c. Two lines inserted with nothing removed.
    private static readonly CompareRow[] Inserted =
    [
        Row(CompareRowKind.Unchanged, 1, 1),
        Row(CompareRowKind.Inserted, null, 2),
        Row(CompareRowKind.Inserted, null, 3),
        Row(CompareRowKind.Unchanged, 2, 4),
        Row(CompareRowKind.Unchanged, 3, 5),
    ];

    [Test]
    public void Test_Constructor_InsertedRows_AppearOnlyOnTheNewSide()
    {
        // Act
        var layout = new CompareLayout(ReplacedWithMore);

        // Assert
        Assert.That(layout.Rows(isOldSide: true), Is.EqualTo(new[] { 0, 1, 4 }));
        Assert.That(layout.Rows(isOldSide: false), Is.EqualTo(new[] { 0, 1, 2, 3, 4 }));
    }

    [Test]
    public void Test_Constructor_ChangedAndInsertedRows_FormOneBlock()
    {
        // Act
        var layout = new CompareLayout(ReplacedWithMore);

        // Assert
        Assert.That(layout.Blocks, Is.EqualTo(new[] { new ChangeBlock(1, 3, 1, 1, 1, 3) }));
        Assert.That(layout.Blocks[0].Kind, Is.EqualTo(CompareRowKind.Changed));
        Assert.That(layout.BlockOf(3), Is.SameAs(layout.Blocks[0]));
        Assert.That(layout.BlockOf(4), Is.Null);
    }

    [Test]
    public void Test_LineOf_RowMissingOnTheOldSide_GivesTheLineItComesBefore()
    {
        // Act
        var layout = new CompareLayout(Inserted);

        // Assert
        Assert.That(layout.LineOf(2, isOldSide: true), Is.EqualTo(1));
        Assert.That(layout.LineOf(3, isOldSide: true), Is.EqualTo(1));
        Assert.That(layout.LineOf(3, isOldSide: false), Is.EqualTo(3));
        Assert.That(layout.Blocks[0].Kind, Is.EqualTo(CompareRowKind.Inserted));
    }

    [TestCase(0.5, 0.5)]
    [TestCase(1, 1)]
    [TestCase(1.5, 2.5)]
    [TestCase(2, 4)]
    [TestCase(10, 12)]
    public void Test_MapLine_FromTheOldSide_SpreadsTheBlockEvenly(double oldLine, double newLine)
    {
        // Arrange
        var layout = new CompareLayout(ReplacedWithMore);

        // Act
        var mapped = layout.MapLine(oldLine, fromOldSide: true);

        // Assert
        Assert.That(mapped, Is.EqualTo(newLine));
    }

    [TestCase(1, 1)]
    [TestCase(2, 1)]
    [TestCase(2.5, 1)]
    [TestCase(3, 1)]
    [TestCase(4, 2)]
    public void Test_MapLine_ThroughAnInsertion_HoldsTheOldSideStill(double newLine, double oldLine)
    {
        // Arrange
        var layout = new CompareLayout(Inserted);

        // Act
        var mapped = layout.MapLine(newLine, fromOldSide: false);

        // Assert
        Assert.That(mapped, Is.EqualTo(oldLine));
    }

    private static CompareRow Row(CompareRowKind kind, int? oldLine, int? newLine) => new(
        kind,
        oldLine,
        oldLine is null ? "" : $"old {oldLine}",
        newLine,
        newLine is null ? "" : $"new {newLine}");
}
