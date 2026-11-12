using Avalonia.Media;
using BeBoosted.Domain.Planning;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One segment of the Week allocation bar (Task E4): a project's scheduled minutes in the
/// visible week, or the one "No project" bucket. The bar lays the segments end to end, so
/// each carries where it starts and ends as a fraction of the bar; the last one ends at 1.
/// It reports how the week is spent and nothing else: no total, target or percentage.
/// </summary>
public sealed class WeekAllocationSegmentViewModel
{
    public const string NoProjectName = "No project";

    private WeekAllocationSegmentViewModel(string name, int minutes, IBrush? brush, int minutesBefore, int totalMinutes)
    {
        Name = name;
        Minutes = minutes;
        Brush = brush;
        Share = (double)minutes / totalMinutes;
        Start = (double)minutesBefore / totalMinutes;
        End = (double)(minutesBefore + minutes) / totalMinutes;
    }

    internal static WeekAllocationSegmentViewModel ForProject(
        string name, string accentColor, int minutes, int minutesBefore, int totalMinutes)
        => new(name, minutes, ProjectsViewModel.BrushFor(accentColor), minutesBefore, totalMinutes);

    internal static WeekAllocationSegmentViewModel ForNoProject(int minutes, int minutesBefore, int totalMinutes)
        => new(NoProjectName, minutes, null, minutesBefore, totalMinutes);

    public string Name { get; }

    public int Minutes { get; }

    /// <summary>The project's accent; null for No project, which the view paints <c>BrushGraphite</c>.</summary>
    public IBrush? Brush { get; }

    public bool IsNoProject => Brush is null;

    /// <summary><c>DECA 6 h</c>, <c>No project 1 h 45</c>: the planner's compact duration.</summary>
    public string Label => $"{Name} {DurationText.Format(Minutes)}";

    /// <summary>This segment's minutes over the week's scheduled minutes (0..1).</summary>
    public double Share { get; }

    /// <summary>Where the segment starts along the bar (0..1).</summary>
    public double Start { get; }

    /// <summary>Where the segment ends along the bar (0..1); exactly 1 for the last.</summary>
    public double End { get; }

    /// <summary>The spoken form for the bar's accessible name: <c>DECA 6 hours</c>, <c>no project 45 minutes</c>.</summary>
    internal string SpokenText
        => $"{(IsNoProject ? "no project" : Name)} {CoverageDisplay.SpokenDuration(Minutes)}";
}
