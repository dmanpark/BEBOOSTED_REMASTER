using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Task 7: the completion-toggle cluster (inventory bucket A1) routed through
/// <see cref="GuardedViewModelBase"/>. Each test reproduces the same race — another
/// pane deletes the row's underlying Task or block between the row being built and
/// the checkbox being clicked — and pins the two things the guard promises: nothing
/// escapes the command, and the failure reaches the user through the shared sink.
/// One test per view model in the cluster; the sibling call site in each file (the
/// other of Complete/Reopen, or the occurrence half versus the whole-task half) is
/// wrapped the same way and was confirmed by temporarily reverting it and watching a
/// different, pre-existing test turn red (see the Task 7 report), not by a dedicated
/// regression test here.
/// </summary>
public sealed class GuardedCallSiteTests
{
    /// <summary>
    /// The Today checkbox: <c>DailyListViewModel.CompleteTask</c>
    /// (<c>DailyListViewModel.cs:436</c>, inventory A1).
    /// </summary>
    [Fact]
    public void TickingARowWhoseTaskIsGone_ReportsInsteadOfThrowing()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var task = TaskItem.Create("Vanishes", DateTimeOffset.Now);
        tasks.Add(task);
        shell.Calendar.Reload();

        var row = shell.Calendar.Daily.UnscheduledRows.Single(r => r.Title == "Vanishes");
        tasks.Delete(task.Id); // another pane deleted it — InMemoryTaskRepository has no
                               // Remove; Delete is the removal ITaskRepository offers.

        var exception = Record.Exception(() => row.ToggleDoneCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
    }

    /// <summary>
    /// The Week occurrence circle: <c>CalendarViewModel.SetOccurrenceDone</c>
    /// (<c>CalendarViewModel.cs:249</c>, inventory A1).
    /// </summary>
    [Fact]
    public void TogglingAnOccurrenceWhoseBlockIsGone_ReportsInsteadOfThrowing()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var date = TestShell.DesignDate;
        var task = TaskItem.Create("Weekly review", DateTimeOffset.Now);
        tasks.Add(task);
        var block = CalendarBlock.CreateTaskSession(
            task.Id, date, new TimeOnly(9, 0), new TimeOnly(10, 0), DateTimeOffset.Now,
            RecurrenceRule.Weekly(1, date.DayOfWeek));
        blocks.Add(block);
        shell.Calendar.Reload();

        blocks.Delete(block.Id); // another pane deleted the whole series

        var exception = Record.Exception(
            () => shell.Calendar.SetOccurrenceDone(block.Id, date, true));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
    }

    /// <summary>
    /// The project row circle, whole-task half: <c>ProjectDetailViewModel.SetTaskRowDone</c>
    /// (<c>ProjectDetailViewModel.cs:491</c>, inventory A1).
    /// </summary>
    [Fact]
    public void CompletingAProjectRowWhoseTaskIsGone_ReportsInsteadOfThrowing()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        shell.Projects.NewProjectName = "Schoolwork";
        Assert.True(shell.Projects.TryCreateProject());
        var projectId = shell.Projects.Detail!.Project.Id;
        var task = TaskItem.Create("Essay plan", DateTimeOffset.Now, projectId: projectId);
        tasks.Add(task);
        shell.Projects.Detail!.Refresh(); // pick up the task added directly, bypassing capture

        var row = shell.Projects.Detail!.Tasks.Single(t => t.Title == "Essay plan");
        tasks.Delete(task.Id); // another pane deleted it

        var exception = Record.Exception(() => row.ToggleDoneCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
    }

    /// <summary>
    /// Inbox row completion: <c>TaskRowViewModel.Complete</c>
    /// (<c>TaskRowViewModel.cs:71</c>, inventory A1).
    /// </summary>
    /// <remarks>
    /// Fix round 1, Finding 1 (BLOCKING): the first cut of this site passed no
    /// <c>refresh</c>, so the stale row survived the guarded failure — the exact
    /// motivating case the guard exists for. The row is now asserted gone, not just
    /// "no crash", because <c>InboxViewModel.Reload()</c> is threaded through as the
    /// row's <c>refresh</c>.
    /// </remarks>
    [Fact]
    public void CompletingAnInboxRowWhoseTaskIsGone_ReportsAndClearsTheStaleRow()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        var task = TaskItem.Create("Vanishes", DateTimeOffset.Now);
        tasks.Add(task);
        shell.Inbox.Reload();

        var row = shell.Inbox.Tasks.Single(r => r.Title == "Vanishes");
        tasks.Delete(task.Id); // another pane deleted it

        var exception = Record.Exception(() => row.CompleteCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
        Assert.Empty(shell.Inbox.Tasks);
    }

    /// <summary>
    /// Inbox row deletion: <c>TaskRowViewModel.Delete</c>
    /// (<c>TaskRowViewModel.cs:82</c>, inventory A1). Same fix-round-1 finding as
    /// above, for the delete half of the same row.
    /// </summary>
    [Fact]
    public void DeletingAnInboxRowWhoseTaskIsAlreadyGone_ReportsAndClearsTheStaleRow()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        var task = TaskItem.Create("Vanishes", DateTimeOffset.Now);
        tasks.Add(task);
        shell.Inbox.Reload();

        var row = shell.Inbox.Tasks.Single(r => r.Title == "Vanishes");
        tasks.Delete(task.Id); // another pane already deleted it

        var exception = Record.Exception(() => row.DeleteCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
        Assert.Empty(shell.Inbox.Tasks);
    }
}
