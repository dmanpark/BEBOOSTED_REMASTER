using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.Support;

/// <summary>
/// The in-memory exception store is as strict as SQLite's table, so a view-model test cannot
/// pass on something the app would refuse: the foreign key, a cascade that deletes for good,
/// and the order <c>GetBetween</c> returns.
/// </summary>
public sealed class InMemoryOccurrenceExceptionRepositoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 14, 10, 0, TimeSpan.FromHours(-8));
    private static readonly DateOnly Tuesday = new(2026, 11, 10);

    private readonly InMemoryCalendarBlockRepository _blocks = new();

    private CalendarBlock AddTuesdays(string? id = null)
    {
        var session = CalendarBlock.Rehydrate(
            id is null ? CalendarBlockId.New() : CalendarBlockId.Parse(id), TaskId.New(), null,
            Tuesday.AddDays(-21), new TimeOnly(16, 0), new TimeOnly(17, 0), BlockKind.TaskSession,
            RecurrenceRule.Weekly(1, DayOfWeek.Tuesday), CalendarBlock.LocalProvider, null, 0,
            BlockOutcome.None, null, Now, Now);
        _blocks.Add(session);
        return session;
    }

    [Fact]
    public void Upsert_ForASessionThatDoesNotExist_IsRefusedAsTheForeignKeyRefusesIt()
    {
        var store = new InMemoryOccurrenceExceptionRepository(_blocks);
        var neverAdded = CalendarBlock.CreateTaskSession(
            TaskId.New(), Tuesday, new TimeOnly(16, 0), new TimeOnly(17, 0), Now,
            RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));

        var error = Assert.Throws<SqliteException>(
            () => store.Upsert(OccurrenceException.Skip(neverAdded, Tuesday)));

        Assert.Equal(19, error.SqliteErrorCode);
        Assert.Empty(store.GetBetween(Tuesday, Tuesday));
    }

    [Fact]
    public void DeletingTheSession_RemovesItsExceptionsForGood()
    {
        var store = new InMemoryOccurrenceExceptionRepository(_blocks);
        var session = AddTuesdays();
        store.Upsert(OccurrenceException.Skip(session, Tuesday));

        _blocks.Delete(session.Id);
        _blocks.Add(session);

        Assert.Null(store.Get(session.Id, Tuesday));
        Assert.Empty(store.GetForBlock(session.Id));
        Assert.Empty(store.GetBetween(Tuesday, Tuesday));
    }

    [Fact]
    public void DeletingTheSessionThroughAWrappingRepository_RemovesItsExceptionsAtTheNextUse_ForGood()
    {
        var wrapper = new DelegatingBlocks(_blocks);
        var store = new InMemoryOccurrenceExceptionRepository(wrapper);
        var session = AddTuesdays();
        store.Upsert(OccurrenceException.Skip(session, Tuesday));

        wrapper.Delete(session.Id);

        Assert.Null(store.Get(session.Id, Tuesday));
        wrapper.Add(session);
        Assert.Null(store.Get(session.Id, Tuesday));
        Assert.Empty(store.GetForBlock(session.Id));
        Assert.Empty(store.GetBetween(Tuesday, Tuesday));
    }

    [Fact]
    public void GetBetween_OrdersByOriginalDate_ThenByBlockId()
    {
        var store = new InMemoryOccurrenceExceptionRepository(_blocks);
        var high = AddTuesdays("ffffffff-0000-0000-0000-000000000000");
        var low = AddTuesdays("00000000-0000-0000-0000-00000000000f");
        store.Upsert(OccurrenceException.Skip(high, Tuesday));
        store.Upsert(OccurrenceException.Skip(high, Tuesday.AddDays(-7)));
        store.Upsert(OccurrenceException.Skip(low, Tuesday));

        var between = store.GetBetween(Tuesday.AddDays(-7), Tuesday);

        Assert.Equal(
            new[] { (high.Id, Tuesday.AddDays(-7)), (low.Id, Tuesday), (high.Id, Tuesday) },
            between.Select(e => (e.BlockId, e.OccurrenceDate)).ToArray());
    }

    /// <summary>A block repository that wraps the in-memory one and announces no deletions, as the editor rigs' do.</summary>
    private sealed class DelegatingBlocks(InMemoryCalendarBlockRepository inner) : ICalendarBlockRepository
    {
        public void Add(CalendarBlock block) => inner.Add(block);

        public void Update(CalendarBlock block) => inner.Update(block);

        public void Delete(CalendarBlockId id) => inner.Delete(id);

        public CalendarBlock? GetById(CalendarBlockId id) => inner.GetById(id);

        public IReadOnlyList<CalendarBlock> GetAll() => inner.GetAll();

        public IReadOnlyList<CalendarBlock> GetCandidatesBetween(DateOnly from, DateOnly to)
            => inner.GetCandidatesBetween(from, to);

        public IReadOnlyList<CalendarBlock> GetForTask(TaskId taskId) => inner.GetForTask(taskId);

        public IReadOnlyList<CalendarBlock> GetElapsedWithoutOutcome(DateOnly today, TimeOnly now)
            => inner.GetElapsedWithoutOutcome(today, now);

        public IReadOnlySet<TaskId> GetTaskIdsWithPendingBlocks() => inner.GetTaskIdsWithPendingBlocks();
    }
}
