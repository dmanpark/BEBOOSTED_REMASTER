using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Tests.Support;

/// <summary>
/// The in-memory area store behaves as SqliteAreaRepository and the 0022 foreign key do:
/// deleting an area clears its projects' area and touches nothing else, a write of the order
/// is all or nothing, and reads hand back detached copies.
/// </summary>
public sealed class InMemoryAreaRepositoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(-8));

    private readonly InMemoryProjectRepository _projects = new();
    private readonly InMemoryAreaRepository _areas;

    public InMemoryAreaRepositoryTests() => _areas = new InMemoryAreaRepository { Projects = _projects };

    [Fact]
    public void DeletingAnArea_ClearsItsProjectsArea_AndKeepsEverythingElse()
    {
        var school = Area.Create("School", 0, Now);
        var personal = Area.Create("Personal", 1, Now);
        _areas.Add(school);
        _areas.Add(personal);
        var bridge = Project.Create("Physics Bridge", "#5B8DEF", Now);
        bridge.MoveToArea(school.Id, Now);
        bridge.SetStatus(ProjectStatus.Paused, Now);
        var stockBot = Project.Create("Stock Bot", "#7B8FA6", Now);
        stockBot.MoveToArea(personal.Id, Now);
        _projects.Add(bridge);
        _projects.Add(stockBot);

        _areas.Delete(school.Id);

        Assert.Null(_areas.GetById(school.Id));
        var freed = _projects.GetById(bridge.Id)!;
        Assert.Null(freed.AreaId);
        Assert.Equal(ProjectStatus.Paused, freed.Status);
        Assert.Equal(Now, freed.ModifiedAt);
        Assert.Equal(personal.Id, _projects.GetById(stockBot.Id)!.AreaId);
    }

    [Fact]
    public void SaveOrder_WithAMissingArea_WritesNothing()
    {
        var school = Area.Create("School", 0, Now);
        var personal = Area.Create("Personal", 1, Now);
        _areas.Add(school);
        _areas.Add(personal);

        personal.Reorder(0, Now.AddMinutes(1));
        Assert.Throws<DomainException>(() => _areas.SaveOrder([personal, Area.Create("Ghost", 1, Now)]));

        Assert.Equal(["School", "Personal"], _areas.GetAll().Select(a => a.Name));
    }

    [Fact]
    public void Reads_AreDetachedCopies()
    {
        var school = Area.Create("School", 0, Now);
        _areas.Add(school);

        school.Rename("Studies", Now.AddMinutes(1));
        _areas.GetById(school.Id)!.Rename("Work", Now.AddMinutes(2));

        Assert.Equal("School", _areas.GetById(school.Id)!.Name);
    }
}
