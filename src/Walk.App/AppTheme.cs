using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Walk.App;

/// <summary>
/// The window's warm theme, dark or light: soft grays, rounded cards and a terracotta accent around the code.
/// </summary>
internal static class AppTheme
{
    /// <summary>Whether the window is light. The theme walk starts with decides it, since these colors are fixed once read.</summary>
    public static readonly bool IsLight = CodeHighlighting.IsLight;

    /// <summary>The system's own font: Segoe UI on Windows, Helvetica Neue on macOS.</summary>
    public static readonly FontFamily Font = new("Segoe UI,Helvetica Neue");

    public static readonly FontFamily CodeFont = new("Fira Code,Cascadia Mono,Consolas,Menlo");

    public static readonly Color Window = Color.Parse(IsLight ? "#F5F4EE" : "#1F1E1D");
    public static readonly Color Surface = Color.Parse(IsLight ? "#FBFAF7" : "#262624");
    public static readonly Color Raised = Color.Parse(IsLight ? "#ECEAE3" : "#30302E");
    public static readonly Color Accent = Color.Parse("#D97757");
    private static readonly Color TextColor = Color.Parse(IsLight ? "#1F1E1D" : "#F0EEE6");

    public static readonly IBrush SurfaceBrush = new ImmutableSolidColorBrush(Surface);
    public static readonly IBrush RaisedBrush = new ImmutableSolidColorBrush(Raised);
    public static readonly IBrush Bubble = Brush(IsLight ? "#FFFFFF" : "#141413");
    public static readonly IBrush Edge = new ImmutableSolidColorBrush(IsLight ? Color.FromArgb(45, 31, 30, 29) : Color.FromArgb(40, 222, 220, 209));
    public static readonly IBrush Text = new ImmutableSolidColorBrush(TextColor);
    public static readonly IBrush Muted = Brush(IsLight ? "#6B6962" : "#A3A097");
    public static readonly IBrush AccentBrush = new ImmutableSolidColorBrush(Accent);
    public static readonly IBrush AccentHover = Brush("#C6613F");

    public static ThemeVariant Variant => IsLight ? ThemeVariant.Light : ThemeVariant.Dark;

    public static readonly CornerRadius CardCorners = new(12);

    public static FluentTheme Theme() => new()
    {
        Palettes =
        {
            [Variant] = new ColorPaletteResources
            {
                Accent = Accent,
                RegionColor = Window,
                AltHigh = Window,
                ChromeMediumLow = Surface,
                ChromeMedium = Raised,
                BaseHigh = TextColor,
            },
        },
    };

    /// <summary>
    /// Rounder controls, buttons and drop-downs filled alike so they read as one toolbar, and a quiet gray rather
    /// than the accent for the selected step.
    /// </summary>
    public static void AddResources(IResourceDictionary resources)
    {
        var (fill, hover, pressed) = IsLight
            ? (Brush("#E6E4DD"), Brush("#DDDBD3"), Brush("#D4D2CA"))
            : (Brush("#3A3936"), Brush("#42413E"), Brush("#4A4945"));
        foreach (var control in new[] { "Button", "ComboBox" })
        {
            resources[$"{control}Background"] = fill;
            resources[$"{control}BackgroundPointerOver"] = hover;
            resources[$"{control}BackgroundPressed"] = pressed;
            resources[$"{control}BorderBrush"] = Brushes.Transparent;
            resources[$"{control}BorderBrushPointerOver"] = Brushes.Transparent;
            resources[$"{control}BorderBrushPressed"] = Brushes.Transparent;
        }

        resources["ControlCornerRadius"] = new CornerRadius(8);
        resources["OverlayCornerRadius"] = new CornerRadius(10);
        resources["TreeViewItemBackgroundPointerOver"] = Brush(IsLight ? "#ECEAE3" : "#2E2D2B");
        resources["TreeViewItemBackgroundSelected"] = Brush(IsLight ? "#E3E1D9" : "#3A3936");
        resources["TreeViewItemBackgroundSelectedPointerOver"] = Brush(IsLight ? "#DAD8D0" : "#42413E");
        resources["TreeViewItemForegroundSelected"] = Text;
        resources["TreeViewItemForegroundSelectedPointerOver"] = Text;
    }

    /// <summary>
    /// Styles for square checkboxes, plain splitters, an accent button (class "accent"), a round send button (class "send") and a text box without a frame of
    /// its own (class "bare"), which sits inside a rounded card instead.
    /// </summary>
    public static Styles Styles()
    {
        var styles = new Styles();
        foreach (var state in new[] { "", ":pointerover", ":pressed", ":disabled" })
        {
            styles.Add(new Style(x => ButtonPresenter(x, "accent", state))
            {
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, state is ":pointerover" or ":pressed" ? AccentHover : AccentBrush),
                    new Setter(ContentPresenter.ForegroundProperty, Brushes.White),
                    new Setter(ContentPresenter.OpacityProperty, state == ":disabled" ? 0.4 : 1.0),
                },
            });
            styles.Add(new Style(x => BareTextBoxBorder(x, state))
            {
                Setters =
                {
                    new Setter(Border.BackgroundProperty, Brushes.Transparent),
                    new Setter(Border.BorderThicknessProperty, new Thickness(0)),
                },
            });
        }

        // Checkboxes stay square, and splitters are only a gap with a resize cursor, as between cards.
        styles.Add(new Style(x => x.OfType<CheckBox>())
        {
            Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(4)) },
        });
        styles.Add(new Style(x => x.OfType<GridSplitter>())
        {
            Setters = { new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent) },
        });
        styles.Add(new Style(x => x.OfType<Button>().Class("send"))
        {
            Setters =
            {
                new Setter(Layoutable.WidthProperty, 32.0),
                new Setter(Layoutable.HeightProperty, 32.0),
                new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(16)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(0)),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
                new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center),
            },
        });
        return styles;
    }

    private static IBrush Brush(string color) => new ImmutableSolidColorBrush(Color.Parse(color));

    private static Selector ButtonPresenter(Selector? x, string buttonClass, string state)
    {
        var button = x.OfType<Button>().Class(buttonClass);
        return (state == "" ? button : button.Class(state)).Template().OfType<ContentPresenter>().Name("PART_ContentPresenter");
    }

    private static Selector BareTextBoxBorder(Selector? x, string state)
    {
        var textBox = x.OfType<TextBox>().Class("bare");
        return (state == "" ? textBox : textBox.Class(state)).Template().OfType<Border>().Name("PART_BorderElement");
    }
}
