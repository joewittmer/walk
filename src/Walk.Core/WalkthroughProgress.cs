using System.Text.Json;
using System.Text.Json.Serialization;

namespace Walk.Core;

/// <summary>
/// How far the reviewer got through a walkthrough: the steps read and the commits each step became, kept from one
/// session to the next.
/// </summary>
public sealed class WalkthroughProgress
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerOptions.Web) { WriteIndented = true };

    public string Walkthrough { get; set; } = "";

    public Dictionary<string, StepProgress> Steps { get; set; } = [];

    [JsonIgnore]
    public string FilePath { get; private set; } = "";

    /// <summary>The progress through the given walkthrough; opening another one starts over.</summary>
    public static WalkthroughProgress Load(string filePath, string walkthroughPath)
    {
        WalkthroughProgress? progress = null;
        try
        {
            progress = JsonSerializer.Deserialize<WalkthroughProgress>(File.ReadAllText(filePath), Options);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        progress = progress?.Walkthrough == walkthroughPath ? progress : new WalkthroughProgress { Walkthrough = walkthroughPath };
        progress.FilePath = filePath;
        return progress;
    }

    public StepProgress Of(string stepId) => Steps.GetValueOrDefault(stepId) ?? new StepProgress(false, []);

    public void MarkRead(string stepId)
    {
        Steps[stepId] = Of(stepId) with { IsRead = true };
        Save();
    }

    public void AddCommit(string stepId, string commit)
    {
        var step = Of(stepId);
        Steps[stepId] = step with { Commits = [.. step.Commits, commit] };
        Save();
    }

    // Progress that cannot be saved still holds for this session.
    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <param name="IsRead">Whether the reviewer opened the step with nothing left in it to approve.</param>
/// <param name="Commits">The short ids of the commits made while the step was shown.</param>
public sealed record StepProgress(bool IsRead, IReadOnlyList<string> Commits);
