using BeBoosted.Application.Planning;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Support;

/// <summary>
/// A rig that builds the Calendar with <see cref="TestShell.CreateCalendarViewModel"/> and names
/// no exception store gets coverage that reads the calendar service's own, so a rig cannot
/// split the store by leaving the argument out. Today is Tuesday, August 11, 2026.
/// </summary>
public sealed class TestShellExceptionStoreTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;

    [Fact]
    public void CreateCalendarViewModel_WithoutAnExceptionStore_GivesCoverageTheCalendarsOwn()
    {
        var clock = new FakeClock(Today);
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var service = TestShell.CreateCalendarService(blocks, tasks, clock);
        var proposals = new InMemoryPlanningProposalRepository();
        var planning = new PlanningService(
            proposals, new InboxQueryService(tasks, blocks), new InMemoryPrioritizationRepository(), service,
            new InMemoryCalendarMutations(blocks, new InMemoryOccurrenceCompletionRepository(), tasks, proposals),
            clock);
        var calendar = TestShell.CreateCalendarViewModel(
            new InMemorySettingsStore(), clock, tasks, blocks, new InMemoryProjectRepository(), service, planning);

        // Ten hours due Friday: an hour this morning, and an hour every afternoon from today.
        var task = TaskItem.Create(
            "Lab report", clock.Now, estimatedDuration: TimeSpan.FromHours(10), deadline: Today.AddDays(3));
        tasks.Add(task);
        var morning = CalendarBlock.CreateTaskSession(task.Id, Today, new TimeOnly(9, 0), new TimeOnly(10, 0), clock.Now);
        blocks.Add(morning);
        var afternoons = CalendarBlock.CreateTaskSession(
            task.Id, Today, new TimeOnly(16, 0), new TimeOnly(17, 0), clock.Now, RecurrenceRule.Daily());
        blocks.Add(afternoons);

        Assert.True(service.SkipOccurrence(afternoons.Id, Today.AddDays(1)));
        calendar.Reload();

        // This morning's hour and the afternoons of today, Thursday and Friday.
        var row = Assert.Single(calendar.Daily.ScheduledRows, row => row.BlockId == morning.Id);
        Assert.Equal(60 + (3 * 60), row.Coverage?.PendingMinutes);
    }
}
