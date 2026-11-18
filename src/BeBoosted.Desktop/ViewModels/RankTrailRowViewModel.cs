using System.Globalization;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Prioritization;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One row of a rank's trail: a task this one was compared against, and where it stood.
/// Derived on read from the period's comparisons; nothing here is stored.
/// </summary>
public sealed class RankTrailRowViewModel(TrailRelation relation, string title)
{
    /// <summary>A ranked task the sort never asked about (it came from the seed).</summary>
    public const string EmptyText = "Placed from an earlier sort; no comparisons this time.";

    /// <summary>The trail could not be read; the flyout then leaves out the empty sentence (B38).</summary>
    internal const string LoadFailedText = "Couldn't load the comparisons for this rank.";

    public TrailRelation Relation { get; } = relation;

    public string Title { get; } = title;

    /// <summary>The mono label in the trail's first column.</summary>
    public string RelationText => Relation switch
    {
        TrailRelation.Above => "Above",
        TrailRelation.Below => "Below",
        _ => "Tied with",
    };

    /// <summary>Tied rows carry the lime-wash bar.</summary>
    public bool IsTied => Relation == TrailRelation.Tied;

    /// <summary>The Copy's full phrase: "Above Lab app".</summary>
    public string AccessibleName => $"{RelationText} {Title}";

    /// <summary>
    /// The trail for one task in one period, titles resolved through the task store. A
    /// decision whose other task no longer exists is skipped. Above, Tied, Below, then by
    /// title.
    /// </summary>
    internal static IReadOnlyList<RankTrailRowViewModel> Load(
        PrioritySortService prioritySort, ITaskRepository tasks, PlanningPeriod period, TaskId taskId)
        => prioritySort.GetDecisionTrail(period, taskId)
            .Select(entry => tasks.GetById(entry.Other) is { } other
                ? new RankTrailRowViewModel(entry.Relation, other.Title)
                : null)
            .OfType<RankTrailRowViewModel>()
            .OrderBy(row => row.Relation switch
            {
                TrailRelation.Above => 0,
                TrailRelation.Tied => 1,
                _ => 2,
            })
            .ThenBy(row => row.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>
    /// "Why #2 · This week": the rank and the period it came from — Today or This week when
    /// the period holds today, otherwise the day ("Tue, Nov 4") or its week ("Week of Nov 3").
    /// </summary>
    internal static string Heading(int rank, PlanningPeriod period, DateOnly today)
    {
        var label = period.Kind switch
        {
            PlanningPeriodKind.Today when period.Anchor == today => "Today",
            PlanningPeriodKind.Today => period.Anchor.ToString("ddd, MMM d", CultureInfo.CurrentCulture),
            _ when period == PlanningPeriod.ForWeek(today) => "This week",
            _ => $"Week of {period.Anchor.ToString("MMM d", CultureInfo.CurrentCulture)}",
        };
        return string.Create(CultureInfo.CurrentCulture, $"Why #{rank} · {label}");
    }

    /// <summary>
    /// The chip's spoken name, the heading in words (S7, the owner's words; spoken names use words,
    /// not '#' or '·'): "Why Lab app is rank 2 this week", or for another period "… on Tue, Nov 4"
    /// or "… in the week of Nov 3", in the heading's date formats. Today's rank of today says "today",
    /// as its heading says Today.
    /// </summary>
    internal static string SpokenName(string title, int rank, PlanningPeriod period, DateOnly today)
    {
        var when = period.Kind switch
        {
            PlanningPeriodKind.Today when period.Anchor == today => "today",
            PlanningPeriodKind.Today => $"on {period.Anchor.ToString("ddd, MMM d", CultureInfo.CurrentCulture)}",
            _ when period == PlanningPeriod.ForWeek(today) => "this week",
            _ => $"in the week of {period.Anchor.ToString("MMM d", CultureInfo.CurrentCulture)}",
        };
        return string.Create(CultureInfo.CurrentCulture, $"Why {title} is rank {rank} {when}");
    }
}
