using AvaloniaEdit.Document;
using AvaloniaEdit.Highlighting;
using TextMateSharp.Grammars;
using Walk.App;
using Walk.Core;

namespace Walk.App.Tests;

[Category("Unit")]
public class CodeHighlightingTests
{
    [Test]
    public void Test_Highlighting_IfStatement_ColorsKeywordsNumbersAndComment()
    {
        // Act
        var sections = Sections("IF _speed < 16#FF AND NOT _isRunning THEN // limit");

        // Assert
        Assert.That(sections, Is.EqualTo(new[]
        {
            ("IF", "Control"),
            ("16#FF", "Number"),
            ("AND", "Operator"),
            ("NOT", "Operator"),
            ("THEN", "Control"),
            ("// limit", "Comment"),
        }));
    }

    [Test]
    public void Test_Highlighting_EscapedQuote_StaysInsideTheString()
    {
        // Act
        var sections = Sections("message := 'It$'s done';");

        // Assert
        Assert.That(sections, Is.EqualTo(new[] { ("'It$'s done'", "String") }));
    }

    [Test]
    public void Test_Highlighting_Declaration_ColorsTypesDurationsAndPragmas()
    {
        // Act
        var sections = Sections("{attribute 'hide'} _timer : TON := (PT := T#1S500MS); _count : dint;");

        // Assert
        Assert.That(sections, Is.EqualTo(new[]
        {
            ("{attribute 'hide'}", "Pragma"),
            ("T#1S500MS", "Number"),
            ("dint", "Type"),
        }));
    }

    [Test]
    public void Test_Highlighting_BlockComment_RunsAcrossLines()
    {
        // Arrange
        var document = new TextDocument("(* first\nsecond *) x := 1;");
        var highlighter = new DocumentHighlighter(document, CodeHighlighting.StructuredText);

        // Act
        var second = Sections(document, highlighter.HighlightLine(2));

        // Assert
        Assert.That(second, Is.EqualTo(new[] { ("second *)", "Comment"), ("1", "Number") }));
    }

    [Test]
    public void Test_ColorsOf_CSharpLine_UsesDarkPlusColors()
    {
        // Act
        var colors = Colors("Program.cs", "public int Count => 42; // total");

        // Assert
        Assert.That(colors, Is.SupersetOf(new[]
        {
            ("public", "#ff569cd6"),
            ("int", "#ff569cd6"),
            ("Count", "#ff9cdcfe"),
            ("42", "#ffb5cea8"),
            ("//", "#ff6a9955"),
            (" total", "#ff6a9955"),
        }));
    }

    [TestCase("Program.cs", "return total;", "return")]
    [TestCase("main.c", "return total;", "return")]
    [TestCase("main.cpp", "return total;", "return")]
    [TestCase("Main.java", "return total;", "return")]
    [TestCase("main.swift", "func total() -> Int {", "func")]
    [TestCase("app.js", "const total = 42;", "const")]
    [TestCase("app.ts", "const total: number = 42;", "const")]
    [TestCase("script.py", "def total():", "def")]
    [TestCase("main.go", "func total() int {", "func")]
    [TestCase("main.rs", "fn total() -> i32 {", "fn")]
    [TestCase("app.rb", "def total", "def")]
    [TestCase("index.php", "<?php function total() {}", "function")]
    [TestCase("Module.vb", "Function Total() As Integer", "Function")]
    [TestCase("build.ps1", "function Get-Total {", "function")]
    [TestCase("build.sh", "if [ -f total ]; then", "if")]
    [TestCase("query.sql", "SELECT total FROM sales", "SELECT")]
    [TestCase("index.html", "<div class=\"total\"></div>", "div")]
    [TestCase("site.css", ".total { color: red; }", "color")]
    [TestCase("data.json", "{ \"total\": 42 }", "42")]
    [TestCase("project.xml", "<total>42</total>", "total")]
    [TestCase("config.yaml", "total: 42", "42")]
    [TestCase("notes.md", "# Total", "Total")]
    public void Test_ColorsOf_CommonLanguage_ColorsItsCode(string path, string line, string token)
    {
        // Act
        var colors = Colors(path, line);

        // Assert
        Assert.That(
            colors.Where(color => color.Text.Trim() == token).Select(color => color.Color),
            Is.Not.Empty.And.None.EqualTo(CodeHighlighting.CodeText.ToString()));
    }

    [Test]
    public void Test_ColorsOf_PythonStringRunningOverLines_KeepsTheStringColor()
    {
        // Act
        var colors = CodeHighlighting.ColorsOf(File("script.py", "text = \"\"\"first\nsecond\"\"\""), oldSide: false)!;

        // Assert
        Assert.That(colors[2].Select(color => color.Brush.ToString()).Distinct(), Is.EqualTo(new[] { "#ffce9178" }));
    }

    [Test]
    public void Test_ColorsOf_StructuredTextUnits_UsesTheStructuredTextGrammar()
    {
        // Arrange
        var part = new PartChange("Implementation", "", "IF _isRunning THEN", [], NewFirstLine: 40);
        var file = File("FB_Conveyor.TcPOU") with { Units = [new UnitChange("Method", "FB_Conveyor.Jog", null, ChangeKind.Modified, [part], [], [], [])] };

        // Act
        var colors = CodeHighlighting.ColorsOf(file, oldSide: false)!;

        // Assert
        Assert.That(colors[40].Select(color => (color.Start, color.Length)), Is.EqualTo(new[] { (0, 2), (14, 4) }));
    }

    [Test]
    public void Test_ColorsOf_UnknownExtension_IsPlainText()
    {
        // Act
        var colors = CodeHighlighting.ColorsOf(File("notes.unknownext", "anything"), oldSide: false);

        // Assert
        Assert.That(colors, Is.Null);
    }

    [Test]
    public void Test_Use_LightTheme_ColorsCodeAndStructuredTextInIt()
    {
        // Arrange
        var part = new PartChange("Implementation", "", "IF _isRunning THEN // stop", []);
        var unit = File("FB_Conveyor.TcPOU") with { Units = [new UnitChange("Method", "FB_Conveyor.Jog", null, ChangeKind.Modified, [part], [], [], [])] };

        try
        {
            // Act
            CodeHighlighting.Use(ThemeName.LightPlus, isXaeStructuredText: true);
            var csharp = Colors("Program.cs", "public int Count;");
            var structuredText = CodeHighlighting.ColorsOf(unit, oldSide: false)![1].Select(color => color.Brush.ToString());

            // Assert
            Assert.That(csharp, Does.Contain(("public", "Blue")));
            Assert.That(structuredText, Is.EqualTo(new[] { "Blue", "Blue", "Green" }));
        }
        finally
        {
            CodeHighlighting.Use(ThemeName.DarkPlus, isXaeStructuredText: true);
        }
    }

    [Test]
    public void Test_Use_ColorWithAlphaLast_ReadsItAsTheThemeWritesIt()
    {
        try
        {
            // Act
            CodeHighlighting.Use(ThemeName.Red, isXaeStructuredText: true);

            // Assert
            Assert.That(CodeHighlighting.LineNumbers.ToString(), Is.EqualTo("#88ff7777"));
        }
        finally
        {
            CodeHighlighting.Use(ThemeName.DarkPlus, isXaeStructuredText: true);
        }
    }

    private static FileChange File(string path, string text = "") => new(
        path,
        null,
        ChangeKind.Modified,
        [new UnitChange("File", WholeFileSplitter.UnitName, null, ChangeKind.Modified, [new PartChange("Text", "", text, [])], [], [], [])],
        []);

    private static IReadOnlyList<(string Text, string Color)> Colors(string path, string line) => CodeHighlighting
        .ColorsOf(File(path, line), oldSide: false)![1]
        .Select(color => (line.Substring(color.Start, color.Length), color.Brush.ToString()!))
        .ToList();

    private static IReadOnlyList<(string Text, string Color)> Sections(string line)
    {
        var document = new TextDocument(line);
        var highlighter = new DocumentHighlighter(document, CodeHighlighting.StructuredText);
        return Sections(document, highlighter.HighlightLine(1));
    }

    private static IReadOnlyList<(string Text, string Color)> Sections(TextDocument document, HighlightedLine line) => line.Sections
        .Where(section => section.Color?.Name is not null)
        .Select(section => (document.GetText(section.Offset, section.Length), section.Color.Name))
        .ToList();
}
