using BeBoosted.Application.Calendar;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Projects;

/// <summary>
/// The completion offer's eligibility (Slice C, Task C6), through <see cref="SectionService.OfferFor"/>
/// against the real SQLite stack: after a task linked to an item is completed, and no other open
/// task links to that item, the item is offered unless it is already Done or Dropped. The check
/// reads only; no item's status ever changes on its own.
/// </summary>
public sealed class CompletionOfferTests : IDisposable
{
    private readonly ResourceGroupFixture _f = new();
    private readonly SqliteTaskRepository _tasks;
    private readonly CalendarService _calendar;
    private readonly SectionService _service;

    public CompletionOfferTests()
    {
        var factory = _f.Database.Factory;
        var sections = new SqliteProjectSectionRepository(factory);
        var items = new SqliteSectionItemRepository(factory);
        _tasks = new SqliteTaskRepository(factory);
        var blocks = new SqliteCalendarBlockRepository(factory);
        _calendar = new CalendarService(
            blocks, new SqliteOccurrenceCompletionRepository(factory), new SqliteCalendarMutations(factory),
            _tasks, _f, new SqliteSessionNoteRepository(factory), new SqliteOccurrenceExceptionRepository(factory),
            sectionItems: items, sections: sections);
        _service = new SectionService(
            _f.Projects, sections, items, _tasks, blocks, new SqliteSessionOutcomeLedger(factory), _f,
            new SqliteLogEntryRepository(factory), _f.Resources, _f.Files, new SqliteItemAttachmentRepository(factory));
    }

    private SectionItem Item(string title, SectionKind kind = SectionKind.Tracker, ItemStatus status = ItemStatus.Planned)
    {
        var section = _service.CreateSection(_f.Project.Id, kind, kind == SectionKind.Tracker ? "Mobs" : "Build steps", null);
        var item = _service.CreateItem(section.Id, title);
        return status == ItemStatus.Planned ? item : _service.SetItemStatus(item.Id, status);
    }

    private TaskItem OpenTask(string title, SectionItemId? itemId)
        => _calendar.CreateTask(new TaskDetailsRequest(title, _f.Project.Id, null, null, itemId));

    private TaskItem Completed(string title, SectionItemId? itemId)
    {
        var task = OpenTask(title, itemId);
        Assert.True(_calendar.CompleteTask(task.Id));
        return task;
    }

    [Fact]
    public void CompletingTheOnlyTaskLinkedToAnItem_OffersThatItem()
    {
        var crawler = Item("Spore Crawler", status: ItemStatus.InProgress);
        var sketch = Completed("Sketch the Spore Crawler", crawler.Id);

        var offer = _service.OfferFor(sketch.Id);

        Assert.Equal(
            new CompletionOffer(sketch.Id, "Sketch the Spore Crawler", crawler.Id, "Spore Crawler", SectionKind.Tracker),
            offer);
    }

    [Fact]
    public void AnotherOpenTaskLinkedToTheItem_MeansNoOffer()
    {
        var crawler = Item("Spore Crawler");
        OpenTask("Animate the Spore Crawler", crawler.Id);
        var sketch = Completed("Sketch the Spore Crawler", crawler.Id);

        Assert.Null(_service.OfferFor(sketch.Id));
    }

    [Fact]
    public void AnotherLinkedTask_ThatIsAlsoCompleted_StillLeavesTheOffer()
    {
        var crawler = Item("Spore Crawler");
        Completed("Animate the Spore Crawler", crawler.Id);
        var sketch = Completed("Sketch the Spore Crawler", crawler.Id);

        Assert.Equal(crawler.Id, _service.OfferFor(sketch.Id)?.ItemId);
    }

    [Theory]
    [InlineData(ItemStatus.Done)]
    [InlineData(ItemStatus.Dropped)]
    public void AnItemAlreadyDoneOrDropped_IsNotOffered(ItemStatus status)
    {
        var puffcap = Item("Puffcap", status: status);
        var sketch = Completed("Sketch the Puffcap", puffcap.Id);

        Assert.Null(_service.OfferFor(sketch.Id));
    }

    [Fact]
    public void ATaskWithNoItem_HasNoOffer()
    {
        var cutscene = Completed("Draft the opening cutscene", null);

        Assert.Null(_service.OfferFor(cutscene.Id));
    }

    /// <summary>Only a completion offers: the check asked of a task still open says nothing.</summary>
    [Fact]
    public void ATaskStillOpen_HasNoOffer()
    {
        var crawler = Item("Spore Crawler");
        var sketch = OpenTask("Sketch the Spore Crawler", crawler.Id);

        Assert.Null(_service.OfferFor(sketch.Id));
    }

    [Fact]
    public void ATaskThatNoLongerExists_HasNoOffer()
        => Assert.Null(_service.OfferFor(TaskId.New()));

    /// <summary>A Sequence step is offered as a step: its check is the Done status, unchecked here.</summary>
    [Fact]
    public void ASequenceStep_IsOfferedAsAStep_AndACheckedOneIsNot()
    {
        var frame = Item("Glue the frame", SectionKind.Sequence);
        var glue = Completed("Glue the bridge frame", frame.Id);

        Assert.Equal(SectionKind.Sequence, _service.OfferFor(glue.Id)?.Kind);

        _service.SetItemStatus(frame.Id, ItemStatus.Done);
        Assert.Null(_service.OfferFor(glue.Id));
    }

    /// <summary>The offer is the only bridge, and asking for it changes nothing: no item, no task.</summary>
    [Fact]
    public void AskingForTheOffer_WritesNothing()
    {
        var crawler = Item("Spore Crawler", status: ItemStatus.InProgress);
        var sketch = Completed("Sketch the Spore Crawler", crawler.Id);
        var before = DatabaseDump.Of(_f.Database.Factory);

        Assert.NotNull(_service.OfferFor(sketch.Id));

        Assert.Equal(before, DatabaseDump.Of(_f.Database.Factory));
    }

    public void Dispose() => _f.Dispose();
}
