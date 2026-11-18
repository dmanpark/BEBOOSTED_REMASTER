using Avalonia;
using Avalonia.Controls;

namespace BeBoosted.Desktop.Controls;

/// <summary>
/// A Horizon deadline's title row. Its three children are, in order, the title, the
/// <c> · </c> separator and the project chip. The separator and the chip travel as one: beside
/// the title when both fit on its row, else together onto the row below. There the separator
/// would begin the row, so it is arranged with no room (it clips to its bounds) and the chip
/// starts the row at the line's left edge. With any other number of children this lays them
/// over each other, as a plain <see cref="Panel"/> does.
/// </summary>
public sealed class HorizonTitleRowPanel : Panel
{
    /// <summary>The space between the title's row and the chip's row below it.</summary>
    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<HorizonTitleRowPanel, double>(nameof(RowSpacing));

    /// <summary>Measure's decision, kept so arrange lays out the size measure reported.</summary>
    private bool _chipBesideTitle = true;

    static HorizonTitleRowPanel()
    {
        AffectsMeasure<HorizonTitleRowPanel>(RowSpacingProperty);
    }

    public double RowSpacing
    {
        get => GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count != 3)
        {
            return base.MeasureOverride(availableSize);
        }

        foreach (var child in Children)
        {
            child.Measure(availableSize);
        }

        var (title, separator, chip) = (Children[0].DesiredSize, Children[1].DesiredSize, Children[2].DesiredSize);

        // No chip (a deadline with no project) always fits.
        _chipBesideTitle = chip.Width <= 0 || title.Width + separator.Width + chip.Width <= availableSize.Width;
        return _chipBesideTitle
            ? new Size(title.Width + separator.Width + chip.Width, Math.Max(title.Height, Math.Max(separator.Height, chip.Height)))
            : new Size(Math.Max(title.Width, chip.Width), title.Height + RowSpacing + chip.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != 3)
        {
            return base.ArrangeOverride(finalSize);
        }

        var (title, separator, chip) = (Children[0], Children[1], Children[2]);
        var (titleSize, separatorSize, chipSize) = (title.DesiredSize, separator.DesiredSize, chip.DesiredSize);
        if (_chipBesideTitle)
        {
            // One row; each part sits in it by its own vertical alignment, as in a WrapPanel line.
            var height = Math.Max(titleSize.Height, Math.Max(separatorSize.Height, chipSize.Height));
            title.Arrange(new Rect(0, 0, titleSize.Width, height));
            separator.Arrange(new Rect(titleSize.Width, 0, separatorSize.Width, height));
            chip.Arrange(new Rect(titleSize.Width + separatorSize.Width, 0, chipSize.Width, height));
            return finalSize;
        }

        var chipTop = titleSize.Height + RowSpacing;
        title.Arrange(new Rect(0, 0, titleSize.Width, titleSize.Height));
        separator.Arrange(new Rect(0, chipTop, 0, 0));
        chip.Arrange(new Rect(0, chipTop, chipSize.Width, chipSize.Height));
        return finalSize;
    }
}
