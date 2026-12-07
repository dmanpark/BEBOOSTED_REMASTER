using System.Globalization;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// Log entries, a section's note and result format, and card attachments survive a write and
/// a read through the real repositories; the cascades are the database's own.
/// </summary>
public sealed class LogsAndAttachmentsRoundTripTests : IDisposable
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-11-30T09:00:00-08:00", CultureInfo.InvariantCulture);

    private readonly ResourceGroupFixture _f = new();
    private readonly SqliteProjectSectionRepository _sections;
    private readonly SqliteSectionItemRepository _items;
    private readonly SqliteLogEntryRepository _logs;
    private readonly SqliteItemAttachmentRepository _attachments;

    public LogsAndAttachmentsRoundTripTests()
    {
        _sections = new SqliteProjectSectionRepository(_f.Database.Factory);
        _items = new SqliteSectionItemRepository(_f.Database.Factory);
        _logs = new SqliteLogEntryRepository(_f.Database.Factory);
        _attachments = new SqliteItemAttachmentRepository(_f.Database.Factory);
    }

    private ProjectSection AddSection(SectionKind kind = SectionKind.Log, string title = "Load tests")
    {
        var section = ProjectSection.Create(_f.Project.Id, kind, title, null, 0, Now);
        _sections.Add(section);
        return section;
    }

    private SectionItem AddItem(ProjectSection section, string title = "Copper wire", int order = 0)
    {
        var item = SectionItem.Create(section.Id, title, order, Now);
        _items.Add(item);
        return item;
    }

    private Resource AddNote(string title = "Glue cure times")
    {
        var note = Resource.CreateNote(_f.File.Id, title, "Body", Now);
        _f.Resources.Add(note);
        return note;
    }

    [Fact]
    public void Section_RoundTripsItsNoteUnitAndDirection_AndUpdateWritesThem()
    {
        var section = AddSection();
        var plain = _sections.GetById(section.Id)!;
        Assert.Null(plain.NoteResourceId);
        Assert.Null(plain.ResultUnit);
        Assert.True(plain.HigherIsBetter);

        var note = AddNote();
        section.SetNoteResource(note.Id, Now.AddMinutes(1));
        section.SetResultFormat("kg", false, Now.AddMinutes(1));
        _sections.Update(section);

        var read = _sections.GetById(section.Id)!;
        Assert.Equal(note.Id, read.NoteResourceId);
        Assert.Equal("kg", read.ResultUnit);
        Assert.False(read.HigherIsBetter);
        Assert.Equal(note.Id, _sections.GetForProject(_f.Project.Id).Single().NoteResourceId);
        Assert.Equal("0", Column("project_sections", "higher_is_better", section.Id.ToString()));

        section.SetNoteResource(null, Now.AddMinutes(2));
        section.SetResultFormat(null, true, Now.AddMinutes(2));
        _sections.Update(section);

        read = _sections.GetById(section.Id)!;
        Assert.Null(read.NoteResourceId);
        Assert.Null(read.ResultUnit);
        Assert.True(read.HigherIsBetter);
    }

    [Fact]
    public void DeletingTheNoteCard_ClearsTheSectionsNote_AndKeepsTheSection()
    {
        var section = AddSection(SectionKind.Writing, "Story");
        var note = AddNote();
        section.SetNoteResource(note.Id, Now.AddMinutes(1));
        _sections.Update(section);

        _f.Resources.Delete(note.Id);

        var read = _sections.GetById(section.Id)!;
        Assert.Null(read.NoteResourceId);
        Assert.Equal("Story", read.Title);
    }

    [Fact]
    public void LogEntry_RoundTripsEveryField_AndListsNewestFirst()
    {
        var section = AddSection();
        var older = LogEntry.Create(section.Id, new DateOnly(2026, 11, 20), "Run 1", 28.5, "Cracked", Now);
        var newer = LogEntry.Create(section.Id, new DateOnly(2026, 11, 24), "Run 2", null, null, Now.AddMinutes(1));
        var sameDayLater = LogEntry.Create(section.Id, new DateOnly(2026, 11, 24), "Run 3", 31, null, Now.AddMinutes(2));
        _logs.Add(older);
        _logs.Add(newer);
        _logs.Add(sameDayLater);

        var read = _logs.GetById(older.Id)!;

        Assert.Equal(section.Id, read.SectionId);
        Assert.Equal(new DateOnly(2026, 11, 20), read.LoggedOn);
        Assert.Equal("Run 1", read.Title);
        Assert.Equal(28.5, read.Result);
        Assert.Equal("Cracked", read.Note);
        Assert.Equal(Now, read.CreatedAt);
        Assert.Equal(Now, read.ModifiedAt);
        var plain = _logs.GetById(newer.Id)!;
        Assert.Null(plain.Result);
        Assert.Null(plain.Note);
        Assert.Equal([sameDayLater.Id, newer.Id, older.Id], _logs.GetForSection(section.Id).Select(e => e.Id));
        Assert.Equal("2026-11-20", Column("log_entries", "logged_on", older.Id.ToString()));
    }

    [Fact]
    public void LogEntry_UpdateWritesTheChanges_AndAMissingEntryFails()
    {
        var section = AddSection();
        var entry = LogEntry.Create(section.Id, new DateOnly(2026, 11, 20), "Run 1", 28.5, "Cracked", Now);
        _logs.Add(entry);

        entry.Rename("Run 1b", Now.AddMinutes(1));
        entry.SetLoggedOn(new DateOnly(2026, 11, 21), Now.AddMinutes(1));
        entry.SetResult(null, Now.AddMinutes(1));
        entry.SetNote(null, Now.AddMinutes(1));
        _logs.Update(entry);

        var read = _logs.GetById(entry.Id)!;
        Assert.Equal("Run 1b", read.Title);
        Assert.Equal(new DateOnly(2026, 11, 21), read.LoggedOn);
        Assert.Null(read.Result);
        Assert.Null(read.Note);
        Assert.Equal(Now.AddMinutes(1), read.ModifiedAt);

        var ghost = LogEntry.Create(section.Id, new DateOnly(2026, 11, 20), "Ghost", null, null, Now);
        var error = Assert.Throws<DomainException>(() => _logs.Update(ghost));
        Assert.Equal("That entry no longer exists.", error.Message);
    }

    [Fact]
    public void LogEntry_DeleteRemovesOnlyThatEntry_AndDeletingTheSectionRemovesItsEntries()
    {
        var section = AddSection();
        var survivor = AddSection(title: "Backtests");
        var a = LogEntry.Create(section.Id, new DateOnly(2026, 11, 20), "Run 1", 1, null, Now);
        var b = LogEntry.Create(section.Id, new DateOnly(2026, 11, 21), "Run 2", 2, null, Now);
        var kept = LogEntry.Create(survivor.Id, new DateOnly(2026, 11, 21), "Test", 3, null, Now);
        _logs.Add(a);
        _logs.Add(b);
        _logs.Add(kept);

        _logs.Delete(a.Id);
        Assert.Null(_logs.GetById(a.Id));
        Assert.NotNull(_logs.GetById(b.Id));

        _sections.Delete(section.Id);

        Assert.Null(_logs.GetById(b.Id));
        Assert.NotNull(_logs.GetById(kept.Id));
    }

    [Fact]
    public void Attachments_RoundTripInOrder_PerItem()
    {
        var item = AddItem(AddSection(SectionKind.Tracker, "Parts"));
        var other = AddItem(_sections.GetForProject(_f.Project.Id).Single(), "Pliers", 1);
        var first = AddNote("Spec sheet");
        var second = AddNote("Wiring");
        _attachments.Add(new ItemAttachment(item.Id, second.Id, 1));
        _attachments.Add(new ItemAttachment(item.Id, first.Id, 0));
        _attachments.Add(new ItemAttachment(other.Id, first.Id, 0));

        var read = _attachments.GetForItem(item.Id);

        Assert.Equal([first.Id, second.Id], read.Select(a => a.ResourceId));
        Assert.Equal([0, 1], read.Select(a => a.SortOrder));
        Assert.All(read, a => Assert.Equal(item.Id, a.ItemId));
        Assert.Single(_attachments.GetForItem(other.Id));

        _attachments.Remove(item.Id, first.Id);

        Assert.Equal([second.Id], _attachments.GetForItem(item.Id).Select(a => a.ResourceId));
        Assert.Single(_attachments.GetForItem(other.Id));
    }

    [Fact]
    public void DeletingAnItem_DropsItsAttachments_AndDeletingACard_DropsItsAttachmentsEverywhere()
    {
        var section = AddSection(SectionKind.Tracker, "Parts");
        var item = AddItem(section);
        var other = AddItem(section, "Pliers", 1);
        var card = AddNote("Spec sheet");
        _attachments.Add(new ItemAttachment(item.Id, card.Id, 0));
        _attachments.Add(new ItemAttachment(other.Id, card.Id, 0));

        _items.Delete(item.Id);

        Assert.Empty(_attachments.GetForItem(item.Id));
        Assert.Single(_attachments.GetForItem(other.Id));
        Assert.NotNull(_f.Resources.GetById(card.Id));

        _f.Resources.Delete(card.Id);

        Assert.Empty(_attachments.GetForItem(other.Id));
    }

    private string? Column(string table, string column, string id)
    {
        using var connection = _f.Database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT CAST({column} AS TEXT) FROM {table} WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() as string;
    }

    public void Dispose() => _f.Dispose();
}
