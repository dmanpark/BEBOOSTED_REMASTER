using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace BeBoosted.Desktop.Controls;

/// <summary>
/// The Board's toolbar: the search field, the File chips, a divider and Add, with no sideways
/// scrolling. Its children are, in order, Add (first, so it keeps the tab position it had in
/// the toolbar's DockPanel), the search field (a <see cref="TextBox"/>, or a panel holding one),
/// the chips and the divider.
/// <para>
/// With room, the search field is <see cref="SearchWidth"/> wide and the chips, the divider and
/// Add follow it on one row. As the width runs out the search field gives way first, but never
/// below the width its whole placeholder needs, measured here from the field's own text, font,
/// padding and border, so the placeholder is never cut. If the chips still do not fit they move
/// onto a row of their own under the toolbar, as wide as the toolbar, and wrap there if they
/// must; the search field then fills the first row up to Add, and the divider, which only
/// separates chips from Add, is not shown.
/// </para>
/// </summary>
public sealed class BoardToolbarPanel : Panel
{
    public static readonly StyledProperty<double> SearchWidthProperty =
        AvaloniaProperty.Register<BoardToolbarPanel, double>(nameof(SearchWidth), 240);

    /// <summary>The gutter between neighbours on the first row.</summary>
    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<BoardToolbarPanel, double>(nameof(ColumnSpacing), 14);

    /// <summary>The space between the first row and the chips' own row under it.</summary>
    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<BoardToolbarPanel, double>(nameof(RowSpacing), 10);

    /// <summary>The chips' width on one line, as the last measure found it.</summary>
    private double _chipsLineWidth;

    static BoardToolbarPanel()
    {
        AffectsMeasure<BoardToolbarPanel>(SearchWidthProperty, ColumnSpacingProperty, RowSpacingProperty);
    }

    public double SearchWidth
    {
        get => GetValue(SearchWidthProperty);
        set => SetValue(SearchWidthProperty, value);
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

    private Control? Add => Children.Count > 0 ? Children[0] : null;

    private Control? Search => Children.Count > 1 ? Children[1] : null;

    private Control? Chips => Children.Count > 2 ? Children[2] : null;

    private Control? Divider => Children.Count > 3 ? Children[3] : null;

    /// <summary>
    /// The narrowest the search field may be: its placeholder's whole text in the field's font,
    /// plus the padding (which holds the search icon and the clear button) and the border.
    /// </summary>
    public double MinSearchWidth
    {
        get
        {
            var box = Search as TextBox ?? (Search as Panel)?.Children.OfType<TextBox>().FirstOrDefault();
            if (box is null || string.IsNullOrEmpty(box.PlaceholderText))
            {
                return 0;
            }

            using var text = new TextLayout(
                box.PlaceholderText,
                new Typeface(box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch),
                box.FontSize,
                foreground: null);
            return Math.Ceiling(text.WidthIncludingTrailingWhitespace
                + box.Padding.Left + box.Padding.Right
                + box.BorderThickness.Left + box.BorderThickness.Right);
        }
    }

    /// <summary>Where each part goes at one width: the search field's width and whether the chips share its row.</summary>
    private (double SearchWidth, bool ChipsInline) Plan(double width, double addWidth, double dividerWidth)
    {
        var minimum = MinSearchWidth;
        var preferred = Math.Max(SearchWidth, minimum);

        // Search, gutter, chips, gutter, divider, gutter, Add.
        var room = width - addWidth - dividerWidth - (3 * ColumnSpacing);
        if (_chipsLineWidth + minimum <= room)
        {
            return (Math.Clamp(room - _chipsLineWidth, minimum, preferred), true);
        }

        // Search, gutter, Add; the chips have the row below to themselves.
        return (Math.Max(minimum, width - addWidth - ColumnSpacing), false);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var infinite = new Size(double.PositiveInfinity, double.PositiveInfinity);
        Add?.Measure(infinite);
        Divider?.Measure(infinite);
        Chips?.Measure(infinite);
        _chipsLineWidth = Chips?.DesiredSize.Width ?? 0;
        var add = Add?.DesiredSize ?? default;
        var divider = Divider?.DesiredSize ?? default;

        var width = double.IsInfinity(availableSize.Width)
            ? Math.Max(SearchWidth, MinSearchWidth) + _chipsLineWidth + divider.Width + add.Width + (3 * ColumnSpacing)
            : availableSize.Width;
        var (searchWidth, inline) = Plan(width, add.Width, divider.Width);
        Search?.Measure(new Size(searchWidth, double.PositiveInfinity));
        var search = Search?.DesiredSize ?? default;

        Chips?.Measure(new Size(inline ? _chipsLineWidth : width, double.PositiveInfinity));
        var chips = Chips?.DesiredSize ?? default;

        var firstRow = Math.Max(search.Height, add.Height);
        var height = inline
            ? Math.Max(Math.Max(firstRow, chips.Height), divider.Height)
            : firstRow + RowSpacing + chips.Height;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var add = Add?.DesiredSize ?? default;
        var divider = Divider?.DesiredSize ?? default;
        var search = Search?.DesiredSize ?? default;
        var chips = Chips?.DesiredSize ?? default;
        var (searchWidth, inline) = Plan(finalSize.Width, add.Width, divider.Width);

        var firstRow = Math.Max(search.Height, add.Height);
        if (inline)
        {
            firstRow = Math.Max(Math.Max(firstRow, chips.Height), divider.Height);
        }

        double Middle(double height) => (firstRow - height) / 2;

        var addLeft = finalSize.Width - add.Width;
        Search?.Arrange(new Rect(0, Middle(search.Height), searchWidth, search.Height));
        Add?.Arrange(new Rect(addLeft, Middle(add.Height), add.Width, add.Height));
        if (inline)
        {
            Chips?.Arrange(new Rect(searchWidth + ColumnSpacing, Middle(chips.Height), _chipsLineWidth, chips.Height));
            Divider?.Arrange(new Rect(
                addLeft - ColumnSpacing - divider.Width, Middle(divider.Height), divider.Width, divider.Height));
        }
        else
        {
            Chips?.Arrange(new Rect(0, firstRow + RowSpacing, finalSize.Width, chips.Height));
            Divider?.Arrange(default);
        }

        return finalSize;
    }
}
