using System.Globalization;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// H1e, item R2: a moved block always says so. `, moved` follows whatever state the block's
/// accessible name ends with, so a moved occurrence that is also in conflict or done still says
/// it is moved. The visible week is Monday, August 10 to Sunday, August 16, 2026; the series runs
/// on Tuesdays from August 4, 16:00 to 17:00, and Tuesday's occurrence sits on Thursday, 9:00 to 9:45.
/// </summary>
public sealed class OccurrenceExceptionBlockNameTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;        // Tue Aug 11
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);         // Thu Aug 13
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly NineFortyFive = new(9, 45);

    /// <summary>The block names are culture-formatted; read them in en-US.</summary>
    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    /// <summary>A shell over one exception store, the Week shown, Tuesday's occurrence moved to Thursday.</summary>
    private sealed class Rig
    {
        public Rig()
        {
            Blocks.Tasks = Tasks;
            Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
            var clock = new FakeClock(Tuesday);
            var task = TaskItem.Create("Morning run — 5 km", clock.Now);
            Tasks.Add(task);
            Series = CalendarBlock.CreateTaskSession(
                task.Id, Tuesday.AddDays(-7), new TimeOnly(16, 0), new TimeOnly(17, 0), clock.Now,
                RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
            Blocks.Add(Series);
            Exceptions.Upsert(OccurrenceException.Move(Series, Tuesday, Thursday, Nine, NineFortyFive));
            Shell = TestShell.Create(tasks: Tasks, blocks: Blocks, exceptions: Exceptions);
            Shell.Calendar.ViewKind = CalendarViewKind.Week;
        }

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public ShellViewModel Shell { get; }

        public CalendarBlock Series { get; }

        public CalendarBlockViewModel MovedBlock
            => Assert.Single(
                Shell.Calendar.Days.Single(day => day.Date == Thursday).Blocks,
                block => block.Id == Series.Id);
    }

    [Fact]
    public void AMovedBlock_ThatIsNeitherDoneNorInConflict_EndsRepeatingTaskMoved()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();

        Assert.Equal(
            "Morning run — 5 km, August 13, 9:00 to 9:45, repeating task, moved",
            rig.MovedBlock.AccessibleName);
    }

    [Fact]
    public void AMovedBlock_InConflict_EndsConflictMoved()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        var other = TaskItem.Create("Lab report", DateTimeOffset.Now);
        rig.Tasks.Add(other);
        rig.Blocks.Add(CalendarBlock.CreateTaskSession(
            other.Id, Thursday, new TimeOnly(9, 0), new TimeOnly(10, 0), DateTimeOffset.Now));
        rig.Shell.Calendar.Reload();

        Assert.True(rig.MovedBlock.IsConflicted);
        Assert.Equal(
            "Morning run — 5 km, August 13, 9:00 to 9:45, conflict, moved",
            rig.MovedBlock.AccessibleName);
    }

    [Fact]
    public void AMovedBlock_ThatIsDone_EndsDoneMoved()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();

        rig.Shell.Calendar.SetOccurrenceDone(rig.Series.Id, Tuesday, done: true);

        Assert.True(rig.MovedBlock.IsDone);
        Assert.Equal(
            "Morning run — 5 km, August 13, 9:00 to 9:45, done, moved",
            rig.MovedBlock.AccessibleName);
    }
}
