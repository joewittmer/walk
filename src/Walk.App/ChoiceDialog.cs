using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Walk.App;

/// <summary>A question in front of walk with a button for each answer; the first is the suggested one.</summary>
public sealed class ChoiceDialog : Window
{
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };

    public ChoiceDialog(string question, IReadOnlyList<string> answers)
    {
        Title = "walk";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = AppTheme.Font;
        Background = new ImmutableSolidColorBrush(AppTheme.Window);

        foreach (var (answer, index) in answers.Select((answer, index) => (answer, index)))
        {
            var button = new Button { Content = answer, Padding = new Thickness(14, 6), IsDefault = index == 0 };
            if (index == 0)
            {
                button.Classes.Add("accent");
            }

            button.Click += (_, _) => Close(answer);
            _buttons.Children.Add(button);
        }

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 18,
            Children =
            {
                new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap, Foreground = AppTheme.Text },
                _buttons,
            },
        };
    }

    public IEnumerable<Button> Buttons => _buttons.Children.OfType<Button>();

    /// <summary>The answer picked, or null when the dialog was closed without one.</summary>
    public static Task<string?> AskAsync(Window owner, string question, params string[] answers) =>
        new ChoiceDialog(question, answers).ShowDialog<string?>(owner);
}
