using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace BeBoosted.Desktop.Controls;

/// <summary>
/// Draws a day's displaced ghost (H2) above that day's blocks: where a push would put the session
/// a drop displaces. The ghost's place is its lane's (<see cref="TimelineDecorations"/>), which
/// lies under the blocks; drawn there, the session still drawn where the push would move it hid
/// half of the ghost and its time on a partial overlap (N3). This lies over the same cell above
/// the blocks, draws the lane's ghost as the lane would, and takes no input.
/// </summary>
public sealed class DisplacedGhostLayer : Control
{
    public static readonly StyledProperty<TimelineDecorations?> LaneProperty =
        AvaloniaProperty.Register<DisplacedGhostLayer, TimelineDecorations?>(nameof(Lane));

    static DisplacedGhostLayer()
    {
        IsHitTestVisibleProperty.OverrideDefaultValue<DisplacedGhostLayer>(false);
        AffectsRender<DisplacedGhostLayer>(LaneProperty);
    }

    /// <summary>The day's lane whose ghost this draws.</summary>
    public TimelineDecorations? Lane
    {
        get => GetValue(LaneProperty);
        set => SetValue(LaneProperty, value);
    }

    public override void Render(DrawingContext context) => Lane?.RenderDisplaced(context);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LaneProperty)
        {
            if (change.OldValue is TimelineDecorations old)
            {
                old.PropertyChanged -= OnLanePropertyChanged;
            }

            if (change.NewValue is TimelineDecorations lane)
            {
                lane.PropertyChanged += OnLanePropertyChanged;
            }
        }
    }

    /// <summary>The ghost moves or goes with its lane's place for it, and with the lane's geometry.</summary>
    private void OnLanePropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == TimelineDecorations.DisplacedStartMinutesProperty
            || e.Property == TimelineDecorations.DisplacedDurationMinutesProperty
            || e.Property == TimelineDecorations.HourHeightProperty
            || e.Property == TimelineDecorations.StartHourProperty
            || e.Property == TimelineDecorations.EndHourProperty
            || e.Property == BoundsProperty)
        {
            InvalidateVisual();
        }
    }
}
