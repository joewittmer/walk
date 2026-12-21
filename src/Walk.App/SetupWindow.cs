using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Walk.Core;

namespace Walk.App;

/// <summary>
/// Gets walk ready to teach: the Claude CLI, installed and signed in, for the chat, and the /walk skill, so Claude
/// Code can write a walkthrough and open it here. It shows in front of walk at start while either is missing.
/// </summary>
public sealed class SetupWindow : Window
{
    private readonly AppSettings _settings;
    private readonly WalkSkill _skill;
    private readonly Ellipse _claudeDot = Dot();
    private readonly TextBlock _claudeState = State();
    private readonly Button _claudeAction = new() { Classes = { "accent" }, Padding = new Thickness(14, 6) };
    private readonly Button _claudeCheck = new() { Content = "Check again", Padding = new Thickness(14, 6) };
    private readonly Ellipse _skillDot = Dot();
    private readonly TextBlock _skillState = State();
    private readonly Button _skillInstall = new() { Classes = { "accent" }, Padding = new Thickness(14, 6) };
    private readonly Button _skillRemove = new() { Content = "Remove", Padding = new Thickness(14, 6) };
    private readonly CheckBox _showAtStart = new() { Content = "Show this at start until everything is set up" };
    private readonly Button _done = new() { Padding = new Thickness(18, 6), HorizontalAlignment = HorizontalAlignment.Right };
    private readonly ThemeChoice _theme;
    private ClaudeReadiness? _readiness;

    public SetupWindow(AppSettings settings, WalkSkill skill)
    {
        _settings = settings;
        _skill = skill;
        Title = "Set up walk";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = AppTheme.Font;
        Background = new ImmutableSolidColorBrush(AppTheme.Window);
        _showAtStart.IsChecked = settings.ShowSetupAtStart;
        _theme = new ThemeChoice(settings, () => { });
        _theme.Themes.HorizontalAlignment = HorizontalAlignment.Left;

        var footer = new DockPanel();
        DockPanel.SetDock(_done, Dock.Right);
        footer.Children.Add(_done);
        footer.Children.Add(_showAtStart);
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = "Set up walk", FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = AppTheme.Text },
                SettingsWindow.Card(
                    "1. Claude CLI",
                    "The chat runs the Claude CLI to teach you the code and answer your questions about it. It uses your Claude subscription or Anthropic Console account.",
                    Status(_claudeDot, _claudeState),
                    SettingsWindow.Buttons(_claudeAction, _claudeCheck)),
                SettingsWindow.Card(
                    "2. /walk skill",
                    "Type /walk in Claude Code and it writes a walkthrough of a repository's uncommitted changes, then opens it here.",
                    Status(_skillDot, _skillState),
                    SettingsWindow.Buttons(_skillInstall, _skillRemove)),
                SettingsWindow.Card(
                    "3. Theme",
                    "The colors of the code and of walk. You can change it later in Settings.",
                    _theme.Themes,
                    _theme.Restart),
                footer,
            },
        };

        _claudeAction.Click += async (_, _) => await RunClaudeActionAsync();
        _claudeCheck.Click += async (_, _) => await CheckClaudeAsync();
        _skillInstall.Click += (_, _) => UseSkill(_skill.Install);
        _skillRemove.Click += (_, _) => UseSkill(_skill.Remove);
        _showAtStart.IsCheckedChanged += (_, _) =>
        {
            _settings.ShowSetupAtStart = _showAtStart.IsChecked == true;
            _settings.Save();
        };
        _done.Click += (_, _) => Close();

        ShowSkill();
        Opened += async (_, _) => await CheckClaudeAsync();
    }

    public Button ClaudeAction => _claudeAction;

    public Button SkillInstall => _skillInstall;

    public Button SkillRemove => _skillRemove;

    public Button Done => _done;

    private bool IsReady => _readiness == ClaudeReadiness.Ready && _skill.State == SkillState.Installed;

    /// <summary>Whether anything is left to set up, so the window is worth showing at start.</summary>
    public static async Task<bool> IsNeededAsync(AppSettings settings, WalkSkill skill) =>
        settings.ShowSetupAtStart
        && (skill.State != SkillState.Installed || await ClaudeCli.CheckAsync(settings.ClaudePath) != ClaudeReadiness.Ready);

    public async Task CheckClaudeAsync()
    {
        _claudeCheck.IsEnabled = false;
        _readiness = await ClaudeCli.CheckAsync(_settings.ClaudePath);
        _claudeCheck.IsEnabled = true;
        (_claudeState.Text, _claudeDot.Fill, _claudeAction.Content) = _readiness switch
        {
            ClaudeReadiness.Ready => ("Installed and signed in", DiffColors.ApprovedEdge, "Sign out"),
            ClaudeReadiness.SignedOut => ("Installed. Sign in once in your browser.", DiffColors.PartlyApproved, "Sign in"),
            _ => ("Not installed", AppTheme.Muted, "Install Claude CLI"),
        };
        _claudeAction.Classes.Set("accent", _readiness != ClaudeReadiness.Ready);
        if (_readiness != ClaudeReadiness.NotInstalled && ClaudeCli.AddToUserPath())
        {
            _claudeState.Text += ". Added it to your PATH, for terminals opened from now on.";
        }

        ShowDone();
    }

    // Installing and signing in happen in a window of their own; signing out is quick and quiet.
    private async Task RunClaudeActionAsync()
    {
        var isInstalling = _readiness == ClaudeReadiness.NotInstalled;
        _claudeAction.IsEnabled = false;
        try
        {
            if (_readiness == ClaudeReadiness.NotInstalled)
            {
                _claudeState.Text = $"Installing in the {ClaudeCli.Terminal} window. The download takes a few minutes; press Enter there once it says it's done.";
                await ClaudeCli.InstallAsync();
            }
            else if (ClaudeCli.Find(_settings.ClaudePath) is { } executable)
            {
                if (_readiness == ClaudeReadiness.Ready)
                {
                    await ClaudeCli.SignOutAsync(executable);
                }
                else
                {
                    _claudeState.Text = "Finish signing in in your browser.";
                    await ClaudeCli.SignInAsync(executable);
                }
            }
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _claudeState.Text = $"Couldn't start it: {exception.Message}. Run {ClaudeCli.InstallCommand} in {ClaudeCli.Terminal}, then claude, and check again.";
            return;
        }
        finally
        {
            _claudeAction.IsEnabled = true;
        }

        await CheckClaudeAsync();

        // Once it is installed, signing in is all that is left, so it starts on its own.
        if (isInstalling && _readiness == ClaudeReadiness.SignedOut)
        {
            await RunClaudeActionAsync();
        }
    }

    private void UseSkill(Action change)
    {
        try
        {
            change();
            ShowSkill();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _skillState.Text = exception.Message;
        }
    }

    private void ShowSkill()
    {
        var state = _skill.State;
        (_skillState.Text, _skillDot.Fill, _skillInstall.Content) = state switch
        {
            SkillState.Installed => ($"Installed in {_skill.FilePath}", DiffColors.ApprovedEdge, "Reinstall"),
            SkillState.OutOfDate => ("Installed, but older than this walk", DiffColors.PartlyApproved, "Update"),
            _ => ("Not installed", AppTheme.Muted, "Install /walk"),
        };
        _skillInstall.IsVisible = state != SkillState.Installed;
        _skillRemove.IsVisible = state != SkillState.NotInstalled;
        ShowDone();
    }

    // Once everything is set up, closing is the next step; until then it only puts the rest off.
    private void ShowDone()
    {
        _done.Content = IsReady ? "Done" : "Later";
        _done.Classes.Set("accent", IsReady);
    }

    private static Ellipse Dot() => new() { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };

    private static TextBlock State() => new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };

    private static DockPanel Status(Ellipse dot, TextBlock state)
    {
        var panel = new DockPanel();
        dot.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(dot, Dock.Left);
        panel.Children.Add(dot);
        panel.Children.Add(state);
        return panel;
    }
}
