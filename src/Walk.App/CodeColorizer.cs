using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace Walk.App;

/// <summary>Colors each line of an editor with the code colors of its line index.</summary>
internal sealed class CodeColorizer(Dictionary<int, IReadOnlyList<CodeColor>> colors) : DocumentColorizingTransformer
{
    protected override void ColorizeLine(DocumentLine line)
    {
        if (!colors.TryGetValue(line.LineNumber - 1, out var lineColors))
        {
            return;
        }

        foreach (var color in lineColors.Where(color => color.Start < line.Length))
        {
            ChangeLinePart(
                line.Offset + color.Start,
                line.Offset + Math.Min(color.Start + color.Length, line.Length),
                element => element.TextRunProperties.SetForegroundBrush(color.Brush));
        }
    }
}
