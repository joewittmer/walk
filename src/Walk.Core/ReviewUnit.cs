namespace Walk.Core;

/// <summary>A named piece of a review unit, such as a method's declaration or its body.</summary>
/// <param name="OpaqueNotice">When set, a change to this part is reported with this notice instead of a text diff.</param>
/// <param name="FirstLine">The line of the file on which the part's text starts.</param>
/// <param name="Source">Where the text is written in the file's content, or null when it can't be edited there.</param>
public sealed record UnitPart(string Name, string Text, string? OpaqueNotice = null, int FirstLine = 1, Range? Source = null);

/// <summary>
/// The smallest thing a reviewer looks at on its own: a POU, a method, a property accessor, or a whole file.
/// Metadata holds what is not code, such as attributes and folder paths, compared only for equality.
/// Lines are the lines of the file the unit owns, so a change on them belongs to the unit.
/// </summary>
public sealed record ReviewUnit(
    string Kind,
    string Name,
    string? Id,
    IReadOnlyList<UnitPart> Parts,
    IReadOnlyDictionary<string, string> Metadata,
    IReadOnlyList<LineSpan> Lines);
