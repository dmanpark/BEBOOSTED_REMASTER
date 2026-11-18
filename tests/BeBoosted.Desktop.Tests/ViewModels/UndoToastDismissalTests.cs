using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// H7, the owner's ruling on the undo toast, as view models: its × hides it only, as its expiry
/// does, so its entry stays on the ledger and Ctrl+Z still undoes it; and Escape does not touch it.
/// Today is Tuesday 11 August 2026; en-US.
/// </summary>
public sealed class UndoToastDismissalTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    private sealed class StillClock : IClock
    {
        public DateTimeOffset Now { get; } = new(Tuesday.ToDateTime(At(14, 10)));

        public DateOnly Today => Tuesday;
    }

    /// <summary>
    /// The shell over in-memory stores, in en-US, with "Lab report" Thursday 4–5 PM, unscheduled, so
    /// the toast offers that entry.
    /// </summary>
    private sealed class Rig : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public Rig()
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Blocks.Tasks = Tasks;
            var task = TaskItem.Create("Lab report", Clock.Now, estimatedDuration: TimeSpan.FromMinutes(60));
            Tasks.Add(task);
            Lab = CalendarBlock.CreateTaskSession(task.Id, Thursday, At(16), At(17), Clock.Now);
            Blocks.Add(Lab);
            Shell = TestShell.Create(tasks: Tasks, blocks: Blocks, clock: Clock);
            Calendar.ViewKind = CalendarViewKind.Week;
            Calendar.VisibleDate = Tuesday;
            Calendar.Reload();
            Calendar.UnscheduleBlock(Lab.Id);
            Assert.True(Calendar.IsUndoToastVisible);
        }

        public StillClock Clock { get; } = new();

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public ShellViewModel Shell { get; }

        public CalendarViewModel Calendar => Shell.Calendar;

        public CalendarBlock Lab { get; }

        public bool LabIsScheduled => Blocks.GetById(Lab.Id) is not null;

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    [Fact]
    public void Dismiss_HidesTheToastOnly_ItsEntryStaysOnTheLedger_NothingIsAnnounced_AndCtrlZStillUndoesIt()
    {
        using var rig = new Rig();
        var text = rig.Calendar.UndoToastText;
        var changes = 0;
        rig.Calendar.DataChanged += () => changes++;

        rig.Calendar.DismissUndoToastCommand.Execute(null);

        Assert.False(rig.Calendar.IsUndoToastVisible);
        Assert.Equal(text, rig.Calendar.UndoToastText);
        Assert.Equal(0, changes);
        Assert.False(rig.LabIsScheduled);
        Assert.Single(rig.Shell.Ledger.Rows);

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.True(rig.LabIsScheduled);
        Assert.Empty(rig.Shell.Ledger.Rows);
    }

    /// <summary>
    /// The toast's time is the app's 10 seconds; the Calendar view's timer takes it from here, so a
    /// UI test can hold it (H7 commit 4).
    /// </summary>
    [Fact]
    public void TheToastsTime_IsTenSeconds()
    {
        using var rig = new Rig();

        Assert.Equal(TimeSpan.FromSeconds(10), rig.Calendar.UndoToastTime);
    }

    [Fact]
    public void Escape_WithTheToastShowingAndTheInboxOpen_ClosesTheInbox_AndLeavesTheToast()
    {
        using var rig = new Rig();
        rig.Shell.IsInboxOpen = true;

        rig.Shell.EscapePressedCommand.Execute(null);

        Assert.False(rig.Shell.IsInboxOpen);
        Assert.True(rig.Calendar.IsUndoToastVisible);
    }
}
