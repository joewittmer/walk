using System.Xml;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using AvaloniaEdit.Document;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using TextMateSharp.Grammars;
using TextMateSharp.Registry;
using TextMateSharp.Themes;
using Walk.Core;
using Walk.TwinCat;

namespace Walk.App;

/// <summary>A color for part of a line: from Start, Length characters.</summary>
public sealed record CodeColor(int Start, int Length, IBrush Brush);

/// <summary>A color theme and the name walk lists it under.</summary>
public sealed record CodeTheme(string Name, ThemeName Theme);

/// <summary>
/// Syntax colors for the files the compare view shows, in the chosen theme: every common language with its TextMate
/// grammar, and Structured Text with its own grammar, in XAE's colors or the theme's.
/// </summary>
public static class CodeHighlighting
{
    public static readonly IReadOnlyList<CodeTheme> Themes =
    [
        new("Dark", ThemeName.DarkPlus),
        new("Light", ThemeName.LightPlus),
        new("Visual Studio Dark", ThemeName.VisualStudioDark),
        new("Visual Studio Light", ThemeName.VisualStudioLight),
        new("Monokai", ThemeName.Monokai),
        new("Dracula", ThemeName.Dracula),
        new("One Dark", ThemeName.OneDark),
        new("Solarized Dark", ThemeName.SolarizedDark),
        new("Solarized Light", ThemeName.SolarizedLight),
        new("High Contrast Dark", ThemeName.HighContrastDark),
        new("High Contrast Light", ThemeName.HighContrastLight),
    ];

    // The theme's colors for what the Structured Text grammar names, when XAE's colors are not used.
    private static readonly Dictionary<string, string> StructuredTextScopes = new(StringComparer.Ordinal)
    {
        ["Comment"] = "comment",
        ["String"] = "string",
        ["Number"] = "constant.numeric",
        ["Literal"] = "constant.language",
        ["Pragma"] = "meta.preprocessor",
        ["Declaration"] = "keyword",
        ["Control"] = "keyword",
        ["Operator"] = "keyword",
        ["Type"] = "storage.type",
    };

    private static readonly TwinCatSplitter TwinCat = new();
    private static readonly RegistryOptions Grammars = new(ThemeName.DarkPlus);
    private static readonly Registry Registry = new(Grammars);
    private static readonly Dictionary<string, IGrammar?> LoadedGrammars = new(StringComparer.Ordinal);
    private static readonly Dictionary<int, IBrush> Brushes = [];
    private static Theme _theme = Registry.GetTheme();
    private static bool _isXaeStructuredText = true;

    /// <summary>Structured Text, from the grammar file built into the app.</summary>
    public static IHighlightingDefinition StructuredText { get; } = LoadStructuredText();

    public static ThemeName Current { get; private set; } = ThemeName.DarkPlus;

    public static bool IsLight { get; private set; }

    public static IBrush CodeBackground { get; private set; } = Brush("#1E1E1E");

    public static IBrush CodeText { get; private set; } = Brush("#D4D4D4");

    public static IBrush LineNumbers { get; private set; } = Brush("#4682B4");

    /// <summary>
    /// Colors code in the theme from now on. XAE's dark colors for Structured Text apply only in a dark theme.
    /// Themes leave out what they keep as the editor's default, so the line numbers fall back to XAE's, or VS Code's
    /// in a light theme.
    /// </summary>
    public static void Use(ThemeName theme, bool isXaeStructuredText)
    {
        if (theme != Current)
        {
            Registry.SetTheme(Grammars.LoadTheme(theme));
            _theme = Registry.GetTheme();
            Brushes.Clear();
            Current = theme;
        }

        var editor = _theme.GetGuiColorDictionary();
        var background = ColorOf(editor.TryGetValue("editor.background", out var value) ? value : "#1E1E1E");
        IsLight = (0.299 * background.R) + (0.587 * background.G) + (0.114 * background.B) > 128;
        CodeBackground = new ImmutableSolidColorBrush(background);
        CodeText = Brush(editor.TryGetValue("editor.foreground", out value) ? value : IsLight ? "#000000" : "#D4D4D4");
        LineNumbers = Brush(editor.TryGetValue("editorLineNumber.foreground", out value) ? value : IsLight ? "#237893" : "#4682B4");
        _isXaeStructuredText = isXaeStructuredText && !IsLight;
    }

    /// <summary>
    /// The colors of one side of a file, by its line number, or null where its language is not known.
    /// Each part is colored whole, as an editor colors the file, so a line takes its color from the code around it.
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<CodeColor>>? ColorsOf(FileChange file, bool oldSide)
    {
        if (ColorerOf(file) is not { } colorLines)
        {
            return null;
        }

        var colors = new Dictionary<int, IReadOnlyList<CodeColor>>();
        foreach (var part in file.Units.SelectMany(unit => unit.Parts))
        {
            var (text, firstLine) = oldSide ? (part.OldText, part.OldFirstLine) : (part.NewText, part.NewFirstLine);
            var lineColors = colorLines(text.Split('\n'));
            for (var i = 0; i < lineColors.Count; i++)
            {
                colors[firstLine + i] = lineColors[i];
            }
        }

        return colors;
    }

    /// <summary>The colors of each line of a part's text, or null where its language is not known.</summary>
    public static IReadOnlyList<IReadOnlyList<CodeColor>>? ColorsOf(string path, bool isWholeFile, string text) =>
        ColorerOf(path, isWholeFile)?.Invoke(text.Split('\n'));

    private static Func<IReadOnlyList<string>, IReadOnlyList<IReadOnlyList<CodeColor>>>? ColorerOf(FileChange file) =>
        ColorerOf(file.Path, file.Units is [{ Name: WholeFileSplitter.UnitName }]);

    private static Func<IReadOnlyList<string>, IReadOnlyList<IReadOnlyList<CodeColor>>>? ColorerOf(string path, bool isWholeFile)
    {
        if (TwinCat.CanSplit(path))
        {
            // A TwinCAT file that could not be split is shown as its XML.
            return isWholeFile ? ColorerOf(GrammarOf(".xml")) : ColorStructuredText;
        }

        return ColorerOf(GrammarOf(Path.GetExtension(path)));
    }

    private static Func<IReadOnlyList<string>, IReadOnlyList<IReadOnlyList<CodeColor>>>? ColorerOf(IGrammar? grammar) =>
        grammar is null ? null : lines => ColorWith(grammar, lines);

    private static IGrammar? GrammarOf(string extension)
    {
        if (!LoadedGrammars.TryGetValue(extension, out var grammar))
        {
            var language = Grammars.GetLanguageByExtension(extension.ToLowerInvariant());
            grammar = language is null ? null : Registry.LoadGrammar(Grammars.GetScopeByLanguageId(language.Id));
            LoadedGrammars[extension] = grammar;
        }

        return grammar;
    }

    private static IReadOnlyList<IReadOnlyList<CodeColor>> ColorWith(IGrammar grammar, IReadOnlyList<string> lines)
    {
        var colors = new List<IReadOnlyList<CodeColor>>(lines.Count);
        IStateStack? state = null;
        foreach (var line in lines)
        {
            var result = grammar.TokenizeLine(line, state, TimeSpan.FromSeconds(1));
            state = result.RuleStack;
            colors.Add(result.Tokens
                .Select(token => (token, Foreground: _theme.Match(token.Scopes).Select(rule => rule.foreground).FirstOrDefault(id => id > 0)))
                .Where(match => match.Foreground > 0 && match.token.StartIndex < line.Length)
                .Select(match => new CodeColor(
                    match.token.StartIndex,
                    Math.Min(match.token.EndIndex, line.Length) - match.token.StartIndex,
                    BrushOf(match.Foreground)))
                .ToList());
        }

        return colors;
    }

    private static IBrush BrushOf(int themeColor)
    {
        if (!Brushes.TryGetValue(themeColor, out var brush))
        {
            brush = Brush(_theme.GetColor(themeColor));
            Brushes[themeColor] = brush;
        }

        return brush;
    }

    private static IBrush Brush(string color) => new ImmutableSolidColorBrush(ColorOf(color));

    // Themes write a color with its alpha last, as #RRGGBBAA, where Avalonia reads it first.
    private static Color ColorOf(string color) =>
        color.Length == 9 ? Color.Parse($"#{color[7..]}{color[1..7]}") : Color.Parse(color);

    private static IBrush? StructuredTextBrush(HighlightingColor color)
    {
        if (_isXaeStructuredText)
        {
            return color.Foreground?.GetBrush(null);
        }

        var foreground = color.Name is { } name && StructuredTextScopes.TryGetValue(name, out var scope)
            ? _theme.Match([scope]).Select(rule => rule.foreground).FirstOrDefault(id => id > 0)
            : 0;
        return foreground > 0 ? BrushOf(foreground) : null;
    }

    private static IReadOnlyList<IReadOnlyList<CodeColor>> ColorStructuredText(IReadOnlyList<string> lines)
    {
        var document = new TextDocument(string.Join('\n', lines));
        var highlighter = new DocumentHighlighter(document, StructuredText);
        return Enumerable.Range(1, lines.Count)
            .Select(number =>
            {
                var line = highlighter.HighlightLine(number);
                return (IReadOnlyList<CodeColor>)line.Sections
                    .Select(section => (section, Brush: section.Color is null ? null : StructuredTextBrush(section.Color)))
                    .Where(match => match.Brush is not null)
                    .Select(match => new CodeColor(match.section.Offset - line.DocumentLine.Offset, match.section.Length, match.Brush!))
                    .ToList();
            })
            .ToList();
    }

    private static IHighlightingDefinition LoadStructuredText()
    {
        using var stream = typeof(CodeHighlighting).Assembly.GetManifestResourceStream("Walk.App.StructuredText.xshd")!;
        using var reader = XmlReader.Create(stream);
        return HighlightingLoader.Load(HighlightingLoader.LoadXshd(reader), HighlightingManager.Instance);
    }
}
