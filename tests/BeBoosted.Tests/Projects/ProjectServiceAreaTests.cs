using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Projects;

/// <summary>
/// Areas (create, rename, reorder, delete) and a project's area, status and target date,
/// through <see cref="ProjectService"/> against the real SQLite stack.
/// </summary>
public sealed class ProjectServiceAreaTests : IDisposable
{
    private readonly ResourceGroupFixture _f = new();
    private readonly SqliteAreaRepository _areas;
    private readonly ProjectService _service;

    public ProjectServiceAreaTests()
    {
        _areas = new SqliteAreaRepository(_f.Database.Factory);
        _service = _f.CreateService();
    }

    private string[] AreaNames() => [.. _service.GetAreas().Select(a => a.Name)];

    // ---- Areas ----

    [Fact]
    public void CreateArea_AddsItAfterTheLastArea()
    {
        var school = _service.CreateArea("  School ");
        var personal = _service.CreateArea("Personal");

        Assert.Equal("School", school.Name);
        Assert.Equal(["School", "Personal"], AreaNames());
        Assert.True(_areas.GetById(personal.Id)!.SortOrder > _areas.GetById(school.Id)!.SortOrder);
    }

    [Fact]
    public void CreateArea_WithABlankName_WritesNothing()
    {
        var error = Assert.Throws<DomainException>(() => _service.CreateArea("   "));

        Assert.Equal("An area needs a name.", error.Message);
        Assert.Empty(_areas.GetAll());
    }

    [Fact]
    public void RenameArea_SavesTheTrimmedName()
    {
        var area = _service.CreateArea("School");

        var renamed = _service.RenameArea(area.Id, " Studies ");

        Assert.Equal("Studies", renamed.Name);
        Assert.Equal("Studies", _areas.GetById(area.Id)!.Name);
    }

    [Fact]
    public void RenameArea_ThatNoLongerExists_SaysSo()
    {
        var error = Assert.Throws<DomainException>(() => _service.RenameArea(AreaId.New(), "Studies"));

        Assert.Equal("That area no longer exists.", error.Message);
    }

    [Fact]
    public void MoveAreaDown_SwapsItWithTheNextArea()
    {
        var school = _service.CreateArea("School");
        _service.CreateArea("Personal");
        _service.CreateArea("Work");

        _service.MoveAreaDown(school.Id);

        Assert.Equal(["Personal", "School", "Work"], AreaNames());
    }

    [Fact]
    public void MoveAreaUp_SwapsItWithThePreviousArea()
    {
        _service.CreateArea("School");
        _service.CreateArea("Personal");
        var work = _service.CreateArea("Work");

        _service.MoveAreaUp(work.Id);

        Assert.Equal(["School", "Work", "Personal"], AreaNames());
    }

    [Fact]
    public void MovingAnAreaPastEitherEnd_ChangesNothing()
    {
        var school = _service.CreateArea("School");
        _service.CreateArea("Personal");
        var work = _service.CreateArea("Work");
        var before = _service.GetAreas().Select(a => (a.Name, a.SortOrder, a.ModifiedAt)).ToList();
        _f.Now = _f.Now.AddMinutes(5);

        _service.MoveAreaUp(school.Id);
        Assert.Equal(before, _service.GetAreas().Select(a => (a.Name, a.SortOrder, a.ModifiedAt)));

        _service.MoveAreaDown(work.Id);
        Assert.Equal(before, _service.GetAreas().Select(a => (a.Name, a.SortOrder, a.ModifiedAt)));
    }

    [Fact]
    public void MovingAnArea_ThatNoLongerExists_SaysSo()
    {
        _service.CreateArea("School");

        var error = Assert.Throws<DomainException>(() => _service.MoveAreaDown(AreaId.New()));

        Assert.Equal("That area no longer exists.", error.Message);
    }

    [Fact]
    public void DeleteArea_MovesItsProjectsToNoArea_AndDeletesNothingElse()
    {
        var school = _service.CreateArea("School");
        var personal = _service.CreateArea("Personal");
        var other = _service.CreateProject("Garden Plan");
        _service.MoveProjectToArea(_f.Project.Id, school.Id);
        _service.MoveProjectToArea(other.Id, personal.Id);
        _service.SetProjectStatus(_f.Project.Id, ProjectStatus.Paused);
        var tasks = new SqliteTaskRepository(_f.Database.Factory);
        var task = TaskItem.Create("Read chapter 3", _f.Now, projectId: _f.Project.Id);
        tasks.Add(task);

        _service.DeleteArea(school.Id);

        Assert.Equal(["Personal"], AreaNames());
        var freed = _f.Projects.GetById(_f.Project.Id)!;
        Assert.Null(freed.AreaId);
        Assert.Equal(ProjectStatus.Paused, freed.Status);
        Assert.Equal(personal.Id, _f.Projects.GetById(other.Id)!.AreaId);
        Assert.NotNull(_f.Files.GetById(_f.File.Id));
        Assert.Equal(_f.Project.Id, tasks.GetById(task.Id)!.ProjectId);
    }

    [Fact]
    public void DeleteArea_ThatNoLongerExists_SaysSo()
    {
        var error = Assert.Throws<DomainException>(() => _service.DeleteArea(AreaId.New()));

        Assert.Equal("That area no longer exists.", error.Message);
    }

    // ---- A project's area, status and target date ----

    [Fact]
    public void MoveProjectToArea_SetsAndClearsTheArea()
    {
        var school = _service.CreateArea("School");

        _service.MoveProjectToArea(_f.Project.Id, school.Id);
        Assert.Equal(school.Id, _f.Projects.GetById(_f.Project.Id)!.AreaId);

        _service.MoveProjectToArea(_f.Project.Id, null);
        Assert.Null(_f.Projects.GetById(_f.Project.Id)!.AreaId);
    }

    [Fact]
    public void MoveProjectToArea_ThatNoLongerExists_SaysSo_AndKeepsTheProjectWhereItWas()
    {
        var school = _service.CreateArea("School");
        _service.MoveProjectToArea(_f.Project.Id, school.Id);

        var error = Assert.Throws<DomainException>(
            () => _service.MoveProjectToArea(_f.Project.Id, AreaId.New()));

        Assert.Equal("That area no longer exists.", error.Message);
        Assert.Equal(school.Id, _f.Projects.GetById(_f.Project.Id)!.AreaId);
    }

    [Fact]
    public void SetProjectStatus_IsSaved()
    {
        _service.SetProjectStatus(_f.Project.Id, ProjectStatus.Paused);

        Assert.Equal(ProjectStatus.Paused, _f.Projects.GetById(_f.Project.Id)!.Status);
    }

    [Fact]
    public void MarkingAProjectDone_ChangesNothingAboutItsTasks()
    {
        var tasks = new SqliteTaskRepository(_f.Database.Factory);
        var open = TaskItem.Create("Read chapter 3", _f.Now, projectId: _f.Project.Id);
        tasks.Add(open);

        _service.SetProjectStatus(_f.Project.Id, ProjectStatus.Done);

        Assert.Equal(ProjectStatus.Done, _f.Projects.GetById(_f.Project.Id)!.Status);
        var read = tasks.GetById(open.Id)!;
        Assert.False(read.IsCompleted);
        Assert.Equal(_f.Project.Id, read.ProjectId);
    }

    [Fact]
    public void SetProjectTargetDate_SetsAndClearsTheDate()
    {
        _service.SetProjectTargetDate(_f.Project.Id, new DateOnly(2026, 12, 12));
        Assert.Equal(new DateOnly(2026, 12, 12), _f.Projects.GetById(_f.Project.Id)!.TargetDate);

        _service.SetProjectTargetDate(_f.Project.Id, null);
        Assert.Null(_f.Projects.GetById(_f.Project.Id)!.TargetDate);
    }

    [Fact]
    public void ChangingAProject_ThatNoLongerExists_SaysSo()
    {
        var missing = ProjectId.New();

        Assert.Equal(
            "That project no longer exists.",
            Assert.Throws<DomainException>(() => _service.SetProjectStatus(missing, ProjectStatus.Done)).Message);
        Assert.Equal(
            "That project no longer exists.",
            Assert.Throws<DomainException>(() => _service.MoveProjectToArea(missing, null)).Message);
        Assert.Equal(
            "That project no longer exists.",
            Assert.Throws<DomainException>(() => _service.SetProjectTargetDate(missing, null)).Message);
    }

    public void Dispose() => _f.Dispose();
}
