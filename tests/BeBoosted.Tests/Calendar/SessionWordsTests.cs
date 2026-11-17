using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Calendar;

/// <summary>
/// H7, the owner's D5: "block" is internal vocabulary, so the calendar's refusals that a person
/// reads say "session" (the plain-copy pattern). The refusals elsewhere already have tests that pin
/// their words; these are the ones that had none. On SQLite, as the app runs.
/// </summary>
public sealed class SessionWordsTests : IDisposable
{
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; } = new(2026, 8, 11, 14, 10, 0, TimeSpan.FromHours(-7));

        public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);
    }

    /// <summary>The store's own mutations, after <c>Before</c> has run: a change made elsewhere just before.</summary>
    private sealed class ChangedJustBefore(ICalendarMutations inner) : ICalendarMutations
    {
        public Action? Before { get; set; }

        public void Execute(
            Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
                IPlanningProposalRepository, ISessionOutcomeLedger, ISessionNoteRepository,
                IOccurrenceExceptionRepository> mutation)
        {
            Before?.Invoke();
            Before = null;
            inner.Execute(mutation);
        }
    }

    private static readonly DateOnly Friday = new(2026, 8, 14);

    private readonly TempDatabase _database = new();
    private readonly FixedClock _clock = new();
    private readonly SqliteTaskRepository _tasks;
    private readonly SqliteCalendarBlockRepository _blocks;
    private readonly ChangedJustBefore _mutations;
    private readonly CalendarService _service;

    public SessionWordsTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _tasks = new SqliteTaskRepository(_database.Factory);
        _blocks = new SqliteCalendarBlockRepository(_database.Factory);
        _mutations = new ChangedJustBefore(new SqliteCalendarMutations(_database.Factory));
        _service = new CalendarService(
            _blocks, new SqliteOccurrenceCompletionRepository(_database.Factory), _mutations, _tasks, _clock,
            new SqliteSessionNoteRepository(_database.Factory),
            new SqliteOccurrenceExceptionRepository(_database.Factory));
    }

    public void Dispose() => _database.Dispose();

    private TaskItem AddTask(string title)
    {
        var task = TaskItem.Create(title, _clock.Now, estimatedDuration: TimeSpan.FromMinutes(60));
        _tasks.Add(task);
        return task;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-15)]
    public void SchedulingASessionWithNoLength_IsRefusedInSessionsWords(int minutes)
    {
        var task = AddTask("Essay");

        var refusal = Assert.Throws<DomainException>(
            () => _service.ScheduleTask(task.Id, Friday, new TimeOnly(9, 0), TimeSpan.FromMinutes(minutes)));

        Assert.Equal("A session needs a positive duration.", refusal.Message);
        Assert.Empty(_blocks.GetForTask(task.Id));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-15)]
    public void ReschedulingASessionToNoLength_IsRefusedInSessionsWords(int minutes)
    {
        var task = AddTask("Essay");
        var session = _service.ScheduleTask(task.Id, Friday, new TimeOnly(9, 0));

        var refusal = Assert.Throws<DomainException>(
            () => _service.RescheduleSession(session.Id, Friday, new TimeOnly(11, 0), TimeSpan.FromMinutes(minutes)));

        Assert.Equal("A session needs a positive duration.", refusal.Message);
        Assert.Equal(new TimeOnly(9, 0), _blocks.GetById(session.Id)?.StartTime);
    }

    /// <summary>Gone between the read before the transaction and the read inside it.</summary>
    [Fact]
    public void UnschedulingASessionRemovedJustBefore_IsRefusedInSessionsWords()
    {
        var task = AddTask("Essay");
        var session = _service.ScheduleTask(task.Id, Friday, new TimeOnly(9, 0));
        _mutations.Before = () => _blocks.Delete(session.Id);

        var refusal = Assert.Throws<DomainException>(() => _service.UnscheduleSession(session.Id));

        Assert.Equal($"Calendar session {session.Id} no longer exists.", refusal.Message);
    }

    [Fact]
    public void TheStore_UpdatingASessionThatIsGone_RefusesInSessionsWords()
    {
        var gone = CalendarBlock.CreateTaskSession(
            AddTask("Essay").Id, Friday, new TimeOnly(9, 0), new TimeOnly(10, 0), _clock.Now);

        var refusal = Assert.Throws<DomainException>(() => _blocks.Update(gone));

        Assert.Equal($"Calendar session {gone.Id} no longer exists.", refusal.Message);
    }
}
