namespace Walk.Core;

/// <summary>
/// Pairs the units of two versions of a file by name, then by id to catch renames, and diffs each pair.
/// Order is ignored, so a unit that only moved within the file is not a change.
/// </summary>
public static class UnitComparer
{
    public const string FormattingOnlyNotice = "formatting only";

    public static IReadOnlyList<UnitChange> Compare(IReadOnlyList<ReviewUnit> before, IReadOnlyList<ReviewUnit> after)
    {
        var unmatchedBefore = before.ToDictionary(unit => unit.Name, StringComparer.Ordinal);
        var pairs = new List<(ReviewUnit? Before, ReviewUnit After)>();

        foreach (var unit in after)
        {
            pairs.Add((unmatchedBefore.Remove(unit.Name, out var match) ? match : null, unit));
        }

        for (var index = 0; index < pairs.Count; index++)
        {
            var (match, unit) = pairs[index];
            if (match is not null || unit.Id is null)
            {
                continue;
            }

            var renamed = unmatchedBefore.Values.FirstOrDefault(
                candidate => string.Equals(candidate.Id, unit.Id, StringComparison.OrdinalIgnoreCase));
            if (renamed is not null)
            {
                unmatchedBefore.Remove(renamed.Name);
                pairs[index] = (renamed, unit);
            }
        }

        var changes = new List<UnitChange>();
        foreach (var (match, unit) in pairs)
        {
            var change = match is null ? Added(unit) : Changed(match, unit);
            if (change is not null)
            {
                changes.Add(change);
            }
        }

        changes.AddRange(before.Where(unit => unmatchedBefore.ContainsKey(unit.Name)).Select(Deleted));
        return changes;
    }

    private static UnitChange Added(ReviewUnit unit) => new(
        unit.Kind, unit.Name, null, ChangeKind.Added, ComparePartsWithNothing(unit, isAdded: true), [], [], unit.Lines);

    private static UnitChange Deleted(ReviewUnit unit) => new(
        unit.Kind, unit.Name, null, ChangeKind.Deleted, ComparePartsWithNothing(unit, isAdded: false), [], unit.Lines, []);

    private static UnitChange? Changed(ReviewUnit before, ReviewUnit after)
    {
        var isRenamed = !string.Equals(before.Name, after.Name, StringComparison.Ordinal);
        var parts = CompareParts(before, after);
        var metadataChanges = CompareMetadata(before.Metadata, after.Metadata);

        if (!isRenamed && parts.Count == 0 && metadataChanges.Count == 0)
        {
            return null;
        }

        return new UnitChange(
            after.Kind,
            after.Name,
            isRenamed ? before.Name : null,
            isRenamed ? ChangeKind.Renamed : ChangeKind.Modified,
            parts,
            metadataChanges,
            before.Lines,
            after.Lines);
    }

    private static List<PartChange> ComparePartsWithNothing(ReviewUnit unit, bool isAdded)
    {
        return unit.Parts
            .Where(part => part.Text.Length > 0)
            .Select(part =>
            {
                var text = Normalize(part.Text);
                var (oldText, newText) = isAdded ? ("", text) : (text, "");
                return new PartChange(
                    part.Name,
                    oldText,
                    newText,
                    part.OpaqueNotice is null ? TextDiff.Compute(oldText, newText) : [],
                    part.OpaqueNotice,
                    part.FirstLine,
                    part.FirstLine);
            })
            .Where(change => change.Notice is not null || change.Hunks.Count > 0)
            .ToList();
    }

    private static List<PartChange> CompareParts(ReviewUnit before, ReviewUnit after)
    {
        var partNames = before.Parts.Select(part => part.Name)
            .Concat(after.Parts.Select(part => part.Name))
            .Distinct(StringComparer.Ordinal);

        var changes = new List<PartChange>();
        foreach (var name in partNames)
        {
            var oldPart = before.Parts.FirstOrDefault(part => string.Equals(part.Name, name, StringComparison.Ordinal));
            var newPart = after.Parts.FirstOrDefault(part => string.Equals(part.Name, name, StringComparison.Ordinal));
            var oldText = Normalize(oldPart?.Text);
            var newText = Normalize(newPart?.Text);

            if (string.Equals(oldText, newText, StringComparison.Ordinal))
            {
                continue;
            }

            var opaqueNotice = newPart?.OpaqueNotice ?? oldPart?.OpaqueNotice;
            var (oldFirstLine, newFirstLine) = (oldPart?.FirstLine ?? 1, newPart?.FirstLine ?? 1);
            if (opaqueNotice is not null)
            {
                changes.Add(new PartChange(name, oldText, newText, [], opaqueNotice, oldFirstLine, newFirstLine));
            }
            else if (TextDiff.DiffersOnlyInWhitespace(oldText, newText))
            {
                changes.Add(new PartChange(name, oldText, newText, [], FormattingOnlyNotice, oldFirstLine, newFirstLine));
            }
            else
            {
                changes.Add(new PartChange(
                    name, oldText, newText, TextDiff.Compute(oldText, newText), null, oldFirstLine, newFirstLine));
            }
        }

        return changes;
    }

    private static string Normalize(string? text) => (text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal);

    private static List<string> CompareMetadata(
        IReadOnlyDictionary<string, string> before,
        IReadOnlyDictionary<string, string> after)
    {
        var keys = before.Keys.Concat(after.Keys).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        var changes = new List<string>();

        foreach (var key in keys)
        {
            before.TryGetValue(key, out var oldValue);
            after.TryGetValue(key, out var newValue);
            if (string.Equals(oldValue, newValue, StringComparison.Ordinal))
            {
                continue;
            }

            changes.Add(DescribeMetadataChange(key, oldValue, newValue));
        }

        return changes;
    }

    private static string DescribeMetadataChange(string key, string? oldValue, string? newValue)
    {
        if (oldValue is null)
        {
            return $"{key} added: {Quote(newValue!)}";
        }

        if (newValue is null)
        {
            return $"{key} removed: {Quote(oldValue)}";
        }

        if (!oldValue.Contains('\n') && !newValue.Contains('\n'))
        {
            return $"{key}: {Quote(oldValue)} -> {Quote(newValue)}";
        }

        var oldLines = TextDiff.SplitLines(oldValue);
        var newLines = TextDiff.SplitLines(newValue);
        var removed = oldLines.Except(newLines, StringComparer.Ordinal).Select(line => "-" + line.Trim());
        var added = newLines.Except(oldLines, StringComparer.Ordinal).Select(line => "+" + line.Trim());
        var lineChanges = string.Join(", ", removed.Concat(added));
        return lineChanges.Length == 0 ? $"{key} reordered" : $"{key}: {lineChanges}";
    }

    private static string Quote(string value) => value.Contains('\n') ? "(multi-line)" : $"\"{value}\"";
}
