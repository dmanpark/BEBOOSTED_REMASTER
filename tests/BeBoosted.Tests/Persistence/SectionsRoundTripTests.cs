using System.Globalization;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// Sections, their items and a task's item link survive a write and a read through the real
/// repositories, and the cascades (project to sections to items, item to the task link) are
/// the database's own.
/// </summary>
public sealed class SectionsRoundTripTests : IDisposable
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-11-30T09:00:00-08:00", CultureInfo.InvariantCulture);

    private readonly ResourceGroupFixture _f = new();
    private readonly SqliteProjectSectionRepository _sections;
    private readonly SqliteSectionItemRepository _items;
    private readonly SqliteTaskRepository _tasks;

    public SectionsRoundTripTests()
    {
        _sections = new SqliteProjectSectionRepository(_f.Database.Factory);
        _items = new SqliteSectionItemRepository(_f.Database.Factory);
        _tasks = new SqliteTaskRepository(_f.Database.Factory);
    }

    private ProjectSection AddSection(string title = "Parts", int order = 0)
    {
        var section = ProjectSection.Create(_f.Project.Id, SectionKind.Tracker, title, "Qty", order, Now);
        _sections.Add(section);
        return section;
    }

    private SectionItem AddItem(ProjectSection section, string title = "Copper wire", int order = 0)
    {
        var item = SectionItem.Create(section.Id, title, order, Now);
        _items.Add(item);
        return item;
    }

    [Fact]
    public void Section_RoundTripsEveryField_AndListsInOrder()
    {
        var second = ProjectSection.Create(_f.Project.Id, SectionKind.Log, "Readings", null, 1, Now);
        var first = ProjectSection.Create(_f.Project.Id, SectionKind.Tracker, "Parts", "Qty", 0, Now.AddMinutes(1));
        _sections.Add(second);
        _sections.Add(first);

        var read = _sections.GetById(first.Id)!;

        Assert.Equal(_f.Project.Id, read.ProjectId);
        Assert.Equal(SectionKind.Tracker, read.Kind);
        Assert.Equal("Parts", read.Title);
        Assert.Equal("Qty", read.NumberLabel);
        Assert.Equal(0, read.SortOrder);
        Assert.Equal(Now.AddMinutes(1), read.CreatedAt);
        Assert.Equal(Now.AddMinutes(1), read.ModifiedAt);
        Assert.Null(_sections.GetById(second.Id)!.NumberLabel);
        Assert.Equal([first.Id, second.Id], _sections.GetForProject(_f.Project.Id).Select(s => s.Id));
        Assert.Equal("0", Column("project_sections", "kind", first.Id.ToString()));
        Assert.Equal("2", Column("project_sections", "kind", second.Id.ToString()));
    }

    [Fact]
    public void Section_UpdateWritesTheChanges_AndAMissingSectionFails()
    {
        var section = AddSection();

        section.Rename("Bill of materials", Now.AddMinutes(2));
        section.SetNumberLabel("HP", Now.AddMinutes(2));
        section.Reorder(3, Now.AddMinutes(2));
        _sections.Update(section);

        var read = _sections.GetById(section.Id)!;
        Assert.Equal("Bill of materials", read.Title);
        Assert.Equal("HP", read.NumberLabel);
        Assert.Equal(3, read.SortOrder);
        Assert.Equal(Now.AddMinutes(2), read.ModifiedAt);

        var ghost = ProjectSection.Create(_f.Project.Id, SectionKind.Tracker, "Ghost", null, 0, Now);
        var error = Assert.Throws<DomainException>(() => _sections.Update(ghost));
        Assert.Equal("That section no longer exists.", error.Message);
    }

    [Fact]
    public void Item_RoundTripsEveryField_AndListsInOrder()
    {
        var section = AddSection();
        var second = SectionItem.Create(section.Id, "Steel wire", 1, Now);
        _items.Add(second);
        var first = SectionItem.Create(section.Id, "Copper wire", 0, Now.AddMinutes(1));
        first.SetStatus(ItemStatus.Done, Now.AddMinutes(5));
        first.SetNumber(12.5, Now.AddMinutes(5));
        first.SetSpec("18 gauge", Now.AddMinutes(5));
        _items.Add(first);

        var read = _items.GetById(first.Id)!;

        Assert.Equal(section.Id, read.SectionId);
        Assert.Equal("Copper wire", read.Title);
        Assert.Equal(ItemStatus.Done, read.Status);
        Assert.Equal(12.5, read.Number);
        Assert.Equal("18 gauge", read.Spec);
        Assert.Equal(0, read.SortOrder);
        Assert.Equal(Now.AddMinutes(5), read.DoneAt);
        Assert.Equal(Now.AddMinutes(1), read.CreatedAt);
        Assert.Equal(Now.AddMinutes(5), read.ModifiedAt);
        var plain = _items.GetById(second.Id)!;
        Assert.Null(plain.Number);
        Assert.Null(plain.Spec);
        Assert.Null(plain.DoneAt);
        Assert.Equal([first.Id, second.Id], _items.GetForSection(section.Id).Select(i => i.Id));
        Assert.Equal("2", Column("section_items", "status", first.Id.ToString()));
    }

    [Fact]
    public void Item_UpdateWritesTheChanges_ClearsDoneAt_AndAMissingItemFails()
    {
        var item = AddItem(AddSection());
        item.SetStatus(ItemStatus.Done, Now.AddMinutes(1));
        item.SetNumber(2, Now.AddMinutes(1));
        _items.Update(item);
        Assert.Equal(Now.AddMinutes(1), _items.GetById(item.Id)!.DoneAt);

        item.SetStatus(ItemStatus.Dropped, Now.AddMinutes(2));
        item.SetNumber(null, Now.AddMinutes(2));
        _items.Update(item);

        var read = _items.GetById(item.Id)!;
        Assert.Equal(ItemStatus.Dropped, read.Status);
        Assert.Null(read.DoneAt);
        Assert.Null(read.Number);

        var ghost = SectionItem.Create(item.SectionId, "Ghost", 0, Now);
        var error = Assert.Throws<DomainException>(() => _items.Update(ghost));
        Assert.Equal("That item no longer exists.", error.Message);
    }

    [Fact]
    public void Task_RoundTripsItsLinkedItem()
    {
        var item = AddItem(AddSection());
        var task = TaskItem.Create("Order parts", Now, projectId: _f.Project.Id);
        task.LinkItem(item.Id, Now);
        _tasks.Add(task);

        Assert.Equal(item.Id, _tasks.GetById(task.Id)!.SectionItemId);
        Assert.Equal(item.Id, _tasks.GetAll().Single().SectionItemId);
        Assert.Equal(item.Id, _tasks.GetOpen().Single().SectionItemId);

        task.UnlinkItem(Now.AddMinutes(1));
        _tasks.Update(task);
        Assert.Null(_tasks.GetById(task.Id)!.SectionItemId);

        task.LinkItem(item.Id, Now.AddMinutes(2));
        _tasks.Update(task);
        Assert.Equal(item.Id, _tasks.GetById(task.Id)!.SectionItemId);
    }

    [Fact]
    public void DeletingAnItem_UnlinksItsTasks_AndDeletesNothingElse()
    {
        var section = AddSection();
        var item = AddItem(section);
        var other = AddItem(section, "Steel wire", 1);
        var task = TaskItem.Create("Order parts", Now, projectId: _f.Project.Id);
        task.LinkItem(item.Id, Now);
        _tasks.Add(task);
        var kept = TaskItem.Create("Cut wire", Now, projectId: _f.Project.Id);
        kept.LinkItem(other.Id, Now);
        _tasks.Add(kept);

        _items.Delete(item.Id);

        Assert.Null(_items.GetById(item.Id));
        var read = _tasks.GetById(task.Id)!;
        Assert.Null(read.SectionItemId);
        Assert.Equal(_f.Project.Id, read.ProjectId);
        Assert.Equal(Now, read.ModifiedAt);
        Assert.Equal(other.Id, _tasks.GetById(kept.Id)!.SectionItemId);
        Assert.NotNull(_items.GetById(other.Id));
        Assert.NotNull(_sections.GetById(section.Id));
    }

    [Fact]
    public void DeletingASection_DeletesItsItems_AndUnlinksTheirTasks()
    {
        var section = AddSection();
        var survivor = AddSection("Notes", 1);
        var item = AddItem(section);
        var safe = AddItem(survivor);
        var task = TaskItem.Create("Order parts", Now, projectId: _f.Project.Id);
        task.LinkItem(item.Id, Now);
        _tasks.Add(task);

        _sections.Delete(section.Id);

        Assert.Null(_sections.GetById(section.Id));
        Assert.Null(_items.GetById(item.Id));
        Assert.Null(_tasks.GetById(task.Id)!.SectionItemId);
        Assert.NotNull(_items.GetById(safe.Id));
        Assert.NotNull(_sections.GetById(survivor.Id));
    }

    [Fact]
    public void DeletingAProject_DeletesItsSectionsAndItems_AndUnlinksTheirTasks()
    {
        var section = AddSection();
        var item = AddItem(section);
        var task = TaskItem.Create("Order parts", Now);
        task.AssignToProject(_f.Project.Id, Now);
        task.LinkItem(item.Id, Now);
        _tasks.Add(task);

        _f.Projects.Delete(_f.Project.Id);

        Assert.Null(_sections.GetById(section.Id));
        Assert.Null(_items.GetById(item.Id));
        Assert.Empty(_sections.GetForProject(_f.Project.Id));
        Assert.Null(_tasks.GetById(task.Id)!.SectionItemId);
    }

    [Fact]
    public void SaveOrder_WritesEverySectionsAndItemsOrderAndModifiedTime()
    {
        var first = AddSection("Parts", 0);
        var second = AddSection("Mobs", 1);
        var a = AddItem(first, "Copper wire", 0);
        var b = AddItem(first, "Steel wire", 1);
        first.Reorder(1, Now.AddMinutes(3));
        second.Reorder(0, Now.AddMinutes(3));
        a.Reorder(1, Now.AddMinutes(3));
        b.Reorder(0, Now.AddMinutes(3));

        _sections.SaveOrder([first, second]);
        _items.SaveOrder([a, b]);

        Assert.Equal([second.Id, first.Id], _sections.GetForProject(_f.Project.Id).Select(s => s.Id));
        Assert.Equal([b.Id, a.Id], _items.GetForSection(first.Id).Select(i => i.Id));
        Assert.Equal(Now.AddMinutes(3), _sections.GetById(first.Id)!.ModifiedAt);
        Assert.Equal(Now.AddMinutes(3), _items.GetById(a.Id)!.ModifiedAt);
    }

    [Fact]
    public void SaveOrder_WithASectionThatNoLongerExists_WritesNone()
    {
        var kept = AddSection("Parts", 0);
        kept.Reorder(5, Now.AddMinutes(3));
        var ghost = ProjectSection.Create(_f.Project.Id, SectionKind.Tracker, "Ghost", null, 0, Now);

        var error = Assert.Throws<DomainException>(() => _sections.SaveOrder([kept, ghost]));

        Assert.Equal("That section no longer exists.", error.Message);
        Assert.Equal((0, Now), (_sections.GetById(kept.Id)!.SortOrder, _sections.GetById(kept.Id)!.ModifiedAt));
    }

    [Fact]
    public void SaveOrder_WithAnItemThatNoLongerExists_WritesNone()
    {
        var section = AddSection();
        var kept = AddItem(section, "Copper wire", 0);
        kept.Reorder(5, Now.AddMinutes(3));
        var ghost = SectionItem.Create(section.Id, "Ghost", 0, Now);

        var error = Assert.Throws<DomainException>(() => _items.SaveOrder([kept, ghost]));

        Assert.Equal("That item no longer exists.", error.Message);
        Assert.Equal((0, Now), (_items.GetById(kept.Id)!.SortOrder, _items.GetById(kept.Id)!.ModifiedAt));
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
