using System.Globalization;
using BeBoosted.Application.Calendar;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A deadline moved on the Horizon. It keeps the task id and the two dates and no other task
/// data (the owner's condition): undoing reads the task fresh and writes back its current title,
/// project and estimate with the old date, so an edit made after the move survives the undo.
/// </summary>
internal sealed class DeadlineMoveUndoEntry(
    CalendarService calendar,
    TaskId taskId,
    DateOnly oldDate,
    DateOnly newDate) : IUndoEntry
{
    private const string ChangedSince = "That deadline has changed since, so the move can't be undone.";

    public TaskId TaskId { get; } = taskId;

    public DateOnly OldDate { get; } = oldDate;

    public DateOnly NewDate { get; } = newDate;

    /// <summary><c>Deadline moved to Fri, Nov 21</c>: the toast's text, in the current culture.</summary>
    public string Description
        => string.Create(
            CultureInfo.CurrentCulture,
            $"Deadline moved to {NewDate.ToString("ddd, MMM d", CultureInfo.CurrentCulture)}");

    public void Undo()
    {
        // Deleting the task, completing it and moving its deadline again were all decided after
        // the move: undoing over any of them would quietly revert that later decision.
        if (calendar.GetTask(TaskId) is not { IsCompleted: false } task || task.Deadline != NewDate)
        {
            throw new DomainException(ChangedSince);
        }

        calendar.UpdateTaskDetails(
            TaskId, new TaskDetailsRequest(task.Title, task.ProjectId, OldDate, task.EstimatedDuration));
    }
}
