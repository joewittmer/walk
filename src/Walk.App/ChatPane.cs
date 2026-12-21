using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Walk.Core;

namespace Walk.App;

/// <summary>
/// A chat with Claude about what is on screen, in the window's chat style. Each question carries a note of the
/// step or file being looked at, sent again only when that changes, so Claude always knows what "this" means. Each
/// answer can be copied as a handoff to a coding session. The conversation starts as a copy of the session that
/// wrote the walkthrough, and the latest answer offers to continue it in a terminal. Until Claude Code is installed
/// and signed in, a card above the input offers to do that.
/// </summary>
public sealed class ChatPane : DockPanel
{
    private readonly StackPanel _messages = new() { Spacing = 14, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ScrollViewer _scroll = new();
    private readonly TextBox _question = new()
    {
        PlaceholderText = "Ask Claude about this step…",
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        MaxHeight = 140,
        MinHeight = 0,
        Padding = new Thickness(4, 6),
        VerticalContentAlignment = VerticalAlignment.Center,
        Classes = { "bare" },
    };

    private readonly Button _send = new()
    {
        Content = new PathIcon { Data = SendArrow, Width = 14, Height = 14 },
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(6, 0, 0, 0),
        Classes = { "accent", "send" },
    };

    private readonly Button _continue = new()
    {
        FontSize = 12,
        Padding = new Thickness(8, 3),
        Margin = new Thickness(0, 6, 0, 0),
    };

    private readonly TextBlock _working = new() { Foreground = AppTheme.AccentBrush, Margin = new Thickness(2, 6), IsVisible = false };
    private readonly TextBlock _setupText = new() { TextWrapping = TextWrapping.Wrap, Foreground = AppTheme.Muted };
    private readonly Button _setupAction = new() { Content = "Set up…", Classes = { "accent" }, Padding = new Thickness(14, 6) };
    private readonly Button _checkAgain = new() { Content = "Check again", Padding = new Thickness(14, 6), Background = Brushes.Transparent };
    private readonly Border _setup;
    private ClaudeReadiness? _readiness;
    private ClaudeChat? _chat;
    private (string? Folder, string? Executable, string? Model, string? Origin) _chatStartedWith;
    private string? _contextSent;
    private SelectableTextBlock? _answer;
    private string _answerText = "";
    private string _answerHandoff = "";

    // An arrow pointing up, for sending.
    private static readonly Geometry SendArrow = Geometry.Parse("M7,1 L13,7 L11.6,8.4 L8,4.8 L8,13 L6,13 L6,4.8 L2.4,8.4 L1,7 Z");

    public ChatPane()
    {
        _scroll.Content = _messages;
        var row = new DockPanel();
        DockPanel.SetDock(_send, Dock.Right);
        row.Children.Add(_send);
        row.Children.Add(_question);
        var input = new Border
        {
            Child = row,
            Background = AppTheme.RaisedBrush,
            BorderBrush = AppTheme.Edge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(10, 6, 6, 6),
            Margin = new Thickness(0, 8, 0, 0),
        };

        _setup = new Border
        {
            Background = AppTheme.RaisedBrush,
            BorderBrush = AppTheme.Edge,
            BorderThickness = new Thickness(1),
            CornerRadius = AppTheme.CardCorners,
            Padding = new Thickness(14, 12),
            Margin = new Thickness(0, 8, 0, 0),
            IsVisible = false,
            Child = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = "Set up Claude", FontWeight = FontWeight.SemiBold, FontSize = 15, Foreground = AppTheme.Text },
                    _setupText,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _setupAction, _checkAgain } },
                },
            },
        };

        SetDock(input, Dock.Bottom);
        SetDock(_setup, Dock.Bottom);
        SetDock(_working, Dock.Bottom);
        Children.Add(input);
        Children.Add(_setup);
        Children.Add(_working);
        Children.Add(_scroll);

        ToolTip.SetTip(_continue, "Copies a command that continues this conversation in a terminal; the chat here goes on from a copy of it");
        _continue.Click += async (_, _) => await ContinueInTerminalAsync();
        _send.Click += async (_, _) => await AskAsync();
        _setupAction.Click += (_, _) => SetupRequested?.Invoke(this, EventArgs.Empty);
        _checkAgain.Click += async (_, _) => await CheckAsync();
        _question.AddHandler(KeyDownEvent, OnQuestionKeyDown, RoutingStrategies.Tunnel);
        AttachedToVisualTree += async (_, _) =>
        {
            if (_readiness is null)
            {
                await CheckAsync();
            }
        };
    }

    /// <summary>Whether Claude Code was found and signed in when last checked; null before the first check.</summary>
    public ClaudeReadiness? Readiness => _readiness;

    public Border Setup => _setup;

    /// <summary>Raised to ask for the setup window, which installs the Claude CLI or signs in.</summary>
    public event EventHandler? SetupRequested;

    /// <summary>Checks Claude Code, and shows the setup card until it is installed and signed in.</summary>
    public async Task CheckAsync()
    {
        _checkAgain.IsEnabled = false;
        _readiness = await ClaudeCli.CheckAsync(Settings.ClaudePath);
        _checkAgain.IsEnabled = true;
        _setupText.Text = _readiness switch
        {
            ClaudeReadiness.NotInstalled => "The chat runs the Claude CLI, which isn't installed yet.",
            ClaudeReadiness.SignedOut => "The chat runs the Claude CLI, which is installed but signed out.",
            _ => "",
        };
        _setup.IsVisible = _readiness != ClaudeReadiness.Ready;
        _question.IsEnabled = _send.IsEnabled = _readiness == ClaudeReadiness.Ready && _answer is null;
    }

    /// <summary>The repository the chat runs in. A different folder starts a new conversation.</summary>
    public string? Folder { get; set; }

    /// <summary>Where to find the Claude CLI and which model to ask; a change starts a new conversation.</summary>
    public AppSettings Settings { get; set; } = new();

    /// <summary>The Claude Code session that wrote the walkthrough; a change starts a new conversation.</summary>
    public string? Origin { get; set; }

    /// <summary>Describes what is on screen, for the note that goes with a question.</summary>
    public Func<string>? Context { get; set; }

    /// <summary>Names what is on screen without the diff, to head a handoff.</summary>
    public Func<string>? Location { get; set; }

    public TextBox Question => _question;

    public StackPanel Messages => _messages;

    /// <summary>Copies the command that continues the conversation in a terminal, under the latest answer.</summary>
    public Button ContinueInTerminal => _continue;

    /// <summary>The terminal command that continues the session in the repository, in PowerShell or a macOS shell.</summary>
    public static string ResumeCommand(string folder, string session) => $"cd \"{folder}\"; claude --resume {session}";

    public async Task AskAsync()
    {
        var question = _question.Text?.Trim();
        if (string.IsNullOrEmpty(question) || Folder is null || _answer is not null || _readiness != ClaudeReadiness.Ready)
        {
            return;
        }

        var startWith = (Folder, ClaudeCli.Find(Settings.ClaudePath), Settings.Model, Origin);
        if (_chat is null || _chatStartedWith != startWith)
        {
            _chat?.Dispose();
            _chat = new ClaudeChat(startWith.Folder, startWith.Item2, startWith.Model, startWith.Origin);
            _chat.Received += (_, chatEvent) => Dispatcher.UIThread.Post(() => Show(chatEvent));
            _chatStartedWith = startWith;
            _contextSent = null;
        }

        var context = Context?.Invoke() ?? "";
        var message = context == _contextSent ? question : $"[walk context]\n{context}\n[/walk context]\n\n{question}";
        _contextSent = context;

        _question.Text = "";
        _answerHandoff = $"{Location?.Invoke().Trim()}\n\nQuestion: {question}";
        AddQuestion(question);
        _answerText = "";
        _answer = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        _messages.Children.Add(Answer(_answer));
        SetWorking("✻ Thinking…");
        await _chat.SendAsync(message);
    }

    private void Show(ChatEvent chatEvent)
    {
        switch (chatEvent)
        {
            case ChatText text when _answer is not null:
                _answerText += text.Text;
                _answer.Text = _answerText;
                SetWorking("✻ Writing…");
                break;
            case ChatToolUse tool:
                SetWorking($"✻ {tool.Name} {Path.GetFileName(tool.Detail)}".Trim() + "…");
                break;
            case ChatTurnEnded ended:
                EndAnswer(ended.Error);
                break;
        }

        _scroll.ScrollToEnd();
    }

    // The finished answer is drawn again as markdown; an error is shown in its place.
    private void EndAnswer(string? error)
    {
        if (_answer?.Parent is Panel holder)
        {
            var index = holder.Children.IndexOf(_answer);
            holder.Children[index] = error is null
                ? Markdown.Render(_answerText)
                : new SelectableTextBlock { Text = error, Foreground = DiffColors.Error, TextWrapping = TextWrapping.Wrap };
            if (error is null)
            {
                (_continue.Parent as Panel)?.Children.Remove(_continue);
                _continue.Content = "Continue in terminal";
                holder.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children = { HandoffButton($"{_answerHandoff}\n\nClaude's answer:\n{_answerText.Trim()}"), _continue },
                });
            }
        }
        else if (error is not null)
        {
            _messages.Children.Add(new SelectableTextBlock { Text = error, Foreground = DiffColors.Error, TextWrapping = TextWrapping.Wrap });
        }

        _answer = null;
        SetWorking(null);
    }

    // Your question sits in a dark bubble on the right; Claude's answer runs full width below it.
    private void AddQuestion(string question)
    {
        var text = Markdown.Text(question);
        text.Foreground = AppTheme.Text;
        _messages.Children.Add(new Border
        {
            Child = text,
            Background = AppTheme.Bubble,
            CornerRadius = AppTheme.CardCorners,
            Padding = new Thickness(12, 8),
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(40, 0, 0, 0),
        });
    }

    // A bigger change belongs in a coding session; this hands it what was asked and answered here.
    private Button HandoffButton(string answered)
    {
        var button = new Button
        {
            Content = "Copy as handoff",
            FontSize = 12,
            Padding = new Thickness(8, 3),
            Margin = new Thickness(0, 6, 0, 0),
        };
        ToolTip.SetTip(button, "Copies this question and answer, with the step and file, to paste into a coding session");
        button.Click += async (_, _) =>
        {
            var handoff = "Handoff from a walk review. Make the change in the working folder; leave committing to me.\n\n" + answered;
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(handoff);
                button.Content = "Copied";
            }
        };
        return button;
    }

    private async Task ContinueInTerminalAsync()
    {
        if (Folder is not null && _chat?.HandOver() is { } session && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(ResumeCommand(Folder, session));
            _continue.Content = "Copied";
        }
    }

    private static Control Answer(Control body)
    {
        var holder = new StackPanel { Children = { body } };
        TextElement.SetForeground(holder, AppTheme.Text);
        return holder;
    }

    private void SetWorking(string? text)
    {
        _working.Text = text;
        _working.IsVisible = text is not null;
        _send.IsEnabled = text is null && _readiness == ClaudeReadiness.Ready;
    }

    private async void OnQuestionKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            await AskAsync();
        }
    }

    public void Close() => _chat?.Dispose();
}
