using Avalonia.Media;
using Avalonia.Media.Immutable;
using Walk.Core;

namespace Walk.App;

internal static class DiffColors
{
    public static readonly IBrush Inserted = new ImmutableSolidColorBrush(Color.FromArgb(70, 80, 170, 90));
    public static readonly IBrush Deleted = new ImmutableSolidColorBrush(Color.FromArgb(80, 150, 150, 150));
    public static readonly IBrush Changed = new ImmutableSolidColorBrush(Color.FromArgb(70, 70, 130, 220));
    public static readonly IBrush ChangedWord = new ImmutableSolidColorBrush(Color.FromArgb(110, 90, 160, 255));
    public static readonly IBrush InsertedEdge = Pick(Color.FromRgb(110, 200, 120), Color.FromRgb(40, 150, 60));
    public static readonly IBrush DeletedEdge = Pick(Color.FromRgb(170, 170, 170), Color.FromRgb(120, 120, 120));
    public static readonly IBrush ChangedEdge = Pick(Color.FromRgb(110, 160, 240), Color.FromRgb(40, 100, 200));
    public static readonly IBrush RenamedEdge = Pick(Color.FromRgb(200, 150, 230), Color.FromRgb(140, 70, 180));
    public static readonly IBrush Folded = new ImmutableSolidColorBrush(Color.FromArgb(30, 120, 140, 170));
    public static readonly IBrush Notice = new ImmutableSolidColorBrush(Color.FromArgb(55, 210, 160, 60));
    public static readonly IBrush Muted = new ImmutableSolidColorBrush(Color.FromRgb(140, 140, 140));
    public static readonly IBrush Error = new ImmutableSolidColorBrush(Color.FromRgb(240, 110, 110));

    // An approved change keeps its diff, under a green band and a check where its arrow was.
    public static readonly IBrush Approved = new ImmutableSolidColorBrush(Color.FromArgb(90, 60, 190, 90));
    public static readonly IBrush ApprovedEdge = Pick(Color.FromRgb(80, 210, 110), Color.FromRgb(30, 150, 60));
    public static readonly IBrush ApprovedButton = new ImmutableSolidColorBrush(Color.FromRgb(46, 140, 70));
    public static readonly IBrush PartlyApproved = new ImmutableSolidColorBrush(Color.FromRgb(214, 160, 50));
    public static readonly IBrush ApprovedNotCommitted = PartlyApproved;
    // A change committed on the branch is done: gray, with a grayed check box that can't be clicked.
    public static readonly IBrush Committed = new ImmutableSolidColorBrush(Color.FromArgb(55, 140, 140, 140));
    public static readonly IBrush ArrowButton = Pick(Color.FromRgb(62, 62, 66), Color.FromRgb(150, 148, 142));

    // XAE's status bar: blue while all is well, red after an error.
    public static readonly IBrush StatusBar = new ImmutableSolidColorBrush(Color.Parse("#007ACC"));
    public static readonly IBrush StatusBarError = new ImmutableSolidColorBrush(Color.Parse("#B03030"));

    // A file's title, in the accent color, separates it from the file before; each object's name stands on its own,
    // and each of its parts is a framed window named in blue.
    public static readonly IBrush FileTitle = new ImmutableSolidColorBrush(Color.Parse("#D97757"));
    public static readonly IBrush CurrentChange = new ImmutableSolidColorBrush(Color.Parse("#D97757"));
    public static readonly IBrush PartTitle = Pick(Color.Parse("#569CD6"), Color.Parse("#0451A5"));
    public static readonly IBrush PartTitleBar = Pick(Color.Parse("#30302E"), Color.Parse("#ECEAE3"));
    public static readonly IBrush PartEdge = Pick(Color.Parse("#4A4A46"), Color.Parse("#CFCDC5"));
    public static readonly IBrush HeaderText = Pick(Color.Parse("#E8E8E8"), Color.Parse("#1F1E1D"));

    // Unified, a removed line has no partner beside it, so it is tinted red as SourceTree tints it.
    public static readonly IBrush Removed = new ImmutableSolidColorBrush(Color.FromArgb(70, 200, 80, 80));

    public static IBrush? Background(CompareRowKind kind) => kind switch
    {
        CompareRowKind.Notice => Notice,
        CompareRowKind.Folded => Folded,
        CompareRowKind.Changed => Changed,
        CompareRowKind.Deleted => Deleted,
        CompareRowKind.Inserted => Inserted,
        _ => null,
    };

    /// <summary>The outline of a change block's band, and the line that marks a block with no lines on one side.</summary>
    public static IBrush Edge(CompareRowKind kind) => kind switch
    {
        CompareRowKind.Inserted => InsertedEdge,
        CompareRowKind.Deleted => DeletedEdge,
        _ => ChangedEdge,
    };

    public static IBrush Marker(ChangeKind change) => change switch
    {
        ChangeKind.Added => InsertedEdge,
        ChangeKind.Deleted => DeletedEdge,
        ChangeKind.Renamed => RenamedEdge,
        _ => ChangedEdge,
    };

    // The window's colors are fixed when walk starts, so each brush is read once for a dark or a light window.
    private static IBrush Pick(Color dark, Color light) => new ImmutableSolidColorBrush(AppTheme.IsLight ? light : dark);
}
