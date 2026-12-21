using Walk.Core;

namespace Walk.Tests;

[Category("Unit")]
public class TextDiffTests
{
    [Test]
    public void Test_Compute_InsertedLine_ReturnsOneHunkWithContext()
    {
        // Arrange
        const string oldText = "a\nb\nc\nd\ne\nf\ng\nh\n";
        const string newText = "a\nb\nc\nd\nnew\ne\nf\ng\nh\n";

        // Act
        var hunks = TextDiff.Compute(oldText, newText);

        // Assert
        Assert.That(hunks, Has.Count.EqualTo(1));
        var hunk = hunks[0];
        Assert.That((hunk.OldStart, hunk.OldCount, hunk.NewStart, hunk.NewCount), Is.EqualTo((2, 6, 2, 7)));
        Assert.That(
            hunk.Lines.Single(line => line.Kind == DiffLineKind.Inserted).Text,
            Is.EqualTo("new"));
    }

    [Test]
    public void Test_Compute_ChangesFarApart_ReturnsSeparateHunks()
    {
        // Arrange
        var oldLines = Enumerable.Range(1, 30).Select(number => $"line {number}").ToList();
        var newLines = oldLines.ToList();
        newLines[1] = "changed 2";
        newLines[25] = "changed 26";

        // Act
        var hunks = TextDiff.Compute(string.Join('\n', oldLines), string.Join('\n', newLines));

        // Assert
        Assert.That(hunks.Select(hunk => hunk.OldStart), Is.EqualTo(new[] { 1, 23 }));
    }

    [Test]
    public void Test_Compute_FromEmpty_StartsAtZeroLikeUnifiedDiff()
    {
        // Act
        var hunk = TextDiff.Compute("", "x\ny\n").Single();

        // Assert
        Assert.That((hunk.OldStart, hunk.OldCount, hunk.NewStart, hunk.NewCount), Is.EqualTo((0, 0, 1, 2)));
    }

    [Test]
    public void Test_Compute_LineEndingsOnly_ReturnsNoHunks()
    {
        // Act
        var hunks = TextDiff.Compute("a\r\nb\r\n", "a\nb\n");

        // Assert
        Assert.That(hunks, Is.Empty);
    }

    [Test]
    public void Test_SideBySide_ReplacedLine_SharesOneRow()
    {
        // Act
        var rows = TextDiff.SideBySide("a\nb\nc", "a\nB\nc");

        // Assert
        Assert.That(
            rows.Select(row => (row.Kind, row.OldLine, row.NewLine)),
            Is.EqualTo(new (RowKind, int?, int?)[]
            {
                (RowKind.Unchanged, 1, 1),
                (RowKind.Changed, 2, 2),
                (RowKind.Unchanged, 3, 3),
            }));
        Assert.That((rows[1].OldText, rows[1].NewText), Is.EqualTo(("b", "B")));
    }

    [Test]
    public void Test_SideBySide_InsertedLine_PadsTheOldSide()
    {
        // Act
        var rows = TextDiff.SideBySide("a\nc", "a\nb\nc");

        // Assert
        Assert.That(
            rows.Select(row => (row.Kind, row.OldLine, row.NewLine)),
            Is.EqualTo(new (RowKind, int?, int?)[]
            {
                (RowKind.Unchanged, 1, 1),
                (RowKind.Inserted, null, 2),
                (RowKind.Unchanged, 2, 3),
            }));
        Assert.That(rows[1].OldText, Is.Empty);
    }

    [Test]
    public void Test_SideBySide_MoreDeletedThanInserted_PadsTheNewSide()
    {
        // Act
        var rows = TextDiff.SideBySide("a\nx\ny\nc", "a\nz\nc");

        // Assert
        Assert.That(
            rows.Select(row => (row.Kind, row.OldLine, row.NewLine)),
            Is.EqualTo(new (RowKind, int?, int?)[]
            {
                (RowKind.Unchanged, 1, 1),
                (RowKind.Changed, 2, 2),
                (RowKind.Deleted, 3, null),
                (RowKind.Unchanged, 4, 3),
            }));
    }

    [Test]
    public void Test_SideBySide_EmptyOldText_InsertsEveryLine()
    {
        // Act
        var rows = TextDiff.SideBySide("", "a\nb\n");

        // Assert
        Assert.That(rows.Select(row => row.Kind), Is.EqualTo(new[] { RowKind.Inserted, RowKind.Inserted }));
    }

    [Test]
    public void Test_ChangedWords_RenamedVariable_MarksOnlyThatWord()
    {
        // Act
        var (oldWords, newWords) = TextDiff.ChangedWords("_speed := requestedSpeed;", "_targetSpeed := requestedSpeed;");

        // Assert
        Assert.That(oldWords, Is.EqualTo(new[] { new TextRange(0, 6) }));
        Assert.That(newWords, Is.EqualTo(new[] { new TextRange(0, 12) }));
    }

    [Test]
    public void Test_ChangedWords_InsertedArgument_MarksNothingOnTheOldSide()
    {
        // Act
        var (oldWords, newWords) = TextDiff.ChangedWords("Stop(axis);", "Stop(axis, TRUE);");

        // Assert
        Assert.That(oldWords, Is.Empty);
        Assert.That(newWords, Is.EqualTo(new[] { new TextRange(9, 6) }));
    }

    [Test]
    public void Test_SideBySide_IgnoreWhitespace_ReindentedLineIsUnchanged()
    {
        // Act
        var rows = TextDiff.SideBySide("IF a THEN\n  b := 1;\nEND_IF", "IF a THEN\n    b  :=  1;\nEND_IF", ignoreWhitespace: true);

        // Assert
        Assert.That(rows.Select(row => row.Kind), Is.All.EqualTo(RowKind.Unchanged));
        Assert.That(rows[1].NewText, Is.EqualTo("    b  :=  1;"));
    }

    [Test]
    public void Test_SideBySide_IgnoreWhitespace_StillShowsARealChange()
    {
        // Act
        var rows = TextDiff.SideBySide("x := 1;", "x  := 2;", ignoreWhitespace: true);

        // Assert
        Assert.That(rows, Is.EqualTo(new[] { new SideBySideRow(RowKind.Changed, 1, "x := 1;", 1, "x  := 2;") }));
    }

    [Test]
    public void Test_ChangedWords_IgnoreWhitespace_LeavesOutSpacingChanges()
    {
        // Act
        var (oldWords, newWords) = TextDiff.ChangedWords("x := 1;", "x  := 2;", ignoreWhitespace: true);

        // Assert
        Assert.That(oldWords, Is.EqualTo(new[] { new TextRange(5, 1) }));
        Assert.That(newWords, Is.EqualTo(new[] { new TextRange(6, 1) }));
    }
}
