using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Support;

/// <summary>
/// The in-memory section stores behave as the SQLite repositories and migration 0023 do:
/// a project's delete takes its sections and items, a section's delete takes its items, an
/// item's delete unlinks its tasks and touches nothing else about them, and reads hand back
/// detached copies.
/// </summary>
public sealed class InMemorySectionRepositoriesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(-8));

    private readonly InMemoryTaskRepository _tasks = new();
    private readonly InMemoryProjectRepository _projects = new();
    private readonly InMemoryProjectSectionRepository _sections = new();
    private readonly InMemorySectionItemRepository _items = new();
    private readonly Project _bridge = Project.Create("Physics Bridge", "#5B8DEF", Now);

    public InMemorySectionRepositoriesTests()
    {
        _projects.Sections = _sections;
        _sections.Items = _items;
        _items.Tasks = _tasks;
        _projects.Add(_bridge);
    }

    private ProjectSection AddSection(string title = "Parts", int order = 0)
    {
        var section = ProjectSection.Create(_bridge.Id, SectionKind.Tracker, title, "Qty", order, Now);
        _sections.Add(section);
        return section;
    }

    private SectionItem AddItem(ProjectSection section, string title = "Copper wire", int order = 0)
    {
        var item = SectionItem.Create(section.Id, title, order, Now);
        _items.Add(item);
        return item;
    }

    private TaskItem AddLinkedTask(SectionItem item, string title = "Order parts")
    {
        var task = TaskItem.Create(title, Now, projectId: _bridge.Id);
        task.LinkItem(item.Id, Now);
        _tasks.Add(task);
        return task;
    }

    [Fact]
    public void ReadsHandBackDetachedCopies()
    {
        var section = AddSection();
        var item = AddItem(section);

        _sections.GetById(section.Id)!.Rename("Changed", Now.AddMinutes(1));
        _items.GetById(item.Id)!.SetStatus(ItemStatus.Done, Now.AddMinutes(1));
        item.SetNumber(9, Now.AddMinutes(1));

        Assert.Equal("Parts", _sections.GetById(section.Id)!.Title);
        Assert.Equal(ItemStatus.Planned, _items.GetById(item.Id)!.Status);
        Assert.Null(_items.GetById(item.Id)!.Number);
    }

    [Fact]
    public void Lists_AreInDisplayOrder_ForTheirOwnParentOnly()
    {
        var second = AddSection("Tools", 1);
        var first = AddSection("Parts", 0);
        var elsewhere = Project.Create("Garden", "#5B8DEF", Now);
        _projects.Add(elsewhere);
        _sections.Add(ProjectSection.Create(elsewhere.Id, SectionKind.Tracker, "Beds", null, 0, Now));
        var late = AddItem(first, "Steel wire", 1);
        var early = AddItem(first, "Copper wire", 0);
        AddItem(second, "Pliers", 0);

        Assert.Equal([first.Id, second.Id], _sections.GetForProject(_bridge.Id).Select(s => s.Id));
        Assert.Equal([early.Id, late.Id], _items.GetForSection(first.Id).Select(i => i.Id));
    }

    [Fact]
    public void Update_OfAMissingSectionOrItem_Fails()
    {
        var section = AddSection();
        var ghostSection = ProjectSection.Create(_bridge.Id, SectionKind.Tracker, "Ghost", null, 0, Now);
        var ghostItem = SectionItem.Create(section.Id, "Ghost", 0, Now);

        Assert.Equal(
            "That section no longer exists.",
            Assert.Throws<DomainException>(() => _sections.Update(ghostSection)).Message);
        Assert.Equal(
            "That item no longer exists.",
            Assert.Throws<DomainException>(() => _items.Update(ghostItem)).Message);
        Assert.Null(_sections.GetById(ghostSection.Id));
        Assert.Null(_items.GetById(ghostItem.Id));
    }

    [Fact]
    public void SaveOrder_WritesTheOrder_OrWithAMissingRowWritesNone()
    {
        var first = AddSection("Parts", 0);
        var item = AddItem(first, "Copper wire", 0);
        first.Reorder(2, Now.AddMinutes(1));
        item.Reorder(2, Now.AddMinutes(1));
        _sections.SaveOrder([first]);
        _items.SaveOrder([item]);
        Assert.Equal(2, _sections.GetById(first.Id)!.SortOrder);
        Assert.Equal(2, _items.GetById(item.Id)!.SortOrder);

        first.Reorder(4, Now.AddMinutes(2));
        item.Reorder(4, Now.AddMinutes(2));
        var ghostSection = ProjectSection.Create(_bridge.Id, SectionKind.Tracker, "Ghost", null, 0, Now);
        var ghostItem = SectionItem.Create(first.Id, "Ghost", 0, Now);

        Assert.Equal(
            "That section no longer exists.",
            Assert.Throws<DomainException>(() => _sections.SaveOrder([first, ghostSection])).Message);
        Assert.Equal(
            "That item no longer exists.",
            Assert.Throws<DomainException>(() => _items.SaveOrder([item, ghostItem])).Message);
        Assert.Equal(2, _sections.GetById(first.Id)!.SortOrder);
        Assert.Equal(2, _items.GetById(item.Id)!.SortOrder);
        Assert.Null(_sections.GetById(ghostSection.Id));
        Assert.Null(_items.GetById(ghostItem.Id));
    }

    [Fact]
    public void DeletingAnItem_UnlinksItsTasks_AndKeepsEverythingElse()
    {
        var section = AddSection();
        var item = AddItem(section);
        var other = AddItem(section, "Steel wire", 1);
        var task = AddLinkedTask(item);
        var kept = AddLinkedTask(other, "Cut wire");

        _items.Delete(item.Id);

        Assert.Null(_items.GetById(item.Id));
        var read = _tasks.GetById(task.Id)!;
        Assert.Null(read.SectionItemId);
        Assert.Equal(_bridge.Id, read.ProjectId);
        Assert.Equal(Now, read.ModifiedAt);
        Assert.Equal("Order parts", read.Title);
        Assert.Equal(other.Id, _tasks.GetById(kept.Id)!.SectionItemId);
        Assert.NotNull(_items.GetById(other.Id));
        Assert.NotNull(_sections.GetById(section.Id));
    }

    [Fact]
    public void DeletingASection_DeletesItsItems_UnlinksTheirTasks_AndKeepsOtherSections()
    {
        var section = AddSection();
        var survivor = AddSection("Tools", 1);
        var item = AddItem(section);
        var safe = AddItem(survivor, "Pliers");
        var task = AddLinkedTask(item);

        _sections.Delete(section.Id);

        Assert.Null(_sections.GetById(section.Id));
        Assert.Null(_items.GetById(item.Id));
        Assert.Null(_tasks.GetById(task.Id)!.SectionItemId);
        Assert.NotNull(_sections.GetById(survivor.Id));
        Assert.NotNull(_items.GetById(safe.Id));
    }

    [Fact]
    public void DeletingAProject_DeletesItsSectionsAndItems_AndUnlinksTheirTasks()
    {
        var section = AddSection();
        var item = AddItem(section);
        var task = AddLinkedTask(item);

        _projects.Delete(_bridge.Id);

        Assert.Empty(_sections.GetForProject(_bridge.Id));
        Assert.Null(_sections.GetById(section.Id));
        Assert.Null(_items.GetById(item.Id));
        Assert.Null(_tasks.GetById(task.Id)!.SectionItemId);
    }
}
