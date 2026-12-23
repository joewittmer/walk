using System.Text;
using Walk.Core;
using Walk.TwinCat;

namespace Walk.Tests;

public class PartEditTests
{
    private static readonly TwinCatSplitter TwinCat = new();
    private string _folder = "";

    [SetUp]
    public void SetUp()
    {
        _folder = Path.Combine(Path.GetTempPath(), "walk-edit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_folder, true);

    [TestCase("FB_Conveyor.before.TcPOU")]
    [TestCase("FB_Conveyor.after.TcPOU")]
    [TestCase("ST_ConveyorStatus.after.TcDUT")]
    public void Test_Split_TwinCatFixture_PlacesEveryCodePartOnItsText(string fixture)
    {
        // Arrange
        var content = Fixture.Read(fixture);

        // Act
        var parts = TwinCat.Split(fixture, content).SelectMany(unit => unit.Parts).Where(part => part.OpaqueNotice is null).ToList();

        // Assert
        Assert.That(parts, Is.Not.Empty);
        Assert.That(parts.Select(part => part.Source is { } source ? content[source].Replace("\r\n", "\n") : null), Is.EqualTo(parts.Select(part => part.Text)));
    }

    [Test]
    public void Test_Save_TwinCatImplementation_ReplacesOnlyItsTextInTheFilesLineEndings()
    {
        // Arrange
        var path = CopyFixture("FB_Conveyor.after.TcPOU");
        var before = File.ReadAllBytes(path);
        var part = PartEdit.At(path, TwinCat, 24)!;

        // Act
        var (result, saved) = PartEdit.Save(part, TwinCat, "_isRunning := FALSE;\n_speed := 0;\n_ramp := 0;\nStop := TRUE;\n");

        // Assert
        Assert.That((part.UnitName, part.PartName, part.FirstLine), Is.EqualTo(("FB_Conveyor.Stop", TwinCatSplitter.Implementation, 23)));
        Assert.That(result, Is.EqualTo(PartSaveResult.Saved));
        Assert.That(saved.Text, Does.Contain("_ramp := 0;"));
        var expected = Encoding.UTF8.GetString(before).Replace("_speed := 0;\r\nStop := TRUE;", "_speed := 0;\r\n_ramp := 0;\r\nStop := TRUE;");
        Assert.That(Encoding.UTF8.GetString(File.ReadAllBytes(path)), Is.EqualTo(expected));
    }

    [Test]
    public void Test_Save_TwinCatDeclaration_KeepsTheByteOrderMarkAndTheRestOfTheFile()
    {
        // Arrange
        var path = CopyFixture("FB_Conveyor.after.TcPOU");
        var before = File.ReadAllBytes(path);
        var part = PartEdit.At(path, TwinCat, 20)!;

        // Act
        var (result, _) = PartEdit.Save(part, TwinCat, "METHOD Stop : BOOL\nVAR_INPUT\n    bForce : BOOL;\nEND_VAR\n");

        // Assert
        Assert.That((part.UnitName, part.PartName), Is.EqualTo(("FB_Conveyor.Stop", TwinCatSplitter.Declaration)));
        Assert.That(result, Is.EqualTo(PartSaveResult.Saved));
        var after = File.ReadAllBytes(path);
        Assert.That(after[..3], Is.EqualTo(before[..3]));
        Assert.That(
            Encoding.UTF8.GetString(after),
            Is.EqualTo(Encoding.UTF8.GetString(before).Replace("METHOD Stop : BOOL\r\n]]>", "METHOD Stop : BOOL\r\nVAR_INPUT\r\n    bForce : BOOL;\r\nEND_VAR\r\n]]>")));
    }

    [Test]
    public void Test_Save_WholeFileWithCrlfAndByteOrderMark_KeepsBoth()
    {
        // Arrange
        var path = Path.Combine(_folder, "notes.txt");
        File.WriteAllText(path, "one\r\ntwo\r\n", new UTF8Encoding(true));
        var part = PartEdit.At(path, WholeFileSplitter.Instance, 2)!;

        // Act
        var (result, saved) = PartEdit.Save(part, WholeFileSplitter.Instance, "one\ntwo\nthree\n");

        // Assert
        Assert.That(result, Is.EqualTo(PartSaveResult.Saved));
        Assert.That(saved.Text, Is.EqualTo("one\ntwo\nthree\n"));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(new UTF8Encoding(true).GetPreamble().Concat("one\r\ntwo\r\nthree\r\n"u8.ToArray())));
    }

    [Test]
    public void Test_Save_PartChangedOnDisk_WritesNothing()
    {
        // Arrange
        var path = CopyFixture("FB_Conveyor.after.TcPOU");
        var part = PartEdit.At(path, TwinCat, 24)!;
        File.WriteAllText(path, File.ReadAllText(path).Replace("_speed := 0;", "_speed := 1;"), new UTF8Encoding(true));
        var changed = File.ReadAllBytes(path);

        // Act
        var (result, _) = PartEdit.Save(part, TwinCat, "Stop := TRUE;\n");

        // Assert
        Assert.That(result, Is.EqualTo(PartSaveResult.ChangedOnDisk));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(changed));
    }

    [Test]
    public void Test_Save_TextEndingTheCDataSection_WritesNothing()
    {
        // Arrange
        var path = CopyFixture("FB_Conveyor.after.TcPOU");
        var before = File.ReadAllBytes(path);
        var part = PartEdit.At(path, TwinCat, 24)!;

        // Act
        var (result, _) = PartEdit.Save(part, TwinCat, "Stop := TRUE; (* ]]> *)\n");

        // Assert
        Assert.That(result, Is.EqualTo(PartSaveResult.CannotHoldText));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
    }

    [Test]
    public void Test_At_LineOutsideAnyCode_ReturnsNull()
    {
        // Arrange
        var path = CopyFixture("FB_Conveyor.after.TcPOU");

        // Act
        var part = PartEdit.At(path, TwinCat, 19);

        // Assert
        Assert.That(part, Is.Null);
    }

    private string CopyFixture(string fileName)
    {
        var path = Path.Combine(_folder, fileName);
        File.Copy(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", fileName), path);
        return path;
    }
}
