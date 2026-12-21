using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;

namespace Walk.App;

internal static class Program
{
    /// <summary>The key of shortcuts such as open and save: Ctrl on Windows, Cmd on macOS.</summary>
    public static readonly KeyModifiers CommandKey = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    [STAThread]
    public static int Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<WalkApp>().UsePlatformDetect();
}

public sealed class WalkApp : Application
{
    public override void Initialize()
    {
        // macOS names the app's menu after it.
        Name = "walk";

        // The window's colors are read once, so the theme is in place before anything reads them.
        var settings = AppSettings.Load(AppSettings.DefaultPath);
        CodeHighlighting.Use(settings.Theme, settings.IsXaeStructuredText);
        RequestedThemeVariant = AppTheme.Variant;
        Styles.Add(AppTheme.Theme());
        AppTheme.AddResources(Resources);
        Styles.Add(AppTheme.Styles());
        Styles.Add(new StyleInclude(new Uri("avares://walk/"))
        {
            Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml"),
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var request = CompareRequest.Parse(desktop.Args ?? [], out var error);
            var window = new MainWindow(request, error);
            window.Opened += async (_, _) => await window.ShowSetupIfNeededAsync(new WalkSkill(WalkSkill.DefaultFolder));
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
