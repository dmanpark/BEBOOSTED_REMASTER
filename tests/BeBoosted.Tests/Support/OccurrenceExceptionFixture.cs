using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Tasks;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Support;

/// <summary>
/// A real SQLite database with the calendar's repositories and a <see cref="CalendarService"/>
/// over them, for skipping and moving one occurrence. Real, not in memory, because what is
/// under test (the one transaction, the cascade, the foreign key) exists only in the database,
/// and an exception written outside the transaction passes on every in-memory rig.
/// The clock is pinned from local wall time, so every date below is the same day in any zone.
/// </summary>
public sealed class OccurrenceExceptionFixture : IDisposable, IClock
{
    /// <summary>Tuesday, November 10, 2026: today.</summary>
    public static readonly DateOnly Tuesday = new(2026, 11, 10);

    public OccurrenceExceptionFixture()
    {
        new MigrationRunner(Database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        Tasks = new SqliteTaskRepository(Database.Factory);
        Blocks = new SqliteCalendarBlockRepository(Database.Factory);
        Completions = new SqliteOccurrenceCompletionRepository(Database.Factory);
        Ledger = new SqliteSessionOutcomeLedger(Database.Factory);
        Notes = new SqliteSessionNoteRepository(Database.Factory);
        Exceptions = new SqliteOccurrenceExceptionRepository(Database.Factory);
        Service = CreateService();
    }

    public DateTimeOffset Now { get; set; } = new(Tuesday.ToDateTime(new TimeOnly(14, 10)));

    public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);

    public TempDatabase Database { get; } = new();

    public SqliteTaskRepository Tasks { get; }

    public SqliteCalendarBlockRepository Blocks { get; }

    public SqliteOccurrenceCompletionRepository Completions { get; }

    public SqliteSessionOutcomeLedger Ledger { get; }

    public SqliteSessionNoteRepository Notes { get; }

    public SqliteOccurrenceExceptionRepository Exceptions { get; }

    /// <summary>The service over the real transaction.</summary>
    public CalendarService Service { get; }

    /// <summary>A service over this database with a substituted transaction or exception store.</summary>
    public CalendarService CreateService(
        ICalendarMutations? mutations = null, IOccurrenceExceptionRepository? exceptions = null)
        => new(
            Blocks, Completions, mutations ?? new SqliteCalendarMutations(Database.Factory), Tasks, this,
            Notes, exceptions ?? Exceptions);

    public TaskItem AddTask(string title = "Stats HW", int? estimateMinutes = null)
    {
        var task = TaskItem.Create(
            title, Now,
            estimatedDuration: estimateMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null);
        Tasks.Add(task);
        return task;
    }

    /// <summary>A weekly series on <paramref name="days"/> from <paramref name="anchor"/>, on its own task.</summary>
    public CalendarBlock AddSeries(DateOnly anchor, TimeOnly start, TimeOnly end, params DayOfWeek[] days)
    {
        var session = CalendarBlock.CreateTaskSession(
            AddTask().Id, anchor, start, end, Now, RecurrenceRule.Weekly(1, days));
        Blocks.Add(session);
        return session;
    }

    public CalendarBlock AddOneOff(DateOnly date, TimeOnly start, TimeOnly end)
        => AddOneOff(AddTask(), date, start, end);

    /// <summary>A one-off session of <paramref name="task"/>.</summary>
    public CalendarBlock AddOneOff(TaskItem task, DateOnly date, TimeOnly start, TimeOnly end)
    {
        var session = CalendarBlock.CreateTaskSession(task.Id, date, start, end, Now);
        Blocks.Add(session);
        return session;
    }

    /// <summary>A synced, one-off event from another calendar at the given times.</summary>
    public CalendarBlock AddExternal(DateOnly date, TimeOnly start, TimeOnly end)
    {
        var external = CalendarBlock.Rehydrate(
            CalendarBlockId.New(), null, "Orchestra", date, start, end,
            BlockKind.ExternalEvent, null, "google", $"evt-{Guid.NewGuid():N}", 0, BlockOutcome.None, null, Now, Now);
        Blocks.Add(external);
        return external;
    }

    /// <summary>A synced event from another calendar, repeating when given a rule.</summary>
    public CalendarBlock AddExternal(DateOnly date, RecurrenceRule? recurrence = null)
    {
        var external = CalendarBlock.Rehydrate(
            CalendarBlockId.New(), null, "Orchestra", date, new TimeOnly(9, 0), new TimeOnly(10, 0),
            BlockKind.ExternalEvent, recurrence, "google", "evt-1", 0, BlockOutcome.None, null, Now, Now);
        Blocks.Add(external);
        return external;
    }

    /// <summary>Changes a session behind the service's back, as an older version of the app could have.</summary>
    public void Rewrite(CalendarBlock session, RecurrenceRule? recurrence)
    {
        session.SetRecurrence(recurrence, Now);
        Blocks.Update(session);
    }

    /// <summary>Every row in occurrence_exceptions, read past the repositories.</summary>
    public long ExceptionRowCount()
    {
        using var connection = Database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM occurrence_exceptions;";
        return (long)(command.ExecuteScalar() ?? 0L);
    }

    public void Dispose() => Database.Dispose();
}
