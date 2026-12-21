namespace Walk.Core;

public enum ChangeKind
{
    Added,
    Deleted,
    Modified,
    Renamed,
}

/// <param name="OldText">The whole part before the change, with LF line endings; empty when the part is new.</param>
/// <param name="NewText">The whole part after the change, with LF line endings; empty when the part was removed.</param>
/// <param name="Notice">Set instead of hunks when the change is not shown as text, such as a formatting-only change.</param>
/// <param name="OldFirstLine">The line of the old file on which OldText starts.</param>
/// <param name="NewFirstLine">The line of the new file on which NewText starts.</param>
public sealed record PartChange(
    string Name,
    string OldText,
    string NewText,
    IReadOnlyList<DiffHunk> Hunks,
    string? Notice = null,
    int OldFirstLine = 1,
    int NewFirstLine = 1);

/// <param name="OldLines">The lines of the old file the unit owned; empty for an added unit.</param>
/// <param name="NewLines">The lines of the new file the unit owns; empty for a deleted unit.</param>
public sealed record UnitChange(
    string Kind,
    string Name,
    string? OldName,
    ChangeKind Change,
    IReadOnlyList<PartChange> Parts,
    IReadOnlyList<string> MetadataChanges,
    IReadOnlyList<LineSpan> OldLines,
    IReadOnlyList<LineSpan> NewLines);

/// <summary>A changed file. Units is empty when the file changed only outside its review units, or only moved.</summary>
/// <param name="Pieces">What can be approved and committed on its own; empty when comparing with the index.</param>
public sealed record FileChange(
    string Path,
    string? OldPath,
    ChangeKind Change,
    IReadOnlyList<UnitChange> Units,
    IReadOnlyList<ChangePiece> Pieces);
