using System.Collections.Specialized;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Whole-branch review, blocking 2. Ten call sites ran their view-rebuild work inside
/// <c>TryMutate</c>'s <em>mutation</em> lambda instead of passing it as <c>refresh</c>,
/// so an exception from the rebuild — which happens strictly after the write has
/// committed — was caught by the mutation arm and reported as "That didn't save."
///
/// The spec calls that out by name: "Saying 'that didn't save' when the write committed
/// is both false and dangerous — it invites the user to do it again, and a duplicate
/// write is worse than a stale row." Each test here commits a real write, makes only the
/// rebuild throw, and pins both halves: the store really did change, and the sentence the
/// user reads owns that rather than disowning it.
///
/// The rebuilds are not cheap no-ops. <c>Calendar.DataChanged</c> is wired by
/// <c>ShellViewModel</c> to the Inbox reload, the project refresh and a CanExecute
/// predicate that reads the store; <c>Inbox.TasksMutated</c> is wired back to
/// <c>Calendar.NotifyTasksMutated</c>. Subscribing one more throwing handler is exactly
/// how an NRE in a row builder, a collection-modified error, or a bug in any of those
/// rebuilds reaches these guards in the running app.
/// </summary>
public sealed class CommittedWriteReportingTests
{
    private const string RebuildBlewUp = "The cross-view rebuild blew up.";

    private static void Throw() => throw new InvalidOperationException(RebuildBlewUp);

    /// <summary>
    /// The write landed, so the message must say so. "saved" and "didn't save" are both
    /// asserted on purpose: the guard's two sentences differ by exactly that, so a test
    /// that only forbade the wrong one would still pass on an empty message.
    /// </summary>
    private static void AssertToldTheChangeWasSaved(ShellViewModel shell)
    {
        Assert.True(shell.Failures.HasMessage, "the rebuild failure must still be reported");
        Assert.Contains("saved", shell.Failures.Message!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("didn't save", shell.Failures.Message!, StringComparison.OrdinalIgnoreCase);
    }

    private static CalendarBlock Session(
        InMemoryCalendarBlockRepository blocks,
        TaskId taskId,
        RecurrenceRule? recurrence = null)
    {
        var block = CalendarBlock.CreateTaskSession(
            taskId, TestShell.DesignDate, new TimeOnly(9, 0), new TimeOnly(10, 0),
            DateTimeOffset.Now, recurrence);
        blocks.Add(block);
        return block;
    }

    /// <summary><c>CalendarViewModel.SetOccurrenceDone</c> — the Week occurrence circle.</summary>
    [Fact]
    public void TickingAnOccurrenceWhenTheRebuildThrows_ReportsSavedNotFailed()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var completions = new InMemoryOccurrenceCompletionRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks, completions: completions);
        var task = TaskItem.Create("Weekly review", DateTimeOffset.Now);
        tasks.Add(task);
        var date = TestShell.DesignDate;
        var block = Session(blocks, task.Id, RecurrenceRule.Weekly(1, date.DayOfWeek));
        shell.Calendar.Reload();
        shell.Calendar.DataChanged += Throw;

        var exception = Record.Exception(() => shell.Calendar.SetOccurrenceDone(block.Id, date, done: true));

        Assert.Null(exception);
        Assert.NotNull(completions.Get(block.Id, date)); // the write committed
        AssertToldTheChangeWasSaved(shell);
    }

    /// <summary><c>CalendarViewModel.MoveBlock</c> — dragging a block on the timeline.</summary>
    [Fact]
    public void MovingABlockWhenTheRebuildThrows_ReportsSavedNotFailed()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var task = TaskItem.Create("Essay outline", DateTimeOffset.Now);
        tasks.Add(task);
        var block = Session(blocks, task.Id);
        shell.Calendar.Reload();
        shell.Calendar.DataChanged += Throw;

        var exception = Record.Exception(
            () => shell.Calendar.MoveBlock(block.Id, TestShell.DesignDate, new TimeOnly(11, 0)));

        Assert.Null(exception);
        Assert.Equal(new TimeOnly(11, 0), blocks.GetById(block.Id)!.StartTime); // the write committed
        AssertToldTheChangeWasSaved(shell);
    }

    /// <summary><c>CalendarViewModel.ResizeBlockTo</c> — dragging a block's bottom edge.</summary>
    [Fact]
    public void ResizingABlockWhenTheRebuildThrows_ReportsSavedNotFailed()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var task = TaskItem.Create("Essay outline", DateTimeOffset.Now);
        tasks.Add(task);
        var block = Session(blocks, task.Id);
        shell.Calendar.Reload();
        shell.Calendar.DataChanged += Throw;

        var exception = Record.Exception(
            () => shell.Calendar.ResizeBlockTo(block.Id, new TimeOnly(11, 30)));

        Assert.Null(exception);
        Assert.Equal(new TimeOnly(11, 30), blocks.GetById(block.Id)!.EndTime); // the write committed
        AssertToldTheChangeWasSaved(shell);
    }

    /// <summary>
    /// <c>CalendarViewModel.ReopenSession</c>'s aggregate-inverse branch: the session is
    /// only done because its parent task was completed as a whole, so the undo reopens
    /// the task.
    /// </summary>
    [Fact]
    public void ReopeningACompletedTasksSessionWhenTheRebuildThrows_ReportsSavedNotFailed()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var task = TaskItem.Create("Essay outline", DateTimeOffset.Now);
        tasks.Add(task);
        var block = Session(blocks, task.Id);
        task.Complete(DateTimeOffset.Now); // the whole task was ticked, so its session reads done
        shell.Calendar.Reload();
        shell.Calendar.DataChanged += Throw;

        var exception = Record.Exception(() => shell.Calendar.ReopenSession(block.Id));

        Assert.Null(exception);
        Assert.False(tasks.GetById(task.Id)!.IsCompleted); // the write committed
        AssertToldTheChangeWasSaved(shell);
    }

    /// <summary><c>CalendarViewModel.UnscheduleBlock</c> — the block's Unschedule button.</summary>
    [Fact]
    public void UnschedulingABlockWhenTheRebuildThrows_ReportsSavedNotFailed()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var task = TaskItem.Create("Essay outline", DateTimeOffset.Now);
        tasks.Add(task);
        var block = Session(blocks, task.Id);
        shell.Calendar.Reload();
        shell.Calendar.DataChanged += Throw;

        var exception = Record.Exception(() => shell.Calendar.UnscheduleBlock(block.Id));

        Assert.Null(exception);
        Assert.Null(blocks.GetById(block.Id)); // the write committed
        AssertToldTheChangeWasSaved(shell);
    }

    /// <summary><c>DailyListViewModel.CompleteTask</c> — the Today checkbox.</summary>
    [Fact]
    public void TickingATodayRowWhenTheRebuildThrows_ReportsSavedNotFailed()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        var task = TaskItem.Create("Essay outline", DateTimeOffset.Now);
        tasks.Add(task);
        shell.Calendar.Reload();
        var row = shell.Calendar.Daily.UnscheduledRows.Single(r => r.Title == "Essay outline");
        shell.Calendar.DataChanged += Throw;

        var exception = Record.Exception(() => shell.Calendar.Daily.CompleteTask(row));

        Assert.Null(exception);
        Assert.True(tasks.GetById(task.Id)!.IsCompleted); // the write committed
        AssertToldTheChangeWasSaved(shell);
    }

    /// <summary><c>DailyListViewModel.ReopenRow</c>'s whole-task branch — unticking it again.</summary>
    [Fact]
    public void UntickingATodayRowWhenTheRebuildThrows_ReportsSavedNotFailed()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        var task = TaskItem.Create("Essay outline", DateTimeOffset.Now);
        tasks.Add(task);
        shell.Calendar.Reload();

        // Completed through the app rather than by mutating the aggregate directly: the
        // completed section is scoped to the visible date, so the completion timestamp has
        // to come from the same (fake) clock the Daily list is built against.
        shell.Calendar.Daily.CompleteTask(
            shell.Calendar.Daily.UnscheduledRows.Single(r => r.Title == "Essay outline"));
        var row = shell.Calendar.Daily.CompletedRows.Single(r => r.Title == "Essay outline");
        shell.Calendar.DataChanged += Throw;

        var exception = Record.Exception(() => shell.Calendar.Daily.ReopenRow(row));

        Assert.Null(exception);
        Assert.False(tasks.GetById(task.Id)!.IsCompleted); // the write committed
        AssertToldTheChangeWasSaved(shell);
    }

    /// <summary>
    /// <c>InboxViewModel.Capture</c> — the one site of the ten with no <c>refresh:</c>
    /// argument at all, so the whole of it (the row add, clearing the typed text, and the
    /// cross-view announce) sat in the mutation lambda. The review's probe showed the
    /// worst version of the symptom: the task persisted, the typed text was gone, and the
    /// bar said it didn't save — so the user retypes it and gets two.
    /// </summary>
    [Fact]
    public void CapturingATaskWhenTheRebuildThrows_ReportsSavedNotFailed()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        shell.Inbox.TasksMutated += Throw;
        shell.Inbox.CaptureText = "Buy milk";

        var exception = Record.Exception(() => shell.Inbox.CaptureCommand.Execute(null));

        Assert.Null(exception);
        Assert.Contains(tasks.GetAll(), t => t.Title == "Buy milk"); // the write committed
        Assert.Contains(shell.Inbox.Tasks, r => r.Title == "Buy milk"); // and the row landed
        Assert.Equal(string.Empty, shell.Inbox.CaptureText);
        AssertToldTheChangeWasSaved(shell);
    }

    /// <summary><c>TaskRowViewModel.Complete</c> — the Inbox row's completion circle.</summary>
    [Fact]
    public void CompletingAnInboxRowWhenTheRebuildThrows_ReportsSavedNotFailed()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        var task = TaskItem.Create("Essay outline", DateTimeOffset.Now);
        tasks.Add(task);
        shell.Inbox.Reload();
        var row = shell.Inbox.Tasks.Single(r => r.Title == "Essay outline");
        shell.Inbox.TasksMutated += Throw;

        var exception = Record.Exception(() => row.CompleteCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(tasks.GetById(task.Id)!.IsCompleted); // the write committed
        AssertToldTheChangeWasSaved(shell);
    }

    /// <summary>
    /// The other half of moving a rebuild into <c>refresh</c>: it has to <em>move</em>,
    /// not be copied. Leaving the announce in the mutation while also passing a
    /// rebuilding <c>refresh</c> reloads the calendar twice for one gesture — the defect
    /// that cost an earlier task on this branch a fix round. <c>Days.Clear()</c> in
    /// <c>Reload</c> is one Reset, so counting Resets counts reloads.
    /// </summary>
    [Fact]
    public void ASuccessfulBlockGesture_ReloadsTheCalendarExactlyOnce()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var task = TaskItem.Create("Essay outline", DateTimeOffset.Now);
        tasks.Add(task);
        var block = Session(blocks, task.Id);
        shell.Calendar.Reload();

        Assert.Equal(1, DaysReloads(shell,
            () => shell.Calendar.MoveBlock(block.Id, TestShell.DesignDate, new TimeOnly(11, 0))));
        Assert.Equal(1, DaysReloads(shell,
            () => shell.Calendar.ResizeBlockTo(block.Id, new TimeOnly(12, 30))));
        Assert.Equal(1, DaysReloads(shell, () => shell.Calendar.UnscheduleBlock(block.Id)));
        Assert.False(shell.Failures.HasMessage); // all three succeeded
    }

    /// <summary>
    /// The same single-rebuild rule for the task-row half: capture, tick, untick. (The
    /// two <c>TaskRowViewModel</c> sites are deliberately not measured here — their
    /// double rebuild on a genuine success predates this fix and is parked.)
    /// </summary>
    [Fact]
    public void ASuccessfulTaskGesture_ReloadsTheCalendarExactlyOnce()
    {
        var shell = TestShell.Create();

        Assert.Equal(1, DaysReloads(shell, () =>
        {
            shell.Inbox.CaptureText = "Buy milk";
            shell.Inbox.CaptureCommand.Execute(null);
        }));

        var row = shell.Calendar.Daily.UnscheduledRows.Single(r => r.Title == "Buy milk");
        Assert.Equal(1, DaysReloads(shell, () => shell.Calendar.Daily.CompleteTask(row)));

        var done = shell.Calendar.Daily.CompletedRows.Single(r => r.Title == "Buy milk");
        Assert.Equal(1, DaysReloads(shell, () => shell.Calendar.Daily.ReopenRow(done)));
        Assert.False(shell.Failures.HasMessage); // all three succeeded
    }

    private static int DaysReloads(ShellViewModel shell, Action gesture)
    {
        var reloads = 0;
        void Count(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                reloads++;
            }
        }

        shell.Calendar.Days.CollectionChanged += Count;
        try
        {
            gesture();
        }
        finally
        {
            shell.Calendar.Days.CollectionChanged -= Count;
        }

        return reloads;
    }

    /// <summary><c>TaskRowViewModel.Delete</c> — the Inbox row's Delete.</summary>
    [Fact]
    public void DeletingAnInboxRowWhenTheRebuildThrows_ReportsSavedNotFailed()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        var task = TaskItem.Create("Essay outline", DateTimeOffset.Now);
        tasks.Add(task);
        shell.Inbox.Reload();
        var row = shell.Inbox.Tasks.Single(r => r.Title == "Essay outline");
        shell.Inbox.TasksMutated += Throw;

        var exception = Record.Exception(() => row.DeleteCommand.Execute(null));

        Assert.Null(exception);
        Assert.Null(tasks.GetById(task.Id)); // the write committed
        AssertToldTheChangeWasSaved(shell);
    }
}
