using System.Text;

namespace Walk.Core;

/// <summary>One part of a unit in a working file, as an editor opens it, with its text in LF line endings.</summary>
/// <param name="FirstLine">The line of the file on which the part's text starts.</param>
public sealed record EditedPart(
    string FullPath,
    string UnitKind,
    string UnitName,
    string? UnitId,
    string PartName,
    string Text,
    int FirstLine)
{
    public int LineCount => Text.Count(character => character == '\n') + 1;

    public bool HasLine(int fileLine) => fileLine >= FirstLine && fileLine < FirstLine + LineCount;

    public bool IsPartOf(ReviewUnit unit) => UnitId is not null && unit.Id is not null
        ? UnitId == unit.Id
        : UnitKind == unit.Kind && UnitName == unit.Name;
}

public enum PartSaveResult
{
    Saved,

    /// <summary>The part on disk no longer reads as it did when it was opened or last saved, so nothing was written.</summary>
    ChangedOnDisk,

    /// <summary>The file can't hold the new text as this part, such as Structured Text containing ]]>, so nothing was written.</summary>
    CannotHoldText,
}

/// <summary>
/// Reads a part of a unit from its working file and writes a new text in its place. Only the part's own text is
/// replaced, in the file's line endings and encoding, so the rest of the file stays exactly as it was.
/// </summary>
public static class PartEdit
{
    /// <summary>The editable part on a line of the file, or null when the line holds no part that can be edited.</summary>
    public static EditedPart? At(string fullPath, IFileSplitter splitter, int fileLine)
    {
        var file = WorkingFile.Read(fullPath);
        return splitter.Split(fullPath, file.Text)
            .SelectMany(unit => unit.Parts.Where(part => part.Source is not null).Select(part => Opened(fullPath, unit, part)))
            .FirstOrDefault(part => part.HasLine(fileLine));
    }

    /// <summary>The part as its file now has it, or null when the file no longer has it.</summary>
    public static EditedPart? Reopen(EditedPart part, IFileSplitter splitter) =>
        Find(part, splitter, WorkingFile.Read(part.FullPath).Text) is ({ } unit, { Source: not null } found)
            ? Opened(part.FullPath, unit, found)
            : null;

    /// <summary>Writes text in place of the part, if the file still has the part as it was opened.</summary>
    /// <returns>The result, and the part as it now reads; the part as given unless it was saved.</returns>
    public static (PartSaveResult Result, EditedPart Part) Save(EditedPart part, IFileSplitter splitter, string text)
    {
        text = Normalize(text);
        var file = WorkingFile.Read(part.FullPath);
        var current = Find(part, splitter, file.Text);
        if (current is not ({ } unit, { Source: { } source } unitPart) || Normalize(unitPart.Text) != part.Text)
        {
            return (PartSaveResult.ChangedOnDisk, part);
        }

        var written = file.Text[source];
        var lineEnding = written.Contains("\r\n", StringComparison.Ordinal) || (!written.Contains('\n') && file.Text.Contains("\r\n", StringComparison.Ordinal))
            ? "\r\n"
            : "\n";
        var (start, end) = (source.Start.GetOffset(file.Text.Length), source.End.GetOffset(file.Text.Length));
        var content = string.Concat(file.Text.AsSpan(0, start), text.Replace("\n", lineEnding, StringComparison.Ordinal), file.Text.AsSpan(end));

        // Only a file that reads back the same text in the same place can be written without changing anything else.
        if (Find(part, splitter, content) is not (_, { } saved) || Normalize(saved.Text) != text)
        {
            return (PartSaveResult.CannotHoldText, part);
        }

        (file with { Text = content }).Write(part.FullPath);
        return (PartSaveResult.Saved, Opened(part.FullPath, unit, saved));
    }

    private static (ReviewUnit Unit, UnitPart Part)? Find(EditedPart part, IFileSplitter splitter, string content) =>
        splitter.Split(part.FullPath, content)
            .Where(part.IsPartOf)
            .SelectMany(unit => unit.Parts.Where(unitPart => unitPart.Name == part.PartName).Select(unitPart => ((ReviewUnit, UnitPart)?)(unit, unitPart)))
            .FirstOrDefault();

    private static EditedPart Opened(string fullPath, ReviewUnit unit, UnitPart part) =>
        new(fullPath, unit.Kind, unit.Name, unit.Id, part.Name, Normalize(part.Text), part.FirstLine);

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>A file's text, and the encoding and byte order mark it is written back with.</summary>
    private sealed record WorkingFile(string Text, Encoding Encoding, bool HasByteOrderMark)
    {
        public static WorkingFile Read(string path)
        {
            var bytes = File.ReadAllBytes(path);
            using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
            var text = reader.ReadToEnd();
            var encoding = reader.CurrentEncoding;
            return new WorkingFile(text, encoding, encoding.GetPreamble() is { Length: > 0 } mark && bytes.AsSpan().StartsWith(mark));
        }

        public void Write(string path) =>
            File.WriteAllBytes(path, [.. HasByteOrderMark ? Encoding.GetPreamble() : [], .. Encoding.GetBytes(Text)]);
    }
}
