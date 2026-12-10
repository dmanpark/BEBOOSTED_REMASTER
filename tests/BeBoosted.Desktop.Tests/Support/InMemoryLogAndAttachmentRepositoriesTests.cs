using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Desktop.Tests.Support;

/// <summary>
/// The in-memory log and attachment stores behave as the SQLite repositories and migration
/// 0024 do: a section's delete takes its entries, an item's or a card's delete takes its
/// attachment rows, a card's delete clears a section's note without touching the section,
/// and reads hand back detached copies.
/// </summary>
public sealed class InMemoryLogAndAttachmentRepositoriesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(-8));

    private readonly InMemoryProjectRepository _projects = new();
    private readonly InMemoryProjectSectionRepository _sections = new();
    private readonly InMemorySectionItemRepository _items = new();
    private readonly InMemoryLogEntryRepository _logs = new();
    private readonly InMemoryItemAttachmentRepository _attachments = new();
    private readonly InMemoryResourceRepository _resources = new();
    private readonly Project _bridge = Project.Create("Physics Bridge", "#5B8DEF", Now);

    public InMemoryLogAndAttachmentRepositoriesTests()
    {
        _projects.Sections = _sections;
        _sections.Items = _items;
        _sections.Logs = _logs;
        _items.Attachments = _attachments;
        _resources.Attachments = _attachments;
        _resources.Sections = _sections;
        _projects.Add(_bridge);
    }

    private ProjectSection AddSection(SectionKind kind = SectionKind.Log, string title = "Load tests")
    {
        var section = ProjectSection.Create(_bridge.Id, kind, title, null, 0, Now);
        _sections.Add(section);
        return section;
    }

    private SectionItem AddItem(ProjectSection section, string title = "Copper wire", int order = 0)
    {
        var item = SectionItem.Create(section.Id, title, order, Now);
        _items.Add(item);
        return item;
    }

    private Resource AddCard(string title = "Spec sheet")
    {
        var card = Resource.CreateNote(ProjectFileId.New(), title, "Body", Now);
        _resources.Add(card);
        return card;
    }

    [Fact]
    public void ASectionsNoteUnitAndDirection_RoundTrip_AsDetachedCopies()
    {
        var section = AddSection();
        var card = AddCard();
        section.SetNoteResource(card.Id, Now.AddMinutes(1));
        section.SetResultFormat("kg", false, Now.AddMinutes(1));
        _sections.Update(section);

        var read = _sections.GetById(section.Id)!;
        read.SetResultFormat("lb", true, Now.AddMinutes(2));

        Assert.Equal(card.Id, read.NoteResourceId);
        Assert.Equal("kg", _sections.GetById(section.Id)!.ResultUnit);
        Assert.False(_sections.GetById(section.Id)!.HigherIsBetter);
        Assert.Equal(card.Id, _sections.GetForProject(_bridge.Id).Single().NoteResourceId);
    }

    [Fact]
    public void LogEntries_ListNewestFirst_ForTheirOwnSectionOnly_AsDetachedCopies()
    {
        var section = AddSection();
        var other = AddSection(title: "Backtests");
        var older = LogEntry.Create(section.Id, new DateOnly(2026, 11, 20), "Run 1", 28.5, "Cracked", Now);
        var newer = LogEntry.Create(section.Id, new DateOnly(2026, 11, 24), "Run 2", null, null, Now);
        _logs.Add(older);
        _logs.Add(newer);
        _logs.Add(LogEntry.Create(other.Id, new DateOnly(2026, 11, 25), "Test", 1, null, Now));

        _logs.GetById(older.Id)!.Rename("Changed", Now.AddMinutes(1));
        older.SetResult(99, Now.AddMinutes(1));

        Assert.Equal([newer.Id, older.Id], _logs.GetForSection(section.Id).Select(e => e.Id));
        Assert.Equal("Run 1", _logs.GetById(older.Id)!.Title);
        Assert.Equal(28.5, _logs.GetById(older.Id)!.Result);
        Assert.Equal("Cracked", _logs.GetById(older.Id)!.Note);
    }

    [Fact]
    public void LogEntry_UpdateOfAMissingEntryFails_AndDeleteRemovesOnlyThatEntry()
    {
        var section = AddSection();
        var a = LogEntry.Create(section.Id, new DateOnly(2026, 11, 20), "Run 1", 1, null, Now);
        var b = LogEntry.Create(section.Id, new DateOnly(2026, 11, 21), "Run 2", 2, null, Now);
        _logs.Add(a);
        _logs.Add(b);
        var ghost = LogEntry.Create(section.Id, new DateOnly(2026, 11, 21), "Ghost", null, null, Now);

        var error = Assert.Throws<DomainException>(() => _logs.Update(ghost));
        _logs.Delete(a.Id);

        Assert.Equal("That entry no longer exists.", error.Message);
        Assert.Null(_logs.GetById(ghost.Id));
        Assert.Null(_logs.GetById(a.Id));
        Assert.NotNull(_logs.GetById(b.Id));
    }

    [Fact]
    public void DeletingASection_DeletesItsEntries_AndDeletingTheProject_DeletesThemToo()
    {
        var section = AddSection();
        var survivor = AddSection(title: "Backtests");
        var entry = LogEntry.Create(section.Id, new DateOnly(2026, 11, 20), "Run 1", 1, null, Now);
        var safe = LogEntry.Create(survivor.Id, new DateOnly(2026, 11, 20), "Test", 1, null, Now);
        _logs.Add(entry);
        _logs.Add(safe);

        _sections.Delete(section.Id);

        Assert.Null(_logs.GetById(entry.Id));
        Assert.NotNull(_logs.GetById(safe.Id));

        _projects.Delete(_bridge.Id);

        Assert.Null(_logs.GetById(safe.Id));
    }

    [Fact]
    public void Attachments_ListInOrderPerItem_AndRemoveTouchesOnlyThatRow()
    {
        var section = AddSection(SectionKind.Tracker, "Parts");
        var item = AddItem(section);
        var other = AddItem(section, "Pliers", 1);
        var first = AddCard("Spec sheet");
        var second = AddCard("Wiring");
        _attachments.Add(new ItemAttachment(item.Id, second.Id, 1));
        _attachments.Add(new ItemAttachment(item.Id, first.Id, 0));
        _attachments.Add(new ItemAttachment(other.Id, first.Id, 0));

        Assert.Equal([first.Id, second.Id], _attachments.GetForItem(item.Id).Select(a => a.ResourceId));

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
        var card = AddCard();
        _attachments.Add(new ItemAttachment(item.Id, card.Id, 0));
        _attachments.Add(new ItemAttachment(other.Id, card.Id, 0));

        _items.Delete(item.Id);

        Assert.Empty(_attachments.GetForItem(item.Id));
        Assert.Single(_attachments.GetForItem(other.Id));
        Assert.NotNull(_resources.GetById(card.Id));

        _resources.Delete(card.Id);

        Assert.Empty(_attachments.GetForItem(other.Id));
    }

    [Fact]
    public void DeletingASection_DropsItsItemsAttachments()
    {
        var section = AddSection(SectionKind.Tracker, "Parts");
        var item = AddItem(section);
        var card = AddCard();
        _attachments.Add(new ItemAttachment(item.Id, card.Id, 0));

        _sections.Delete(section.Id);

        Assert.Empty(_attachments.GetForItem(item.Id));
        Assert.NotNull(_resources.GetById(card.Id));
    }

    [Fact]
    public void DeletingTheNoteCard_ClearsTheSectionsNote_AndLeavesTheRestOfTheSectionAlone()
    {
        var section = AddSection(SectionKind.Writing, "Story");
        var card = AddCard("Story");
        section.SetNoteResource(card.Id, Now.AddMinutes(1));
        _sections.Update(section);

        _resources.Delete(card.Id);

        var read = _sections.GetById(section.Id)!;
        Assert.Null(read.NoteResourceId);
        Assert.Equal("Story", read.Title);
        Assert.Equal(Now.AddMinutes(1), read.ModifiedAt);
    }
    [Fact]
    public void TheSharedShell_WiresTheLogAndAttachmentCascades()
    {
        var sections = new InMemoryProjectSectionRepository();
        var items = new InMemorySectionItemRepository();
        var resources = new InMemoryResourceRepository();
        var shell = TestShell.Create(sections: sections, sectionItems: items, resources: resources);
        var service = TestShell.SectionServiceOf(shell);
        var project = TestShell.ProjectServiceOf(shell).CreateProject("Physics Bridge");
        var log = service.CreateSection(project.Id, SectionKind.Log, "Load tests", null);
        var tracker = service.CreateSection(project.Id, SectionKind.Tracker, "Materials", null);
        var item = service.CreateItem(tracker.Id, "Balsa strips");
        var card = AddCard();
        var kept = AddCard("Grading rubric");

        Assert.NotNull(sections.Logs);
        Assert.NotNull(items.Attachments);
        Assert.Same(items.Attachments, resources.Attachments);
        Assert.Same(sections, resources.Sections);

        sections.Logs.Add(LogEntry.Create(log.Id, new DateOnly(2026, 11, 20), "Run 1", 28.5, null, Now));
        items.Attachments.Add(new ItemAttachment(item.Id, card.Id, 0));
        items.Attachments.Add(new ItemAttachment(item.Id, kept.Id, 1));
        resources.Add(card);
        resources.Delete(card.Id);
        Assert.Equal([kept.Id], items.Attachments.GetForItem(item.Id).Select(a => a.ResourceId));

        service.DeleteSection(log.Id);
        service.DeleteItem(item.Id);

        Assert.Empty(sections.Logs.GetForSection(log.Id));
        Assert.Empty(items.Attachments.GetForItem(item.Id));
    }
}
