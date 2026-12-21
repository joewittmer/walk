using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Walk.App;

/// <summary>
/// Draws the markdown agents write in explanations and answers: paragraphs, headings, lists, quotes, code blocks,
/// and inline code, bold and links. Links show as text; the app opens nothing by itself.
/// </summary>
public static partial class Markdown
{
    private static readonly IBrush CodeBackground = new SolidColorBrush(Color.Parse(AppTheme.IsLight ? "#ECEAE3" : "#2A2A2E"));
    private static readonly IBrush CodeText = new SolidColorBrush(Color.Parse(AppTheme.IsLight ? "#A31515" : "#D69D85"));
    private static readonly IBrush LinkText = new SolidColorBrush(Color.Parse(AppTheme.IsLight ? "#0969DA" : "#6CB6FF"));
    private static readonly IBrush QuoteEdge = new SolidColorBrush(Color.Parse(AppTheme.IsLight ? "#C9C7BF" : "#555555"));

    public static StackPanel Render(string markdown)
    {
        var panel = new StackPanel { Spacing = 8 };
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Trim('\n').Split('\n');
        var paragraph = new List<string>();

        void EndParagraph()
        {
            if (paragraph.Count > 0)
            {
                panel.Children.Add(Text(string.Join(' ', paragraph)));
                paragraph.Clear();
            }
        }

        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                EndParagraph();
                var code = new List<string>();
                while (++index < lines.Length && !lines[index].TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    code.Add(lines[index]);
                }

                panel.Children.Add(CodeBlock(string.Join('\n', code)));
            }
            else if (trimmed.Length == 0)
            {
                EndParagraph();
            }
            else if (Heading().Match(trimmed) is { Success: true } heading)
            {
                EndParagraph();
                var block = Text(heading.Groups[2].Value);
                block.FontWeight = FontWeight.SemiBold;
                block.FontSize = heading.Groups[1].Length <= 2 ? 17 : 15;
                panel.Children.Add(block);
            }
            else if (ListItem().Match(line) is { Success: true } item)
            {
                EndParagraph();
                var text = item.Groups[3].Value;
                while (index + 1 < lines.Length && Continues(lines[index + 1]))
                {
                    text += " " + lines[++index].Trim();
                }

                panel.Children.Add(Bullet(item.Groups[2].Value, text, item.Groups[1].Value.Length));
            }
            else if (trimmed.StartsWith('>'))
            {
                EndParagraph();
                var quote = new List<string>();
                for (; index < lines.Length && lines[index].TrimStart().StartsWith('>'); index++)
                {
                    quote.Add(lines[index].TrimStart().TrimStart('>').Trim());
                }

                index--;
                panel.Children.Add(new Border
                {
                    BorderBrush = QuoteEdge,
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(10, 0, 0, 0),
                    Child = Render(string.Join('\n', quote)),
                });
            }
            else
            {
                paragraph.Add(trimmed);
            }
        }

        EndParagraph();
        return panel;
    }

    // A wrapped list item goes on in an indented line that starts no item, quote or code block of its own.
    private static bool Continues(string line) =>
        line.StartsWith("  ", StringComparison.Ordinal)
        && !ListItem().IsMatch(line)
        && line.Trim() is { Length: > 0 } text
        && !text.StartsWith('>')
        && !text.StartsWith("```", StringComparison.Ordinal);

    private static Grid Bullet(string marker, string text, int indent)
    {
        var bullet = new Grid { ColumnDefinitions = new ColumnDefinitions("22,*"), Margin = new Thickness(indent * 8, 0, 0, 0) };
        var mark = new TextBlock { Text = marker is "-" or "*" ? "•" : marker, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 6, 0) };
        var body = Text(text);
        Grid.SetColumn(body, 1);
        bullet.Children.Add(mark);
        bullet.Children.Add(body);
        return bullet;
    }

    private static Border CodeBlock(string code) => new()
    {
        Background = CodeBackground,
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(8, 6),
        Child = new SelectableTextBlock { Text = code, FontFamily = AppTheme.CodeFont, FontSize = 12.5, TextWrapping = TextWrapping.Wrap },
    };

    /// <summary>One block of text with its inline code, bold and links.</summary>
    public static SelectableTextBlock Text(string text)
    {
        var block = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        AddInlines(block.Inlines!, text, FontWeight.Normal);
        return block;
    }

    // Bold text may hold code or links of its own, so its inside is read the same way.
    private static void AddInlines(InlineCollection inlines, string text, FontWeight weight)
    {
        var position = 0;
        foreach (Match match in Inline().Matches(text))
        {
            if (match.Index > position)
            {
                inlines.Add(new Run(text[position..match.Index]) { FontWeight = weight });
            }

            if (match.Groups["bold"].Success)
            {
                AddInlines(inlines, match.Groups["bold"].Value, FontWeight.Bold);
            }
            else
            {
                inlines.Add(match.Groups["code"].Success
                    ? new Run(match.Groups["code"].Value) { FontFamily = AppTheme.CodeFont, Foreground = CodeText, Background = CodeBackground, FontWeight = weight }
                    : new Run(match.Groups["link"].Value) { Foreground = LinkText, FontWeight = weight });
            }

            position = match.Index + match.Length;
        }

        if (position < text.Length)
        {
            inlines.Add(new Run(text[position..]) { FontWeight = weight });
        }
    }

    [GeneratedRegex(@"^(#{1,6})\s+(.*)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^(\s*)([-*]|\d+\.)\s+(.*)$")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"\*\*(?<bold>.+?)\*\*|`(?<code>[^`]+)`|\[(?<link>[^\]]+)\]\([^)]*\)")]
    private static partial Regex Inline();
}
