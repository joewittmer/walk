using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;

namespace Walk.App;

/// <summary>
/// The theme drop-down, for setup and the settings. The code takes a new theme at once; the window turns light or dark
/// only when walk starts again, so a restart button shows until it does.
/// </summary>
internal sealed class ThemeChoice
{
    private readonly AppSettings _settings;
    private readonly Action _changed;

    public ThemeChoice(AppSettings settings, Action changed)
    {
        _settings = settings;
        _changed = changed;
        Themes.SelectedIndex = Math.Max(0, CodeHighlighting.Themes.ToList().FindIndex(theme => theme.Theme == settings.Theme));
        Themes.SelectionChanged += (_, _) => Choose();
        var restart = new Button { Content = "Restart walk", Padding = new Thickness(14, 6) };
        restart.Click += (_, _) => RestartWalk();
        DockPanel.SetDock(restart, Dock.Right);
        Restart.Children.Add(restart);
        Restart.Children.Add(new TextBlock
        {
            Text = "The window turns light or dark when walk restarts.",
            Foreground = AppTheme.Muted,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        });
        ShowRestart();
    }

    public ComboBox Themes { get; } = new() { ItemsSource = CodeHighlighting.Themes.Select(theme => theme.Name).ToList(), MinWidth = 200 };

    public DockPanel Restart { get; } = new();

    private void Choose()
    {
        _settings.Theme = CodeHighlighting.Themes[Math.Max(0, Themes.SelectedIndex)].Theme;
        _settings.Save();
        CodeHighlighting.Use(_settings.Theme, _settings.IsXaeStructuredText);
        ShowRestart();
        _changed();
    }

    private void ShowRestart() => Restart.IsVisible = CodeHighlighting.IsLight != AppTheme.IsLight;

    private static void RestartWalk()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!);
        foreach (var argument in Environment.GetCommandLineArgs().Skip(1))
        {
            start.ArgumentList.Add(argument);
        }

        Process.Start(start);
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }
}
