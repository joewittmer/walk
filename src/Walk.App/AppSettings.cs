using System.Text.Json;
using System.Text.Json.Serialization;
using TextMateSharp.Grammars;

namespace Walk.App;

public enum DiffLayout
{
    SideBySide,
    Unified,
}

/// <summary>The reviewer's choices, kept in %APPDATA%\walk\settings.json and saved as soon as one changes.</summary>
public sealed class AppSettings
{
    /// <summary>Points the tests, or a second copy of walk, at a settings file of their own.</summary>
    public const string PathVariable = "WALK_SETTINGS";

    public const double DefaultCodeFontSize = 13;

    public const double DefaultTextFontSize = 13;

    public const int DefaultContextLines = 10;

    /// <summary>The claude executable to use, when it is not found on its own.</summary>
    public string? ClaudePath { get; set; }

    /// <summary>The model the chat asks for, such as sonnet or opus; null uses Claude Code's own default.</summary>
    public string? Model { get; set; }

    public bool IgnoreWhitespace { get; set; }

    /// <summary>The color theme of the code and, from the next start, of the window.</summary>
    public ThemeName Theme { get; set; } = ThemeName.DarkPlus;

    /// <summary>Whether Structured Text keeps XAE's colors in a dark theme instead of taking the theme's.</summary>
    public bool IsXaeStructuredText { get; set; } = true;

    public DiffLayout Layout { get; set; }

    /// <summary>Unchanged lines shown around each change; int.MaxValue shows them all.</summary>
    public int ContextLines { get; set; } = DefaultContextLines;

    public double CodeFontSize { get; set; } = DefaultCodeFontSize;

    /// <summary>The size of the step explanation and the chat, questions and answers alike.</summary>
    public double TextFontSize { get; set; } = DefaultTextFontSize;

    /// <summary>Whether the step explanation is folded down to its title, leaving the room to the chat.</summary>
    public bool IsExplanationCollapsed { get; set; }

    /// <summary>Whether the setup window shows at start while the Claude CLI or the /walk skill is missing.</summary>
    public bool ShowSetupAtStart { get; set; } = true;

    [JsonIgnore]
    public string FilePath { get; private set; } = "";

    public static string DefaultPath => Environment.GetEnvironmentVariable(PathVariable) is { Length: > 0 } path
        ? path
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "walk", "settings.json");

    /// <summary>Reads the settings; a missing or unreadable file gives the defaults.</summary>
    public static AppSettings Load(string path)
    {
        AppSettings? settings = null;
        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options);
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        settings ??= new AppSettings();
        settings.FilePath = path;
        return settings;
    }

    /// <summary>Writes the settings. If that fails, the choices still apply until walk closes.</summary>
    public void Save()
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

    private static readonly JsonSerializerOptions Options = new(JsonSerializerOptions.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };
}
