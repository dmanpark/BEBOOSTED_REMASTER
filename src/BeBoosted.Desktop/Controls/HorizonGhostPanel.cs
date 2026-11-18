using Avalonia;
using Avalonia.Controls;

namespace BeBoosted.Desktop.Controls;

/// <summary>
/// The Horizon's drop ghost. Its first child, the dashed chip, is centred over the weekday's
/// tick and kept inside the panel. Its second, the dashed tick, hangs below the chip with its
/// centre at (<see cref="WeekdayIndex"/> + 0.5) / 7 of the width, where a deadline line draws
/// its own tick. With any other number of children this lays them over each other, as a plain
/// <see cref="Panel"/> does.
/// </summary>
public sealed class HorizonGhostPanel : Panel
{
    /// <summary>0 for Monday through 6 for Sunday.</summary>
    public static readonly StyledProperty<int> WeekdayIndexProperty =
        AvaloniaProperty.Register<HorizonGhostPanel, int>(nameof(WeekdayIndex));

    static HorizonGhostPanel()
    {
        AffectsArrange<HorizonGhostPanel>(WeekdayIndexProperty);
    }

    public int WeekdayIndex
    {
        get => GetValue(WeekdayIndexProperty);
        set => SetValue(WeekdayIndexProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count != 2)
        {
            return base.MeasureOverride(availableSize);
        }

        // The chip gets the panel's width, so a long title trims inside it rather than overflow.
        var (chip, tick) = (Children[0], Children[1]);
        chip.Measure(availableSize.WithHeight(double.PositiveInfinity));
        tick.Measure(availableSize.WithHeight(double.PositiveInfinity));
        return new Size(
            Math.Max(chip.DesiredSize.Width, tick.DesiredSize.Width),
            chip.DesiredSize.Height + tick.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != 2)
        {
            return base.ArrangeOverride(finalSize);
        }

        var (chip, tick) = (Children[0], Children[1]);
        var centre = (Math.Clamp(WeekdayIndex, 0, 6) + 0.5) / 7 * finalSize.Width;
        var chipWidth = Math.Min(chip.DesiredSize.Width, finalSize.Width);
        var chipLeft = Math.Clamp(centre - (chipWidth / 2), 0, finalSize.Width - chipWidth);
        chip.Arrange(new Rect(chipLeft, 0, chipWidth, chip.DesiredSize.Height));
        tick.Arrange(new Rect(
            centre - (tick.DesiredSize.Width / 2), chip.DesiredSize.Height, tick.DesiredSize.Width, tick.DesiredSize.Height));
        return finalSize;
    }
}
