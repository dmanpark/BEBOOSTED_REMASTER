using Avalonia;
using Avalonia.Controls;

namespace BeBoosted.Desktop.Controls;

/// <summary>
/// A section's header: its two children are, in order, the title (with its kind label) and the
/// tools (a Tracker's status chips and Show dropped). The tools sit at the row's right end when
/// both fit on one row with <see cref="ColumnSpacing"/> between them; otherwise they move onto a
/// row of their own under the title, at its left edge, so the two never overlap. With any other
/// number of children this lays them over each other, as a plain <see cref="Panel"/> does.
/// The decision is made afresh from the width at hand on every pass: measure decides from the
/// available width (the layout measures again whenever that width changes, so the reported height
/// follows), and arrange decides again from the width it is given, so a header arranged narrower
/// than it was measured at puts the tools under the title rather than over it.
/// </summary>
public sealed class SectionHeaderPanel : Panel
{
    /// <summary>The least space between the title and the tools on one row.</summary>
    public static readonly StyledProperty<double> ColumnSpacingProperty =
        AvaloniaProperty.Register<SectionHeaderPanel, double>(nameof(ColumnSpacing), 16);

    /// <summary>The space between the title's row and the tools' row under it.</summary>
    public static readonly StyledProperty<double> RowSpacingProperty =
        AvaloniaProperty.Register<SectionHeaderPanel, double>(nameof(RowSpacing), 12);

    static SectionHeaderPanel()
    {
        AffectsMeasure<SectionHeaderPanel>(ColumnSpacingProperty, RowSpacingProperty);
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

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count != 2)
        {
            return base.MeasureOverride(availableSize);
        }

        var (title, tools) = (Children[0], Children[1]);
        title.Measure(availableSize);
        tools.Measure(availableSize);
        var (titleSize, toolsSize) = (title.DesiredSize, tools.DesiredSize);

        return FitsBeside(titleSize, toolsSize, availableSize.Width)
            ? new Size(titleSize.Width + ColumnSpacing + toolsSize.Width, Math.Max(titleSize.Height, toolsSize.Height))
            : new Size(Math.Max(titleSize.Width, toolsSize.Width), titleSize.Height + RowSpacing + toolsSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count != 2)
        {
            return base.ArrangeOverride(finalSize);
        }

        var (title, tools) = (Children[0], Children[1]);
        var (titleSize, toolsSize) = (title.DesiredSize, tools.DesiredSize);
        if (FitsBeside(titleSize, toolsSize, finalSize.Width))
        {
            // One row; each part is centred in it by its own vertical alignment.
            var height = Math.Max(titleSize.Height, toolsSize.Height);
            title.Arrange(new Rect(0, 0, titleSize.Width, height));
            tools.Arrange(new Rect(Math.Max(0, finalSize.Width - toolsSize.Width), 0, toolsSize.Width, height));
            return finalSize;
        }

        title.Arrange(new Rect(0, 0, Math.Min(titleSize.Width, finalSize.Width), titleSize.Height));
        tools.Arrange(new Rect(0, titleSize.Height + RowSpacing, toolsSize.Width, toolsSize.Height));
        return finalSize;
    }

    /// <summary>Whether the title and the tools fit on one row of <paramref name="width"/>, with the spacing between.</summary>
    private bool FitsBeside(Size titleSize, Size toolsSize, double width)
        => titleSize.Width + ColumnSpacing + toolsSize.Width <= width;
}
