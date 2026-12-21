using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.NUnit;
using Avalonia.Media;

namespace Walk.App.Tests;

[Category("Unit")]
public class MarkdownTests
{
    [AvaloniaTest]
    public void Test_Text_BoldAroundCode_DrawsBoldCodeWithoutBackticks()
    {
        // Act
        var block = Markdown.Text("**Close pedal (`Execute_MoveDown`):** then `MAX`.");

        // Assert
        var runs = block.Inlines!.OfType<Run>().Select(run => (run.Text, run.FontWeight)).ToList();
        Assert.That(runs, Is.EqualTo(new[]
        {
            ("Close pedal (", FontWeight.Bold),
            ("Execute_MoveDown", FontWeight.Bold),
            ("):", FontWeight.Bold),
            (" then ", FontWeight.Normal),
            ("MAX", FontWeight.Normal),
            (".", FontWeight.Normal),
        }));
    }

    [AvaloniaTest]
    public void Test_Render_ListQuoteAndCode_MakesABlockForEach()
    {
        // Act
        var panel = Markdown.Render("""
            Intro line
            continued.

            - first item
              wrapped
            - second

            > A quote.

            ```
            x := 1;
            ```
            """);

        // Assert
        Assert.That(panel.Children.Select(child => child.GetType().Name), Is.EqualTo(new[] { "SelectableTextBlock", "Grid", "Grid", "Border", "Border" }));
        Assert.That(((SelectableTextBlock)panel.Children[0]).Inlines!.OfType<Run>().Single().Text, Is.EqualTo("Intro line continued."));
    }
}
