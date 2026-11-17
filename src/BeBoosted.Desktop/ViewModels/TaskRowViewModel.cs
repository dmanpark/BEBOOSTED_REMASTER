using System.Collections.ObjectModel;
using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One Inbox row wrapping a task. Editing always opens the one canonical Task editor
/// (via <paramref name="onEditRequested"/>) — the row keeps no form state of its own.
/// </summary>
/// <param name="onRemoved">
/// Called only when the mutation actually changed something — the row's own way of
/// telling its host to drop it and announce.
/// </param>
/// <param name="refresh">
/// The host's rebuild, passed straight through as the guard's <c>TryMutate</c> refresh.
/// This row owns no collection of its own, so a recoverable failure — the task another
/// pane already completed or deleted — has nothing to clear the stale row without it;
/// <paramref name="onRemoved"/> alone cannot serve, since it also fires on every
/// success and a failed <em>delete</em> must never remove the row.
/// </param>
public sealed partial class TaskRowViewModel(
    TaskItem task,
    Application.Calendar.CalendarService calendar,
    IClock clock,
    INoticeSink notices,
    Action<TaskRowViewModel> onRemoved,
    Action refresh,
    string? projectName = null,
    Action<TaskRowViewModel>? onEditRequested = null,
    Action<TaskRowViewModel>? onRerankRequested = null,
    Func<TaskRowViewModel, IReadOnlyList<RankTrailRowViewModel>>? trailSource = null)
    : GuardedViewModelBase(notices), ICoverageRow
{
    public TaskItem Task { get; } = task;

    public string Title => Task.Title;

    public bool IsAiOrigin => Task.Origin == TaskOrigin.Ai;

    /// <summary>An AI source behind this task changed or disappeared.</summary>
    public bool NeedsReview { get; init; }

    /// <summary>Only the useful metadata: project, deadline, and estimated duration.</summary>
    public string MetaText
    {
        get
        {
            var parts = new List<string>(3);
            if (projectName is { } project)
            {
                parts.Add(project);
            }

            if (Task.Deadline is { } deadline)
            {
                parts.Add(DescribeDeadline(deadline, clock.Today));
            }

            if (Task.EstimatedDuration is { } duration)
            {
                parts.Add(FormatDuration(duration));
            }

            return string.Join(" · ", parts);
        }
    }

    public bool HasMeta => MetaText.Length > 0;

    /// <summary>
    /// This task's coverage as the list handed it over (<c>CoverageService.ForAll</c>, once
    /// per rebuild); the row never asks the service itself.
    /// </summary>
    public CoverageDisplay CoverageView { get; init; } = CoverageDisplay.None;

    public Domain.Calendar.Coverage? Coverage => CoverageView.Coverage;

    public bool ShowCoverageRule => CoverageView.ShowCoverageRule;

    public bool ShowCoverageShortfall => CoverageView.ShowCoverageShortfall;

    public bool ShowCoverageLabel => CoverageView.ShowCoverageLabel;

    public double CoverageFraction => CoverageView.CoverageFraction;

    public string CoverageText => CoverageView.CoverageText;

    public string CoverageAccessibleText => CoverageView.CoverageAccessibleText;

    /// <summary>Ordinal rank chip for the active planning period ("#1"); null when unranked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRank))]
    public partial string? RankText { get; set; }

    public bool HasRank => RankText is not null;

    // ---- The rank flyout: the comparisons that placed this task ----

    /// <summary>"Why #2 · This week"; set by the host with the rank, empty when unranked.</summary>
    [ObservableProperty]
    public partial string TrailHeading { get; set; } = string.Empty;

    /// <summary>
    /// The chip's name, the heading in words ("Why Lab app is rank 2 this week"); set by the host
    /// with the heading, empty when unranked.
    /// </summary>
    [ObservableProperty]
    public partial string RankAccessibleName { get; set; } = string.Empty;

    /// <summary>Filled when the flyout opens; empty until then.</summary>
    public ObservableCollection<RankTrailRowViewModel> Trail { get; } = [];

    public bool HasTrail => Trail.Count > 0;

    public string TrailEmptyText => RankTrailRowViewModel.EmptyText;

    private bool _trailReadFailed;

    /// <summary>
    /// Whether the flyout says the empty sentence: only after a read that worked and found no
    /// comparisons. After a failed read the failure notice says why, and "Placed from an earlier
    /// sort" would not be true (B38).
    /// </summary>
    public bool ShowsTrailEmptyText => !HasTrail && !_trailReadFailed;

    /// <summary>
    /// Re-reads the trail on every open. A read, so a failure reports the read's own sentence
    /// and leaves the trail empty: the flyout then shows its heading and Re-rank.
    /// </summary>
    [RelayCommand]
    private void LoadTrail()
    {
        Trail.Clear();
        IReadOnlyList<RankTrailRowViewModel> rows = [];
        _trailReadFailed = !TryRead(
            () => rows = trailSource?.Invoke(this) ?? [], RankTrailRowViewModel.LoadFailedText);
        foreach (var row in rows)
        {
            Trail.Add(row);
        }

        OnPropertyChanged(nameof(HasTrail));
        OnPropertyChanged(nameof(ShowsTrailEmptyText));
    }

    // Both commands below keep the write, and only the write, in the mutation lambda.
    // `onRemoved` is a rebuild — it drops the row from the host's collection and raises
    // TasksMutated, which reaches the calendar, the Daily list and the project views —
    // so it belongs with `refresh`. Whole-branch review, blocking 2: inside the mutation
    // it meant a throw from any of those rebuilds, strictly after the write had
    // committed, was reported to the user as "that didn't save".
    //
    // The captured flag is what keeps the failure path honest: a refused complete or
    // delete leaves it false, so the row is not dropped from a list it still belongs in.

    [RelayCommand]
    private void Complete()
    {
        var completed = false;
        TryMutate(
            // The authoritative path: reconciles any one-off session outcome with the
            // Task in one transaction. A no-op stays silent.
            () => completed = calendar.CompleteTask(Task.Id),
            refresh: () =>
            {
                if (completed)
                {
                    onRemoved(this);
                }

                refresh();
            });
    }

    [RelayCommand]
    private void Delete()
    {
        var deleted = false;
        TryMutate(
            () =>
            {
                // Deletion owns the whole aggregate: the Task, its sessions, and their
                // occurrence rows go together in one transaction — never an orphan.
                calendar.DeleteTask(Task.Id);
                deleted = true;
            },
            refresh: () =>
            {
                if (deleted)
                {
                    onRemoved(this);
                }

                refresh();
            });
    }

    /// <summary>Opens the one canonical Task editor for this task.</summary>
    [RelayCommand]
    private void Edit() => onEditRequested?.Invoke(this);

    /// <summary>The rank flyout's Re-rank: re-place this task among the others.</summary>
    [RelayCommand]
    private void Rerank() => onRerankRequested?.Invoke(this);

    internal static string DescribeDeadline(DateOnly deadline, DateOnly today)
    {
        if (deadline == today)
        {
            return "Today";
        }

        if (deadline == today.AddDays(1))
        {
            return "Tomorrow";
        }

        if (deadline > today && deadline <= today.AddDays(6))
        {
            return deadline.ToString("ddd", CultureInfo.CurrentCulture);
        }

        return deadline.ToString("MMM d", CultureInfo.CurrentCulture);
    }

    internal static string FormatDuration(TimeSpan duration)
    {
        var minutes = (int)duration.TotalMinutes;
        return minutes switch
        {
            < 60 => string.Create(CultureInfo.CurrentCulture, $"{minutes} min"),
            _ when minutes % 60 == 0 => string.Create(CultureInfo.CurrentCulture, $"{minutes / 60} h"),
            _ => string.Create(CultureInfo.CurrentCulture, $"{minutes / 60} h {minutes % 60} min"),
        };
    }
}
