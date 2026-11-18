using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Calendar;

public sealed class SqliteSessionNoteRepositoryTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 14, 30, 0, TimeSpan.FromHours(-8));
    private static readonly DateOnly Date = new(2026, 11, 6);

    private readonly TempDatabase _database = new();
    private readonly SqliteTaskRepository _tasks;
    private readonly SqliteCalendarBlockRepository _blocks;
    private readonly SqliteSessionNoteRepository _notes;

    public SqliteSessionNoteRepositoryTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _tasks = new SqliteTaskRepository(_database.Factory);
        _blocks = new SqliteCalendarBlockRepository(_database.Factory);
        _notes = new SqliteSessionNoteRepository(_database.Factory);
    }

    [Fact]
    public void Upsert_RoundTripsEveryColumnThroughGetGetForBlockAndGetForTask()
    {
        var (task, block) = AddSession();
        var note = new SessionNote(block.Id, Date, "stopped at 2.3, the proof needs the lemma", Now.AddHours(2));

        _notes.Upsert(note);

        Assert.Equal(note, _notes.Get(block.Id, Date));
        Assert.Equal(note, Assert.Single(_notes.GetForBlock(block.Id)));
        Assert.Equal(note, Assert.Single(_notes.GetForTask(task.Id)));
    }

    [Fact]
    public void Upsert_ReplacesTheExistingNoteForTheSameBlockAndOccurrence()
    {
        var (_, block) = AddSession();
        _notes.Upsert(new SessionNote(block.Id, Date, "first", Now));
        var replacement = new SessionNote(block.Id, Date, "second", Now.AddHours(1));

        _notes.Upsert(replacement);

        Assert.Equal(replacement, Assert.Single(_notes.GetForBlock(block.Id)));
    }

    [Fact]
    public void Remove_DeletesOnlyTheRequestedOccurrence()
    {
        var (_, block) = AddSession();
        var otherDate = Date.AddDays(7);
        var kept = new SessionNote(block.Id, otherDate, "kept", Now);
        _notes.Upsert(new SessionNote(block.Id, Date, "removed", Now));
        _notes.Upsert(kept);

        _notes.Remove(block.Id, Date);

        Assert.Null(_notes.Get(block.Id, Date));
        Assert.Equal(kept, Assert.Single(_notes.GetForBlock(block.Id)));
    }

    [Fact]
    public void Remove_WhenNoNoteExists_DoesNothing()
    {
        var (_, block) = AddSession();

        _notes.Remove(block.Id, Date);

        Assert.Empty(_notes.GetForBlock(block.Id));
    }

    [Fact]
    public void Get_ReturnsNull_WhenThereIsNoNote()
    {
        var (_, block) = AddSession();

        Assert.Null(_notes.Get(block.Id, Date));
    }

    [Fact]
    public void GetForBlockAndGetForTask_ReturnOnlyTheirOwnNotes()
    {
        var (firstTask, firstBlock) = AddSession("First");
        var (secondTask, secondBlock) = AddSession("Second");
        var secondSession = AddBlock(firstTask.Id, Date.AddDays(1));
        var mine = new SessionNote(firstBlock.Id, Date, "mine", Now);
        var mineToo = new SessionNote(secondSession.Id, Date.AddDays(1), "mine too", Now);
        var theirs = new SessionNote(secondBlock.Id, Date, "theirs", Now);
        _notes.Upsert(mineToo);
        _notes.Upsert(theirs);
        _notes.Upsert(mine);

        Assert.Equal(mine, Assert.Single(_notes.GetForBlock(firstBlock.Id)));
        Assert.Equal(theirs, Assert.Single(_notes.GetForBlock(secondBlock.Id)));
        Assert.Equal([mine, mineToo], _notes.GetForTask(firstTask.Id));
        Assert.Equal(theirs, Assert.Single(_notes.GetForTask(secondTask.Id)));
    }

    [Fact]
    public void DeletingTheBlock_CascadesItsNotes()
    {
        var (task, block) = AddSession();
        _notes.Upsert(new SessionNote(block.Id, Date, "gone with the block", Now));

        _blocks.Delete(block.Id);

        Assert.Null(_notes.Get(block.Id, Date));
        Assert.Empty(_notes.GetForTask(task.Id));
    }

    private (TaskItem Task, CalendarBlock Block) AddSession(string title = "Research notes")
    {
        var task = TaskItem.Create(title, Now);
        _tasks.Add(task);
        return (task, AddBlock(task.Id, Date));
    }

    private CalendarBlock AddBlock(TaskId taskId, DateOnly date)
    {
        var block = CalendarBlock.CreateTaskSession(
            taskId, date, new TimeOnly(9, 0), new TimeOnly(10, 0), Now);
        _blocks.Add(block);
        return block;
    }

    public void Dispose() => _database.Dispose();
}
