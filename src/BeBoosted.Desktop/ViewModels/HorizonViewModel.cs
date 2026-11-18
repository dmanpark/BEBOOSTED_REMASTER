using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The Horizon: the calendar at another zoom. Eight Monday-start weeks from the visible
/// week, each holding the deadlines of the open tasks due in it, with Slice B's coverage rule
/// under each one. It shows calendar facts and derives nothing about progress. It never
/// writes and never announces <c>DataChanged</c>; the shell decides when it reloads. A drop
/// that moves a deadline is handed to the Calendar through the shell's callback, and only while
/// the shell allows moves.
/// </summary>
public sealed class HorizonViewModel : ViewModelBase
{
    public const int WeekCount = 8;

    private readonly ITaskRepository _tasks;
    private readonly IProjectRepository _projects;
    private readonly CoverageService _coverage;
    private readonly IClock _clock;
    private readonly Func<DateOnly> _visibleDate;
    private readonly Action<TaskId> _openTask;
    private readonly Func<TaskId, DateOnly, DateOnly, bool> _moveDeadline;
    private readonly Func<bool> _movesAllowed;

    /// <param name="visibleDate">The Calendar's visible date; week 1 is the week that holds it.</param>
    /// <param name="openTask">Opens the whole-task editor for a task; each deadline's command calls it.</param>
    /// <param name="moveDeadline">
    /// Moves a task's deadline from the date the Horizon shows to the same weekday in the week that
    /// holds the third argument; false when the move was refused or failed. The shell supplies the
    /// Calendar's.
    /// </param>
    /// <param name="movesAllowed">
    /// Whether a deadline may be moved now. The shell's answers true only while the Calendar section
    /// shows, because the move's undo toast lives there. Required, so no caller allows moves by
    /// leaving it out.
    /// </param>
    public HorizonViewModel(
        ITaskRepository tasks,
        IProjectRepository projects,
        CoverageService coverage,
        IClock clock,
        Func<DateOnly> visibleDate,
        Action<TaskId> openTask,
        Func<TaskId, DateOnly, DateOnly, bool> moveDeadline,
        Func<bool> movesAllowed)
    {
        _tasks = tasks;
        _projects = projects;
        _coverage = coverage;
        _clock = clock;
        _visibleDate = visibleDate;
        _openTask = openTask;
        _moveDeadline = moveDeadline;
        _movesAllowed = movesAllowed;
        Reload();
    }

    /// <summary>Always eight weeks once constructed, replaced as a whole by each reload.</summary>
    public IReadOnlyList<HorizonWeekViewModel> Weeks { get; private set; } = [];

    /// <summary>The ISO week of week 1's Monday: the chip's week number.</summary>
    public int IsoWeek { get; private set; }

    /// <summary>How many deadlines fall in the eight weeks: the one number the Horizon shows.</summary>
    public int DeadlineCount { get; private set; }

    public bool IsEmpty => DeadlineCount == 0;

    public string EmptyText => "No deadlines in the next eight weeks.";

    /// <summary>The deadline this reload shows for a task, or null: what a drag's task id names.</summary>
    public HorizonDeadlineViewModel? FindDeadline(TaskId taskId)
        => Weeks.SelectMany(week => week.Deadlines).FirstOrDefault(deadline => deadline.TaskId == taskId);

    /// <summary>Whether a deadline can be moved at all right now; a line starts no drag while it cannot.</summary>
    public bool MovesAllowed => _movesAllowed();

    /// <summary>
    /// Whether dropping the deadline on the week would move it: only while moves are allowed,
    /// anywhere but its own week, and never onto a day before today. The drop ghost shows only
    /// where this holds.
    /// </summary>
    public bool CanMove(HorizonDeadlineViewModel deadline, HorizonWeekViewModel week)
        => MovesAllowed && CalendarViewModel.DeadlineMoveTarget(deadline.Deadline, week.Monday, _clock.Today) is not null;

    /// <summary>
    /// The drop: moves the deadline to the same weekday in the week, through the shell's callback.
    /// A drop <see cref="CanMove"/> refuses is refused here too, silently, before the shell hears of
    /// it. The Calendar writes and announces, and the shell's reload then shows it in its new week.
    /// </summary>
    public bool Move(HorizonDeadlineViewModel deadline, HorizonWeekViewModel week)
        => CanMove(deadline, week) && _moveDeadline(deadline.TaskId, deadline.Deadline, week.Monday);

    /// <summary>
    /// Reads open tasks once, runs one coverage pass over the tasks due in the eight weeks,
    /// and reads project names once. A failed read is not caught here. The shell reloads
    /// through one helper that logs the failure and tells the user nothing. Nothing is
    /// published until every read has answered, so a failed read leaves the last weeks, their
    /// labels and the count as they were, still describing one range together.
    /// </summary>
    public void Reload()
    {
        var (first, _) = CalendarViewModel.WeekRange(_visibleDate());
        var last = first.AddDays((WeekCount * 7) - 1);
        var today = _clock.Today;

        // Deadlines carry no time of day, and there is no ranged query: the open tasks are
        // read once and filtered here, as the Inbox reads them. A past deadline earlier in
        // week 1 is in; one before week 1's Monday is not (the owner's clarification).
        var due = new List<(TaskItem Task, DateOnly Deadline)>();
        foreach (var task in _tasks.GetOpen())
        {
            if (task.Deadline is { } deadline && deadline >= first && deadline <= last)
            {
                due.Add((task, deadline));
            }
        }

        var coverage = _coverage.ForAll([.. due.Select(entry => entry.Task)]);
        var projectNames = _projects.GetAll().ToDictionary(project => project.Id, project => project.Name);

        var deadlines = due
            .Select(entry => new HorizonDeadlineViewModel(
                entry.Task.Id,
                entry.Task.Title,
                entry.Deadline,
                entry.Task.ProjectId is { } projectId ? projectNames.GetValueOrDefault(projectId) : null,
                new CoverageDisplay(coverage.GetValueOrDefault(entry.Task.Id), today),
                _openTask))
            .OrderBy(deadline => deadline.Deadline)
            .ThenBy(deadline => deadline.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(deadline => deadline.TaskId.Value)
            .ToList();

        var weeks = new List<HorizonWeekViewModel>(WeekCount);
        for (var index = 0; index < WeekCount; index++)
        {
            var monday = first.AddDays(index * 7);
            var sunday = monday.AddDays(6);
            weeks.Add(new HorizonWeekViewModel(
                monday,
                today,
                [.. deadlines.Where(deadline => deadline.Deadline >= monday && deadline.Deadline <= sunday)]));
        }

        Publish(weeks, deadlines.Count);
    }

    private void Publish(IReadOnlyList<HorizonWeekViewModel> weeks, int deadlineCount)
    {
        Weeks = weeks;
        IsoWeek = weeks[0].IsoWeek;
        DeadlineCount = deadlineCount;
        OnPropertyChanged(nameof(Weeks));
        OnPropertyChanged(nameof(IsoWeek));
        OnPropertyChanged(nameof(DeadlineCount));
        OnPropertyChanged(nameof(IsEmpty));
    }
}
