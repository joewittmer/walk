using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using Walk.App;
using Walk.Core;

namespace Walk.App.Tests;

public class CompareRowsTests
{
    [Test]
    [Category("Unit")]
    public void Test_Fold_LongRunBetweenChanges_KeepsContextNextToEachChange()
    {
        // Arrange
        var rows = new[] { Changed(1) }.Concat(Unchanged(2, 20)).Append(Changed(22)).ToList();

        // Act
        var folded = CompareRows.Fold(rows);

        // Assert
        Assert.That(folded.Select(row => row.Kind), Is.EqualTo(new[]
        {
            CompareRowKind.Changed,
            CompareRowKind.Unchanged, CompareRowKind.Unchanged, CompareRowKind.Unchanged,
            CompareRowKind.Folded,
            CompareRowKind.Unchanged, CompareRowKind.Unchanged, CompareRowKind.Unchanged,
            CompareRowKind.Changed,
        }));
        Assert.That(folded[4].NewText, Is.EqualTo("⋯ 14 unchanged lines"));
        Assert.That(folded[4].FoldedRows, Is.EqualTo(rows.Skip(4).Take(14)));
    }

    [Test]
    [Category("Unit")]
    public void Test_Fold_ShortRunBetweenChanges_StaysUnfolded()
    {
        // Arrange
        var rows = new[] { Changed(1) }.Concat(Unchanged(2, 9)).Append(Changed(11)).ToList();

        // Act
        var folded = CompareRows.Fold(rows);

        // Assert
        Assert.That(folded, Is.EqualTo(rows));
    }

    [Test]
    [Category("Unit")]
    public void Test_Fold_RunAfterHeader_FoldsUpToTheContextBeforeTheChange()
    {
        // Arrange
        var header = new CompareRow(CompareRowKind.Header, null, "implementation", null, "implementation");
        var rows = new[] { header }.Concat(Unchanged(1, 10)).Append(Changed(11)).ToList();

        // Act
        var folded = CompareRows.Fold(rows);

        // Assert
        Assert.That(folded.Select(row => row.Kind), Is.EqualTo(new[]
        {
            CompareRowKind.Header,
            CompareRowKind.Folded,
            CompareRowKind.Unchanged, CompareRowKind.Unchanged, CompareRowKind.Unchanged,
            CompareRowKind.Changed,
        }));
        Assert.That(folded[1].FoldedRows, Has.Count.EqualTo(7));
    }

    [AvaloniaTest]
    [Category("Integration")]
    public void Test_ExpandFold_FoldedRow_ShowsTheHiddenRowsAgain()
    {
        // Arrange
        var rows = new[] { Changed(1) }.Concat(Unchanged(2, 20)).ToList();
        var view = new CompareView();
        view.Show("test", rows);
        var foldIndex = view.Rows.ToList().FindIndex(row => row.Kind == CompareRowKind.Folded);

        // Act
        view.ExpandFold(foldIndex);

        // Assert
        Assert.That(foldIndex, Is.EqualTo(4));
        Assert.That(view.Rows, Is.EqualTo(rows));
    }

    [AvaloniaTest]
    [Category("Integration")]
    public void Test_NextChange_ChangeBelowAnInsertion_ScrollsBothSidesToIt()
    {
        // Arrange: the second change inserts new lines 4 to 23, and the third starts on new line 26 and old line 6.
        var rows = new[] { Changed(1) }
            .Concat(Unchanged(2, 2))
            .Concat(Enumerable.Range(4, 20).Select(line => new CompareRow(CompareRowKind.Inserted, null, "", line, $"new {line}")))
            .Concat(Enumerable.Range(0, 2).Select(offset => new CompareRow(CompareRowKind.Unchanged, 4 + offset, "same", 24 + offset, "same")))
            .Concat(Enumerable.Range(0, 20).Select(offset => new CompareRow(CompareRowKind.Changed, 6 + offset, "old", 26 + offset, "new")))
            .ToList();
        var view = new CompareView();
        var window = new Window { Width = 800, Height = 200, Content = view };
        window.Show();
        view.Show("test", rows);
        Dispatcher.UIThread.RunJobs();

        // Act
        view.NextChange();
        view.NextChange();
        Dispatcher.UIThread.RunJobs();

        // Assert: the new side leaves three lines above the change, and the old side waits at the insertion point.
        var editors = view.GetVisualDescendants().OfType<TextEditor>().ToList();
        var lineHeight = editors[0].TextArea.TextView.DefaultLineHeight;
        Assert.That(editors[1].VerticalOffset / lineHeight, Is.EqualTo(22).Within(0.01));
        Assert.That(editors[0].VerticalOffset / lineHeight, Is.EqualTo(3).Within(0.01));
        window.Close();
    }

    [Test]
    [Category("Unit")]
    public void Test_Fold_TenLinesOfContext_KeepsTenNextToEachChange()
    {
        // Arrange
        var rows = new[] { Changed(1) }.Concat(Unchanged(2, 30)).Append(Changed(32)).ToList();

        // Act
        var folded = CompareRows.Fold(rows, contextRows: 10);
        var unfolded = CompareRows.Fold(rows, contextRows: int.MaxValue);

        // Assert
        Assert.That(folded.Count(row => row.Kind == CompareRowKind.Unchanged), Is.EqualTo(20));
        Assert.That(folded.Single(row => row.Kind == CompareRowKind.Folded).NewText, Is.EqualTo("⋯ 10 unchanged lines"));
        Assert.That(unfolded, Is.EqualTo(rows));
    }

    [Test]
    [Category("Unit")]
    public void Test_Unify_ChangedAndInsertedRun_ListsRemovedLinesThenAddedLines()
    {
        // Arrange
        var rows = new List<CompareRow>
        {
            new(CompareRowKind.Unchanged, 1, "same", 1, "same"),
            new(CompareRowKind.Changed, 2, "old 2", 2, "new 2"),
            new(CompareRowKind.Inserted, null, "", 3, "new 3"),
            new(CompareRowKind.Deleted, 3, "old 3", null, ""),
            new(CompareRowKind.Unchanged, 4, "after", 4, "after"),
        };

        // Act
        var unified = CompareRows.Unify(rows);

        // Assert
        Assert.That(unified.Select(row => (row.Kind, row.OldLine, row.NewLine, row.NewText)), Is.EqualTo(new (CompareRowKind, int?, int?, string)[]
        {
            (CompareRowKind.Unchanged, 1, 1, "same"),
            (CompareRowKind.Deleted, 2, null, "old 2"),
            (CompareRowKind.Deleted, 3, null, "old 3"),
            (CompareRowKind.Inserted, null, 2, "new 2"),
            (CompareRowKind.Inserted, null, 3, "new 3"),
            (CompareRowKind.Unchanged, 4, 4, "after"),
        }));
        Assert.That(CompareRows.FileLines(unified, 1).New, Is.EqualTo(new[] { new LineSpan(2, 3) }));
    }

    [AvaloniaTest]
    [Category("Integration")]
    public void Test_DiffLayout_Unified_ShowsOneEditorWithEveryRowAndOneBlock()
    {
        // Arrange
        var rows = new[] { Changed(1) }.Concat(Unchanged(2, 2)).ToList();
        var view = new CompareView();
        var window = new Window { Width = 800, Height = 200, Content = view };
        window.Show();
        view.Show("test", rows);
        var changed = 0;
        view.ViewChanged += (_, _) => changed++;

        // Act
        view.DiffLayout = DiffLayout.Unified;
        Dispatcher.UIThread.RunJobs();

        // Assert
        var editors = view.GetVisualDescendants().OfType<TextEditor>().ToList();
        Assert.That(editors.Count(editor => editor.IsVisible), Is.EqualTo(1));
        Assert.That(editors.Single(editor => editor.IsVisible).Text, Is.EqualTo("old 1\nnew 1\nline 2\nline 3"));
        Assert.That(view.Blocks.Single(), Is.EqualTo(new ChangeBlock(0, 2, 0, 2, 0, 2)));
        Assert.That(changed, Is.EqualTo(1));
        window.Close();
    }

    [TestCase("PlcProgram/Conveyor/FB_Conveyor.TcPOU", ChangeKind.Modified, null, "POU FB_Conveyor (PlcProgram/Conveyor)")]
    [TestCase("PlcProgram/DUTs/ST_Axis.TcDUT", ChangeKind.Added, null, "DUT ST_Axis (PlcProgram/DUTs · added)")]
    [TestCase("PlcProgram/New/GVL_Io.TcGVL", ChangeKind.Renamed, "PlcProgram/Old/GVL_Io.TcGVL", "GVL GVL_Io (PlcProgram/New · moved from PlcProgram/Old/GVL_Io.TcGVL)")]
    [TestCase("README.md", ChangeKind.Modified, null, "README.md")]
    [Category("Unit")]
    public void Test_FileTitle_File_NamesItsObjectThenItsFolder(string path, ChangeKind change, string? oldPath, string expected)
    {
        // Arrange
        var file = new FileChange(path, oldPath, change, [], []);

        // Act
        var title = CompareRows.FileTitle(file);

        // Assert
        Assert.That(title, Is.EqualTo(expected));
    }

    private static CompareRow Changed(int line) => new(CompareRowKind.Changed, line, $"old {line}", line, $"new {line}");

    private static IEnumerable<CompareRow> Unchanged(int firstLine, int count) => Enumerable
        .Range(firstLine, count)
        .Select(line => new CompareRow(CompareRowKind.Unchanged, line, $"line {line}", line, $"line {line}"));
}
