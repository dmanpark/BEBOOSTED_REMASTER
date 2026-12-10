using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;

namespace BeBoosted.Desktop.Controls;

/// <summary>
/// The Board's toolbar: the search field, the File chips and Add, with no sideways scrolling.
/// Its children are, in order, Add (first, so it keeps the tab position it had in the
/// toolbar's DockPanel), the search field (a <see cref="TextBox"/>, or a panel holding one) and
/// the chips.
/// <para>
/// With room, the search field is <see cref="SearchWidth"/> wide and the chips and Add follow
/// it on one row, a gutter apart. As the width runs out the search field gives way first, but
/// never below the width its whole placeholder needs, measured here from the field's text,
/// template, padding and border, so the placeholder is never cut. If the chips still do not
/// fit they move onto a row of their own under the toolbar, as wide as the toolbar, and wrap
/// there if they must; the search field then fills the first row up to Add.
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

    /// <summary>
    /// The narrowest the search field may be, as the last measure found it: one value for the
    /// life of the field. Measured once from the placeholder and kept, so typing (which hides
    /// the placeholder) never changes it and never rearranges the toolbar (owner ruling: one
    /// constant, the measured 174px).
    /// </summary>
    private double? _minSearchWidth;

    /// <summary>
    /// The narrowest the search field may be: its placeholder's whole text, in the font the
    /// field's template gives the placeholder, plus the field's padding (which holds the search
    /// icon and the clear button) and its border. The theme draws the placeholder smaller than
    /// typed text, so the field's own font would overstate it. The placeholder is read whether
    /// it is showing or not, and the width is kept once it has been read; until the template is
    /// applied the field's font stands in, and that stand-in is not kept.
    /// </summary>
    public double MinSearchWidth
    {
        get
        {
            if (_minSearchWidth is { } measured)
            {
                return measured;
            }

            var box = Search as TextBox ?? (Search as Panel)?.Children.OfType<TextBox>().FirstOrDefault();
            if (box is null || string.IsNullOrEmpty(box.PlaceholderText))
            {
                return 0;
            }

            var placeholder = box.GetVisualDescendants().OfType<TextBlock>()
                .FirstOrDefault(t => t.Text == box.PlaceholderText);
            var fontSize = placeholder?.FontSize ?? box.FontSize;
            var typeface = placeholder is null
                ? new Typeface(box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch)
                : new Typeface(placeholder.FontFamily, placeholder.FontStyle, placeholder.FontWeight, placeholder.FontStretch);
            using var text = new TextLayout(box.PlaceholderText, typeface, fontSize, foreground: null);
            var width = Math.Ceiling(text.WidthIncludingTrailingWhitespace
                + box.Padding.Left + box.Padding.Right
                + box.BorderThickness.Left + box.BorderThickness.Right);
            if (placeholder is not null)
            {
                _minSearchWidth = width;
            }

            return width;
        }
    }

    /// <summary>Where each part goes at one width: the search field's width and whether the chips share its row.</summary>
    private (double SearchWidth, bool ChipsInline) Plan(double width, double addWidth)
    {
        var minimum = MinSearchWidth;
        var preferred = Math.Max(SearchWidth, minimum);

        // Search, gutter, chips, gutter, Add.
        var room = width - addWidth - (2 * ColumnSpacing);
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
        Chips?.Measure(infinite);
        _chipsLineWidth = Chips?.DesiredSize.Width ?? 0;
        var add = Add?.DesiredSize ?? default;

        var width = double.IsInfinity(availableSize.Width)
            ? Math.Max(SearchWidth, MinSearchWidth) + _chipsLineWidth + add.Width + (2 * ColumnSpacing)
            : availableSize.Width;
        var (searchWidth, inline) = Plan(width, add.Width);
        Search?.Measure(new Size(searchWidth, double.PositiveInfinity));
        var search = Search?.DesiredSize ?? default;

        Chips?.Measure(new Size(inline ? _chipsLineWidth : width, double.PositiveInfinity));
        var chips = Chips?.DesiredSize ?? default;

        var firstRow = Math.Max(search.Height, add.Height);
        var height = inline
            ? Math.Max(firstRow, chips.Height)
            : firstRow + RowSpacing + chips.Height;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var add = Add?.DesiredSize ?? default;
        var search = Search?.DesiredSize ?? default;
        var chips = Chips?.DesiredSize ?? default;
        var (searchWidth, inline) = Plan(finalSize.Width, add.Width);

        var firstRow = Math.Max(search.Height, add.Height);
        if (inline)
        {
            firstRow = Math.Max(firstRow, chips.Height);
        }

        double Middle(double height) => (firstRow - height) / 2;

        Search?.Arrange(new Rect(0, Middle(search.Height), searchWidth, search.Height));
        Add?.Arrange(new Rect(finalSize.Width - add.Width, Middle(add.Height), add.Width, add.Height));
        Chips?.Arrange(inline
            ? new Rect(searchWidth + ColumnSpacing, Middle(chips.Height), _chipsLineWidth, chips.Height)
            : new Rect(0, firstRow + RowSpacing, finalSize.Width, chips.Height));
        return finalSize;
    }
}
