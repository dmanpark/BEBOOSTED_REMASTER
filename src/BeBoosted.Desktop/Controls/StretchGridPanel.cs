using Avalonia;
using Avalonia.Controls;

namespace BeBoosted.Desktop.Controls;

/// <summary>
/// The Board's grid: fixed-height cells in as many columns as fit at
/// <see cref="MinItemWidth"/>, then stretched so the columns fill the row. The panel owns the
/// side padding, so the width it is given is the whole center column: at 888px that is four
/// columns of 198px, at 728px three of 216px. Rows run top to bottom with no padding above or
/// below; the host spaces the grid from what sits around it.
/// </summary>
public sealed class StretchGridPanel : Panel
{
    public static readonly StyledProperty<double> ItemHeightProperty =
        AvaloniaProperty.Register<StretchGridPanel, double>(nameof(ItemHeight), 176);

    public static readonly StyledProperty<double> MinItemWidthProperty =
        AvaloniaProperty.Register<StretchGridPanel, double>(nameof(MinItemWidth), 192);

    /// <summary>The gutter between columns and between rows.</summary>
    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<StretchGridPanel, double>(nameof(Spacing), 16);

    /// <summary>The padding on the left and on the right of the grid.</summary>
    public static readonly StyledProperty<double> SidePaddingProperty =
        AvaloniaProperty.Register<StretchGridPanel, double>(nameof(SidePadding), 24);

    static StretchGridPanel()
    {
        AffectsMeasure<StretchGridPanel>(ItemHeightProperty, MinItemWidthProperty, SpacingProperty, SidePaddingProperty);
    }

    public double ItemHeight
    {
        get => GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    public double MinItemWidth
    {
        get => GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double SidePadding
    {
        get => GetValue(SidePaddingProperty);
        set => SetValue(SidePaddingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // Unbounded width (a horizontal scroller) lays out one row's worth at the minimum.
        var width = double.IsFinite(availableSize.Width)
            ? availableSize.Width
            : (2 * SidePadding) + MinItemWidth;
        var (columns, cellWidth) = Columns(width);
        var cell = new Size(cellWidth, ItemHeight);
        var count = 0;
        foreach (var child in Children)
        {
            child.Measure(cell);
            count++;
        }

        return new Size(width, HeightFor(count, columns));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (columns, cellWidth) = Columns(finalSize.Width);
        var index = 0;
        foreach (var child in Children)
        {
            var column = index % columns;
            var row = index / columns;
            child.Arrange(new Rect(
                SidePadding + (column * (cellWidth + Spacing)),
                row * (ItemHeight + Spacing),
                cellWidth,
                ItemHeight));
            index++;
        }

        return new Size(finalSize.Width, HeightFor(index, columns));
    }

    /// <summary>How many columns fit at the minimum width (never fewer than one), and their stretched width.</summary>
    private (int Columns, double CellWidth) Columns(double width)
    {
        var inner = Math.Max(0, width - (2 * SidePadding));
        var columns = Math.Max(1, (int)Math.Floor((inner + Spacing) / (MinItemWidth + Spacing)));
        var cellWidth = Math.Max(0, (inner - ((columns - 1) * Spacing)) / columns);
        return (columns, cellWidth);
    }

    private double HeightFor(int count, int columns)
    {
        if (count == 0)
        {
            return 0;
        }

        var rows = (count + columns - 1) / columns;
        return (rows * ItemHeight) + ((rows - 1) * Spacing);
    }
}
