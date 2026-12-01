using Avalonia;
using Avalonia.Controls;

namespace BeBoosted.Desktop.Controls;

/// <summary>
/// The Board's toolbar: the search field, the File chips and the trailing Add, with no sideways
/// scrolling. Its three children are, in order, the trailing group (first, so Add keeps the
/// tab position it had in the toolbar's DockPanel), the search field and the chips. As the
/// width runs out the search field gives way first, from
/// <see cref="SearchWidth"/> down to <see cref="MinSearchWidth"/>; if the chips still do not fit
/// beside it they move onto a row of their own under the toolbar, as wide as the toolbar, and
/// wrap there if they must. The trailing group stays right-aligned on the first row throughout.
/// </summary>
public sealed class BoardToolbarPanel : Panel
{
    public static readonly StyledProperty<double> SearchWidthProperty =
        AvaloniaProperty.Register<BoardToolbarPanel, double>(nameof(SearchWidth), 240);

    public static readonly StyledProperty<double> MinSearchWidthProperty =
        AvaloniaProperty.Register<BoardToolbarPanel, double>(nameof(MinSearchWidth), 160);

    /// <summary>The space between the search field and the chips beside it.</summary>
    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<BoardToolbarPanel, double>(nameof(ColumnSpacing), 14);

    /// <summary>The space between the first row and the chips' own row under it.</summary>
    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<BoardToolbarPanel, double>(nameof(RowSpacing), 10);

    /// <summary>The chips' width on one line, as the last measure found it.</summary>
    private double _chipsLineWidth;

    static BoardToolbarPanel()
    {
        AffectsMeasure<BoardToolbarPanel>(
            SearchWidthProperty, MinSearchWidthProperty, ColumnSpacingProperty, RowSpacingProperty);
    }

    public double SearchWidth
    {
        get => GetValue(SearchWidthProperty);
        set => SetValue(SearchWidthProperty, value);
    }

    public double MinSearchWidth
    {
        get => GetValue(MinSearchWidthProperty);
        set => SetValue(MinSearchWidthProperty, value);
    }

    public double ColumnSpacing
    {
        get => GetValue(ColumnSpacingProperty);
        set => SetValue(ColumnSpacingProperty, value);
    }

    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    private Control? Trailing => Children.Count > 0 ? Children[0] : null;

    private Control? Search => Children.Count > 1 ? Children[1] : null;

    private Control? Chips => Children.Count > 2 ? Children[2] : null;

    /// <summary>Where each part goes at one width: the search field's width and whether the chips share its row.</summary>
    private (double SearchWidth, bool ChipsInline) Plan(double width, double trailingWidth)
    {
        var room = width - trailingWidth - ColumnSpacing;
        if (_chipsLineWidth + MinSearchWidth <= room)
        {
            return (Math.Clamp(room - _chipsLineWidth, MinSearchWidth, SearchWidth), true);
        }

        return (Math.Clamp(width - trailingWidth, MinSearchWidth, SearchWidth), false);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var infinite = new Size(double.PositiveInfinity, double.PositiveInfinity);
        Trailing?.Measure(infinite);
        Chips?.Measure(infinite);
        _chipsLineWidth = Chips?.DesiredSize.Width ?? 0;
        var trailing = Trailing?.DesiredSize ?? default;

        var width = double.IsInfinity(availableSize.Width)
            ? SearchWidth + ColumnSpacing + _chipsLineWidth + trailing.Width
            : availableSize.Width;
        var (searchWidth, inline) = Plan(width, trailing.Width);
        Search?.Measure(new Size(searchWidth, double.PositiveInfinity));
        var search = Search?.DesiredSize ?? default;

        Chips?.Measure(new Size(inline ? _chipsLineWidth : width, double.PositiveInfinity));
        var chips = Chips?.DesiredSize ?? default;

        var firstRow = Math.Max(search.Height, trailing.Height);
        var height = inline
            ? Math.Max(firstRow, chips.Height)
            : firstRow + RowSpacing + chips.Height;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var trailing = Trailing?.DesiredSize ?? default;
        var search = Search?.DesiredSize ?? default;
        var chips = Chips?.DesiredSize ?? default;
        var (searchWidth, inline) = Plan(finalSize.Width, trailing.Width);

        var firstRow = Math.Max(search.Height, trailing.Height);
        if (inline)
        {
            firstRow = Math.Max(firstRow, chips.Height);
        }

        Search?.Arrange(new Rect(0, (firstRow - search.Height) / 2, searchWidth, search.Height));
        Trailing?.Arrange(new Rect(
            finalSize.Width - trailing.Width, (firstRow - trailing.Height) / 2, trailing.Width, trailing.Height));
        Chips?.Arrange(inline
            ? new Rect(searchWidth + ColumnSpacing, (firstRow - chips.Height) / 2, _chipsLineWidth, chips.Height)
            : new Rect(0, firstRow + RowSpacing, finalSize.Width, chips.Height));
        return finalSize;
    }
}
