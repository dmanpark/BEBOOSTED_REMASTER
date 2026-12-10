using System.Globalization;
using BeBoosted.Application.Calendar;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A deadline moved on the Horizon. For its undo it keeps the task id and the two dates and no
/// other task data (the owner's condition): undoing reads the task fresh and writes back its
/// current title, project and estimate with the old date, so an edit made after the move survives
/// the undo. Besides those it keeps only its own text, written when the move was made (H3, ruling
/// 4), which the undo never reads.
/// </summary>
internal sealed class DeadlineMoveUndoEntry(
    CalendarService calendar,
    TaskId taskId,
    string title,
    DateOnly oldDate,
    DateOnly newDate) : IUndoEntry
{
    private const string ChangedSince = "That deadline has changed since, so the move can't be undone.";

    public TaskId TaskId { get; } = taskId;

    public DateOnly OldDate { get; } = oldDate;

    public DateOnly NewDate { get; } = newDate;

    /// <summary>
    /// <c>Moved the deadline of “Essay” to Fri, Nov 21</c>, in the current culture: the task's title
    /// as it was at the move, whatever the task is called later.
    /// </summary>
    public string Description { get; } = string.Create(
        CultureInfo.CurrentCulture,
        $"Moved the deadline of “{title}” to {newDate.ToString("ddd, MMM d", CultureInfo.CurrentCulture)}");

    public void Undo()
    {
        // Deleting the task, completing it and moving its deadline again were all decided after
        // the move: undoing over any of them would quietly revert that later decision.
        if (calendar.GetTask(TaskId) is not { IsCompleted: false } task || task.Deadline != NewDate)
        {
            throw new DomainException(ChangedSince);
        }

        calendar.UpdateTaskDetails(
            TaskId, new TaskDetailsRequest(task.Title, task.ProjectId, OldDate, task.EstimatedDuration, task.SectionItemId));
    }
}
