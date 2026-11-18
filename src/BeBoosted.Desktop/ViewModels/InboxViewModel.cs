using System.Collections.ObjectModel;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>The universal Inbox: one capture queue for unscheduled work.</summary>
public sealed partial class InboxViewModel : GuardedViewModelBase
{
    private readonly TaskService _service;
    private readonly Application.Calendar.CalendarService _calendar;
    private readonly Application.Calendar.CoverageService _coverage;
    private readonly IClock _clock;

    /// <summary>Raised when a row asks for the one canonical Task editor.</summary>
    public event Action<Domain.TaskId>? EditRequested;

    /// <summary>Raised by the rank chip; the shell owns the comparison surface.</summary>
    public event Action<Domain.TaskId>? RerankRequested;

    /// <summary>Raised after an inbox-originated mutation (complete/delete a task).</summary>
    public event Action? TasksMutated;

    private readonly InboxQueryService _query;
    private readonly Application.Projects.IProjectRepository _projects;

    private readonly Application.Ai.AiService _ai;
    private readonly Application.Prioritization.PrioritySortService _prioritySort;
    private readonly ITaskRepository _tasks;

    public InboxViewModel(
        TaskService service,
        Application.Calendar.CalendarService calendar,
        InboxQueryService query,
        Application.Projects.IProjectRepository projects,
        Application.Ai.AiService ai,
        Application.Calendar.CoverageService coverage,
        Application.Prioritization.PrioritySortService prioritySort,
        ITaskRepository tasks,
        IClock clock,
        INoticeSink notices)
        : base(notices)
    {
        _service = service;
        _calendar = calendar;
        _query = query;
        _projects = projects;
        _ai = ai;
        _coverage = coverage;
        _prioritySort = prioritySort;
        _tasks = tasks;
        _clock = clock;
        Reload();

        Tasks.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(OpenCount));
            OnPropertyChanged(nameof(HasTasks));
        };
    }

    private IReadOnlyDictionary<Domain.TaskId, Domain.Prioritization.PriorityRank>? _ranks;

    /// <summary>The period the chips' ranks came from; the trail is read for the same one.</summary>
    private Domain.Prioritization.PlanningPeriod? _period;

    private Dictionary<Domain.ProjectId, string> _projectNames = [];

    /// <summary>Rebuilds the queue from storage — called after scheduling or outcomes change it.</summary>
    public void Reload()
    {
        _projectNames = _projects.GetAll().ToDictionary(p => p.Id, p => p.Name);

        Tasks.Clear();
        var inbox = _query.GetInboxTasks();
        var coverage = _coverage.ForAll(inbox);
        foreach (var task in inbox)
        {
            Tasks.Add(CreateRow(task, coverage.GetValueOrDefault(task.Id)));
        }

        ApplyRanks();
    }

    private TaskRowViewModel CreateRow(Domain.Tasks.TaskItem task, Domain.Calendar.Coverage? coverage)
    {
        var projectName = task.ProjectId is { } projectId ? _projectNames.GetValueOrDefault(projectId) : null;
        return new TaskRowViewModel(
            task, _calendar, _clock, _notices, RemoveRow, Reload, projectName,
            onEditRequested: row => EditRequested?.Invoke(row.Task.Id),
            onRerankRequested: row => RerankRequested?.Invoke(row.Task.Id),
            trailSource: LoadTrail)
        {
            NeedsReview = _ai.TaskNeedsReview(task),
            CoverageView = new CoverageDisplay(coverage, _clock.Today),
        };
    }

    /// <summary>Shows the period's ordinal rank chips on the queue rows.</summary>
    public void SetRanks(
        Domain.Prioritization.PlanningPeriod period,
        IReadOnlyDictionary<Domain.TaskId, Domain.Prioritization.PriorityRank>? ranks)
    {
        _period = period;
        _ranks = ranks;
        ApplyRanks();
    }

    private void ApplyRanks()
    {
        foreach (var row in Tasks)
        {
            if (_ranks is not null && _period is { } period && _ranks.TryGetValue(row.Task.Id, out var rank))
            {
                row.RankText = $"#{rank.Rank}";
                row.TrailHeading = RankTrailRowViewModel.Heading(rank.Rank, period, _clock.Today);
                row.RankAccessibleName = RankTrailRowViewModel.SpokenName(row.Title, rank.Rank, period, _clock.Today);
            }
            else
            {
                row.RankText = null;
                row.TrailHeading = string.Empty;
                row.RankAccessibleName = string.Empty;
            }
        }
    }

    /// <summary>The row's trail for the period its chip came from; titles from the task store.</summary>
    private IReadOnlyList<RankTrailRowViewModel> LoadTrail(TaskRowViewModel row)
        => row.HasRank && _period is { } period
            ? RankTrailRowViewModel.Load(_prioritySort, _tasks, period, row.Task.Id)
            : [];

    public ObservableCollection<TaskRowViewModel> Tasks { get; } = [];

    public int OpenCount => Tasks.Count;

    public bool HasTasks => Tasks.Count > 0;

    [ObservableProperty]
    public partial string CaptureText { get; set; } = string.Empty;

    [RelayCommand]
    private void Capture()
    {
        var title = CaptureText.Trim();
        if (title.Length == 0)
        {
            return;
        }

        // The mutation lambda is the write and nothing else; everything that follows a
        // successful write — the row, clearing the typed text, and announcing to the
        // surfaces behind the drawer — is the guard's `refresh`. Whole-branch review,
        // blocking 2: with all of it inside the mutation, a throw from the announce
        // (which reaches Calendar.NotifyTasksMutated and from there the Daily list and
        // the project views) was reported as "that didn't save" on a task that was
        // already in the store, with the typed text cleared — so the user retypes it and
        // gets two. `captured` is what keeps the failure path honest: a refused capture
        // leaves it null, so no row is added and the typed text stays for a second try.
        Domain.Tasks.TaskItem? captured = null;
        TryMutate(
            () => captured = _service.Capture(title),
            refresh: () =>
            {
                if (captured is null)
                {
                    return;
                }

                Tasks.Add(CreateRow(captured, null));
                CaptureText = string.Empty;

                // Capture is a mutation like completing or deleting: the Daily list and
                // project views behind the drawer pick it up through the shared chain.
                TasksMutated?.Invoke();
            });
    }

    private void RemoveRow(TaskRowViewModel row)
    {
        Tasks.Remove(row);
        // Completing or deleting from the Inbox changes project counts and the
        // Daily list — announce it once through the shared chain.
        TasksMutated?.Invoke();
    }
}
