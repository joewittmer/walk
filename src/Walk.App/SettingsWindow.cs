using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform.Storage;
using Walk.Core;

namespace Walk.App;

/// <summary>
/// The model and Claude CLI the chat uses, and how diffs are shown, with the way back to setup. Every change is saved
/// at once and announced through Changed, so the main window follows along.
/// </summary>
public sealed class SettingsWindow : Window
{
    private static readonly (string Name, string? Model)[] Models =
        [("Claude Code's default", null), ("Opus", "opus"), ("Sonnet", "sonnet"), ("Haiku", "haiku")];

    private static readonly string[] LayoutNames = ["Side by side", "Unified"];

    private readonly AppSettings _settings;
    private readonly WalkSkill _skill;
    private readonly Button _setup = new() { Content = "Set up Claude CLI and /walk…", Padding = new Thickness(14, 6) };
    private readonly ComboBox _model = new() { ItemsSource = Models.Select(model => model.Name).ToList(), MinWidth = 200 };
    private readonly TextBox _claudePath = new();
    private readonly Button _browse = new() { Content = "Browse…" };
    private readonly ComboBox _layout = new() { ItemsSource = LayoutNames, MinWidth = 200 };
    private readonly CheckBox _ignoreWhitespace = new() { Content = "Ignore whitespace" };
    private readonly ComboBox _context = new() { ItemsSource = CompareRows.ContextChoices.Select(choice => choice.Name).ToList(), MinWidth = 200 };
    private readonly NumericUpDown _fontSize = new() { Minimum = 9, Maximum = 24, Increment = 1, FormatString = "0", Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly NumericUpDown _textSize = new() { Minimum = 9, Maximum = 24, Increment = 1, FormatString = "0", Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ThemeChoice _theme;
    private readonly CheckBox _xaeStructuredText = new() { Content = "Structured Text in XAE's colors, in a dark theme" };

    public SettingsWindow(AppSettings settings, WalkSkill skill)
    {
        _settings = settings;
        _skill = skill;
        Title = "Settings";
        Width = 600;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = AppTheme.Font;
        Background = new ImmutableSolidColorBrush(AppTheme.Window);

        _model.SelectedIndex = Math.Max(0, Array.FindIndex(Models, model => model.Model == settings.Model));
        _claudePath.Text = settings.ClaudePath;

        // Left empty, the CLI is looked for on its own; the hint says where it was found.
        _claudePath.PlaceholderText = ClaudeCli.Find() is { } found ? $"Found at {found}" : "Not found; use Set up to install it";
        ToolTip.SetTip(_claudePath, _claudePath.PlaceholderText);
        _layout.SelectedIndex = (int)settings.Layout;
        _ignoreWhitespace.IsChecked = settings.IgnoreWhitespace;
        _context.SelectedIndex = Math.Max(0, Array.FindIndex(CompareRows.ContextChoices, choice => choice.Lines >= settings.ContextLines));
        _fontSize.Value = (decimal)settings.CodeFontSize;
        _textSize.Value = (decimal)settings.TextFontSize;
        _theme = new ThemeChoice(settings, () => Changed?.Invoke(this, EventArgs.Empty));
        _xaeStructuredText.IsChecked = settings.IsXaeStructuredText;
        _theme.Restart.Margin = new Thickness(130, 0, 0, 0);

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 14,
            Children =
            {
                Card("Claude", "The chat runs the Claude CLI with your Claude subscription or Anthropic Console account.",
                    Row("Setup", _setup),
                    Row("Model", _model),
                    Row("Claude CLI", WithButton(_claudePath, _browse))),
                Card("Appearance", null,
                    Row("Theme", _theme.Themes),
                    Row("", _xaeStructuredText),
                    _theme.Restart),
                Card("Review", null,
                    Row("Diff", _layout),
                    Row("Lines of context", _context),
                    Row("", _ignoreWhitespace),
                    Row("Code font size", _fontSize),
                    Row("Explanation and chat font size", _textSize)),
            },
        };

        _setup.Click += async (_, _) =>
        {
            await new SetupWindow(_settings, _skill).ShowDialog(this);
            _theme.Themes.SelectedIndex = Math.Max(0, CodeHighlighting.Themes.ToList().FindIndex(theme => theme.Theme == _settings.Theme));
        };
        _xaeStructuredText.IsCheckedChanged += (_, _) => Change(() => _settings.IsXaeStructuredText = _xaeStructuredText.IsChecked == true);
        _browse.Click += async (_, _) => await BrowseForClaudeAsync();
        _model.SelectionChanged += (_, _) => Change(() => _settings.Model = Models[Math.Max(0, _model.SelectedIndex)].Model);
        _claudePath.TextChanged += (_, _) => Change(() => _settings.ClaudePath = string.IsNullOrWhiteSpace(_claudePath.Text) ? null : _claudePath.Text.Trim());
        _layout.SelectionChanged += (_, _) => Change(() => _settings.Layout = (DiffLayout)Math.Max(0, _layout.SelectedIndex));
        _context.SelectionChanged += (_, _) => Change(() => _settings.ContextLines = CompareRows.ContextChoices[Math.Max(0, _context.SelectedIndex)].Lines);
        _ignoreWhitespace.IsCheckedChanged += (_, _) => Change(() => _settings.IgnoreWhitespace = _ignoreWhitespace.IsChecked == true);
        _fontSize.ValueChanged += (_, _) => Change(() => _settings.CodeFontSize = (double)(_fontSize.Value ?? (decimal)AppSettings.DefaultCodeFontSize));
        _textSize.ValueChanged += (_, _) => Change(() => _settings.TextFontSize = (double)(_textSize.Value ?? (decimal)AppSettings.DefaultTextFontSize));
    }

    /// <summary>Raised after a setting changed and was saved.</summary>
    public event EventHandler? Changed;

    public ComboBox Model => _model;

    public ComboBox Layout => _layout;

    public NumericUpDown CodeFontSize => _fontSize;

    public NumericUpDown TextFontSize => _textSize;

    public CheckBox IgnoreWhitespace => _ignoreWhitespace;

    public ComboBox Themes => _theme.Themes;

    public ComboBox ContextLines => _context;

    /// <summary>A gear, for the button that opens these settings.</summary>
    public static Geometry GearIcon()
    {
        const int Teeth = 8;
        const double Center = 8;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.SetFillRule(FillRule.EvenOdd);

            // Each tooth is the middle two of four points around the rim; the other two sit on the root circle.
            for (var corner = 0; corner < Teeth * 4; corner++)
            {
                var angle = (corner - 0.5) * Math.PI * 2 / (Teeth * 4);
                var radius = corner % 4 is 1 or 2 ? 8.0 : 6.2;
                var point = new Point(Center + radius * Math.Cos(angle), Center + radius * Math.Sin(angle));
                if (corner == 0)
                {
                    context.BeginFigure(point, isFilled: true);
                }
                else
                {
                    context.LineTo(point);
                }
            }

            context.EndFigure(isClosed: true);
            context.BeginFigure(new Point(Center + 2.6, Center), isFilled: true);
            context.ArcTo(new Point(Center - 2.6, Center), new Size(2.6, 2.6), 0, false, SweepDirection.Clockwise);
            context.ArcTo(new Point(Center + 2.6, Center), new Size(2.6, 2.6), 0, false, SweepDirection.Clockwise);
            context.EndFigure(isClosed: true);
        }

        return geometry;
    }

    private async Task BrowseForClaudeAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose the Claude CLI",
            FileTypeFilter = [new FilePickerFileType("claude") { Patterns = ["claude.exe", "claude.cmd", "claude"] }],
        });
        if (files is [var file] && file.TryGetLocalPath() is { } path)
        {
            _claudePath.Text = path;
        }
    }

    private void Change(Action change)
    {
        change();
        _settings.Save();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal static Border Card(string title, string? description, params Control[] rows)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = AppTheme.Text });
        if (description is not null)
        {
            panel.Children.Add(new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, Foreground = AppTheme.Muted });
        }

        panel.Children.AddRange(rows);
        return new Border
        {
            Child = panel,
            Background = AppTheme.SurfaceBrush,
            BorderBrush = AppTheme.Edge,
            BorderThickness = new Thickness(1),
            CornerRadius = AppTheme.CardCorners,
            Padding = new Thickness(16, 14),
        };
    }

    private static Grid Row(string label, Control control)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("130,*") };
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = AppTheme.Muted });
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        return row;
    }

    internal static StackPanel Buttons(params Button[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.AddRange(buttons);
        return panel;
    }

    private static DockPanel WithButton(Control control, Button button)
    {
        var panel = new DockPanel();
        button.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(button, Dock.Right);
        panel.Children.Add(button);
        panel.Children.Add(control);
        return panel;
    }
}
