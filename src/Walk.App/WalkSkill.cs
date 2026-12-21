namespace Walk.App;

public enum SkillState
{
    NotInstalled,
    Installed,
    OutOfDate,
}

/// <summary>
/// The /walk skill for Claude Code, carried inside walk: it has Claude write a walkthrough of the branch's
/// changes and open it here. Installing writes it to the user's Claude Code skills, pointing at this copy of walk.
/// </summary>
public sealed class WalkSkill(string skillsFolder)
{
    private const string OpenPlaceholder = "{{open walk}}";

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "skills");

    public string FilePath => Path.Combine(skillsFolder, "walk", "SKILL.md");

    /// <summary>The skill as this copy of walk would install it.</summary>
    public string Content
    {
        get
        {
            using var stream = typeof(WalkSkill).Assembly.GetManifestResourceStream("Walk.App.Skills.walk.SKILL.md")!;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Replace(OpenPlaceholder, OpenCommand(Environment.ProcessPath!, OperatingSystem.IsWindows()), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The command that starts this copy of walk on a repository without waiting for it. On macOS, walk inside an
    /// app bundle is opened as an app, a new one each time, as an app already open would ignore the folder.
    /// </summary>
    public static string OpenCommand(string walk, bool isWindows)
    {
        if (isWindows)
        {
            return $"```powershell\nStart-Process -FilePath \"{walk}\" -ArgumentList '\"<repository folder>\"'\n```";
        }

        var bundle = walk.IndexOf(".app/", StringComparison.Ordinal) is var end and > 0 ? walk[..(end + 4)] : null;
        return bundle is null
            ? $"```bash\n\"{walk}\" \"<repository folder>\" > /dev/null 2>&1 &\n```"
            : $"```bash\nopen -n -a \"{bundle}\" --args \"<repository folder>\"\n```";
    }

    /// <summary>Out of date when the installed skill differs, such as after an update or a move of walk.</summary>
    public SkillState State => !File.Exists(FilePath)
        ? SkillState.NotInstalled
        : File.ReadAllText(FilePath) == Content ? SkillState.Installed : SkillState.OutOfDate;

    public void Install()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, Content);
    }

    /// <summary>Removes the skill file, and its folder once nothing else is in it.</summary>
    public void Remove()
    {
        File.Delete(FilePath);
        var folder = Path.GetDirectoryName(FilePath)!;
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
        {
            Directory.Delete(folder);
        }
    }
}
