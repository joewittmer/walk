using static Walk.Core.ChangeText;

namespace Walk.Core;

/// <summary>Writes changes as plain text that reads well in a terminal and in a chat with Claude.</summary>
public sealed class ChangeWriter(TextWriter writer, bool useColor)
{
    private const string Bold = "\e[1m";
    private const string Red = "\e[31m";
    private const string Green = "\e[32m";
    private const string Cyan = "\e[36m";
    private const string Yellow = "\e[33m";
    private const string Reset = "\e[0m";

    public void WriteSummary(string title, IReadOnlyList<FileChange> files)
    {
        var unitCount = files.Sum(file => file.Units.Count);
        WriteLine($"# {title}", Bold);
        writer.WriteLine($"{files.Count} files, {unitCount} units changed");
        writer.WriteLine();

        foreach (var file in files)
        {
            writer.WriteLine($"{Symbol(file.Change)} {DescribePath(file)}");
            if (file.Units.Count == 0)
            {
                writer.WriteLine($"    {DescribeEmptyFile(file)}");
            }

            foreach (var unit in file.Units)
            {
                var (inserted, deleted) = CountLines(unit);
                var counts = inserted + deleted > 0 ? $"  +{inserted} -{deleted}" : "";
                writer.WriteLine($"    {Symbol(unit.Change)} {DescribeUnit(unit)}{counts}");
            }
        }
    }

    public void WriteDetails(IReadOnlyList<FileChange> files)
    {
        foreach (var file in files)
        {
            writer.WriteLine();
            WriteLine($"## {DescribePath(file)} ({Describe(file.Change)})", Bold);
            if (file.Units.Count == 0)
            {
                writer.WriteLine(DescribeEmptyFile(file));
            }

            foreach (var unit in file.Units)
            {
                WriteUnit(unit);
            }
        }
    }

    private void WriteUnit(UnitChange unit)
    {
        writer.WriteLine();
        WriteLine($"### {DescribeUnit(unit)} ({Describe(unit.Change)})", Bold);

        foreach (var metadataChange in unit.MetadataChanges)
        {
            WriteLine($"non-code change: {metadataChange}", Yellow);
        }

        foreach (var part in unit.Parts)
        {
            if (part.Notice is not null)
            {
                WriteLine($"{part.Name}: {part.Notice}", Yellow);
                continue;
            }

            foreach (var hunk in part.Hunks)
            {
                WriteLine(
                    $"{part.Name} @@ -{hunk.OldStart},{hunk.OldCount} +{hunk.NewStart},{hunk.NewCount} @@",
                    Cyan);
                foreach (var line in hunk.Lines)
                {
                    WriteDiffLine(line);
                }
            }
        }
    }

    private void WriteDiffLine(DiffLine line)
    {
        switch (line.Kind)
        {
            case DiffLineKind.Inserted:
                WriteLine("+" + line.Text, Green);
                break;
            case DiffLineKind.Deleted:
                WriteLine("-" + line.Text, Red);
                break;
            default:
                writer.WriteLine(" " + line.Text);
                break;
        }
    }

    private void WriteLine(string text, string color)
    {
        writer.WriteLine(useColor ? color + text + Reset : text);
    }
}
