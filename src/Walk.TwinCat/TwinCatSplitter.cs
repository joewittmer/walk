using System.Xml;
using System.Xml.Linq;
using Walk.Core;

namespace Walk.TwinCat;

/// <summary>
/// Splits TwinCAT PLC object files into one unit per object: the POU, DUT, GVL, interface or task itself, and each
/// method, property, accessor, action and transition inside it. A unit's parts are its declaration and its
/// implementation; everything else, such as attributes and folder paths, is metadata.
/// </summary>
public sealed class TwinCatSplitter : IFileSplitter
{
    public const string GraphicalNotice = "graphical implementation changed";
    public const string Declaration = "declaration";
    public const string Implementation = "implementation";

    private static readonly string[] _extensions = [".TcPOU", ".TcDUT", ".TcGVL", ".TcIO", ".TcTTO"];

    public bool CanSplit(string path) =>
        _extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<ReviewUnit> Split(string path, string content)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(content.TrimStart('﻿'), LoadOptions.SetLineInfo);
        }
        catch (XmlException)
        {
            // A file with merge conflict markers or a half-written save is still worth showing.
            return WholeFileSplitter.Instance.Split(path, content);
        }

        // XAE keeps each object's line mapping in a LineIds element named after it, beside the object.
        var lineIds = document.Descendants("LineIds")
            .GroupBy(element => (string?)element.Attribute("Name") ?? "", StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

        var units = new List<ReviewUnit>();
        foreach (var element in document.Root?.Elements() ?? [])
        {
            AddUnits(element, null, lineIds, units);
        }

        return units;
    }

    private static void AddUnits(
        XElement element,
        string? parentName,
        Dictionary<string, List<XElement>> lineIds,
        List<ReviewUnit> units)
    {
        var ownName = (string?)element.Attribute("Name") ?? element.Name.LocalName;
        var name = parentName is null ? ownName : $"{parentName}.{ownName}";

        units.Add(new ReviewUnit(
            element.Name.LocalName,
            name,
            (string?)element.Attribute("Id"),
            ReadParts(element),
            ReadMetadata(element),
            OwnedLines(element, lineIds.GetValueOrDefault(name) ?? [])));

        foreach (var child in element.Elements().Where(IsUnit))
        {
            AddUnits(child, name, lineIds, units);
        }
    }

    /// <summary>
    /// The lines that belong to this object and not to the objects inside it: its start and end tags, its own child
    /// elements (declaration, implementation, folders) and its LineIds.
    /// </summary>
    private static List<LineSpan> OwnedLines(XElement element, IEnumerable<XElement> lineIds)
    {
        var (startLine, endLine) = (LineOf(element), EndLine(element));
        var owned = element.Elements().Where(child => !IsUnit(child) && child.Name != "LineIds").Concat(lineIds);
        return [new LineSpan(startLine, startLine), new LineSpan(endLine, endLine), .. owned.Select(SpanOf)];
    }

    private static LineSpan SpanOf(XElement element) => new(LineOf(element), EndLine(element));

    // XAE writes an element's end tag on its own line after its last child, and a text element on the lines of its text.
    private static int EndLine(XElement element) => element.Elements().LastOrDefault() is { } last
        ? EndLine(last) + 1
        : LineOf(element) + element.Value.Count(character => character == '\n');

    private static int LineOf(XObject node) => ((IXmlLineInfo)node).LineNumber;

    private static bool IsUnit(XElement element) =>
        element.Attribute("Name") is not null
        && (element.Element("Declaration") is not null || element.Element("Implementation") is not null);

    private static List<UnitPart> ReadParts(XElement element)
    {
        var parts = new List<UnitPart>();

        var declaration = element.Element("Declaration");
        if (declaration is not null)
        {
            parts.Add(new UnitPart(Declaration, declaration.Value, FirstLine: TextLine(declaration)));
        }

        var implementation = element.Element("Implementation");
        if (implementation is not null)
        {
            var structuredText = implementation.Element("ST");
            parts.Add(structuredText is not null
                ? new UnitPart(Implementation, structuredText.Value, FirstLine: TextLine(structuredText))
                : new UnitPart(Implementation, implementation.ToString(), GraphicalNotice, LineOf(implementation)));
        }

        return parts;
    }

    // The text of a code element, usually one CDATA section, starts where that section starts.
    private static int TextLine(XElement element) => element.FirstNode is { } text ? LineOf(text) : LineOf(element);

    private static Dictionary<string, string> ReadMetadata(XElement element)
    {
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var attribute in element.Attributes())
        {
            var attributeName = attribute.Name.LocalName;
            if (attributeName is not ("Name" or "Id"))
            {
                metadata[attributeName] = attribute.Value;
            }
        }

        var folders = new List<string>();
        foreach (var child in element.Elements())
        {
            var childName = child.Name.LocalName;
            if (childName is "Declaration" or "Implementation" or "LineIds" || IsUnit(child))
            {
                continue;
            }

            if (childName == "Folder")
            {
                AddFolderPaths(child, "", folders);
                continue;
            }

            var key = childName;
            for (var number = 2; metadata.ContainsKey(key); number++)
            {
                key = $"{childName} #{number}";
            }

            metadata[key] = child.HasElements ? child.ToString() : child.Value;
        }

        if (folders.Count > 0)
        {
            folders.Sort(StringComparer.Ordinal);
            metadata["Folders"] = string.Join('\n', folders);
        }

        return metadata;
    }

    private static void AddFolderPaths(XElement folder, string parentPath, List<string> paths)
    {
        var path = $"{parentPath}{(string?)folder.Attribute("Name")}\\";
        paths.Add(path);
        foreach (var child in folder.Elements("Folder"))
        {
            AddFolderPaths(child, path, paths);
        }
    }
}
