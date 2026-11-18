using System.Globalization;
using BeBoosted.Domain;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One open task's deadline on the Horizon: its own line in its week, with a tick at its
/// weekday and Slice B's coverage rule under it. Built once per reload and never changed.
/// </summary>
public sealed partial class HorizonDeadlineViewModel
{
    private readonly Action<TaskId> _open;

    public HorizonDeadlineViewModel(
        TaskId taskId,
        string title,
        DateOnly deadline,
        string? projectName,
        CoverageDisplay coverage,
        Action<TaskId> open)
    {
        _open = open;
        TaskId = taskId;
        Title = title;
        Deadline = deadline;
        ProjectName = projectName;
        Coverage = coverage;
        WeekdayIndex = ((int)deadline.DayOfWeek + 6) % 7;

        var due = deadline.ToString("ddd, MMM d", CultureInfo.CurrentCulture);
        AccessibleName = projectName is null
            ? string.Create(CultureInfo.CurrentCulture, $"{title}, due {due}")
            : string.Create(CultureInfo.CurrentCulture, $"{title}, {projectName}, due {due}");
    }

    public TaskId TaskId { get; }

    public string Title { get; }

    public DateOnly Deadline { get; }

    /// <summary>Null when the task has no project, or its project is gone.</summary>
    public string? ProjectName { get; }

    public bool HasProject => ProjectName is not null;

    /// <summary>Where the tick sits on the line's rule: 0 for Monday through 6 for Sunday.</summary>
    public int WeekdayIndex { get; }

    /// <summary>The coverage rule, exactly as the Inbox and Today rows draw it.</summary>
    public CoverageDisplay Coverage { get; }

    /// <summary><c>Draft §2.1, Thesis, due Fri, Nov 14</c>; without a project, <c>Draft §2.1, due Fri, Nov 14</c>.</summary>
    public string AccessibleName { get; }

    /// <summary>Opens the whole-task editor for this task (the shell supplies the callback).</summary>
    [RelayCommand]
    private void Open() => _open(TaskId);
}
