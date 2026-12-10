using System.Globalization;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Persistence;

/// <summary>
/// Areas, and the project's area, status and target date, survive a write and a read
/// through the real repositories; deleting an area frees its projects and nothing else.
/// </summary>
public sealed class AreaRepositoryRoundTripTests : IDisposable
{
    private static readonly DateTimeOffset Now =
        DateTimeOffset.Parse("2026-11-30T09:00:00-08:00", CultureInfo.InvariantCulture);

    private readonly ResourceGroupFixture _f = new();
    private readonly SqliteAreaRepository _areas;

    public AreaRepositoryRoundTripTests() => _areas = new SqliteAreaRepository(_f.Database.Factory);

    [Fact]
    public void Area_RoundTripsAndListsInSortOrder()
    {
        var second = Area.Create("Home", 1, Now);
        var first = Area.Create("School", 0, Now.AddMinutes(1));
        _areas.Add(second);
        _areas.Add(first);

        var read = _areas.GetById(first.Id)!;

        Assert.Equal("School", read.Name);
        Assert.Equal(0, read.SortOrder);
        Assert.Equal(Now.AddMinutes(1), read.CreatedAt);
        Assert.Equal(Now.AddMinutes(1), read.ModifiedAt);
        Assert.Equal([first.Id, second.Id], _areas.GetAll().Select(a => a.Id));
    }

    [Fact]
    public void Area_UpdateRenamesIt_AndAMissingAreaFails()
    {
        var area = Area.Create("School", 0, Now);
        _areas.Add(area);

        area.Rename("Studies", Now.AddMinutes(2));
        _areas.Update(area);

        Assert.Equal("Studies", _areas.GetById(area.Id)!.Name);
        Assert.Throws<DomainException>(() => _areas.Update(Area.Create("Ghost", 0, Now)));
    }

    [Fact]
    public void SaveOrder_WritesEveryAreasOrder()
    {
        var school = Area.Create("School", 0, Now);
        var home = Area.Create("Home", 1, Now);
        _areas.Add(school);
        _areas.Add(home);

        school.Reorder(1, Now.AddMinutes(3));
        home.Reorder(0, Now.AddMinutes(3));
        _areas.SaveOrder([school, home]);

        Assert.Equal([home.Id, school.Id], _areas.GetAll().Select(a => a.Id));
        Assert.Equal(Now.AddMinutes(3), _areas.GetById(school.Id)!.ModifiedAt);
    }

    [Fact]
    public void SaveOrder_WithAMissingArea_WritesNothing()
    {
        var school = Area.Create("School", 0, Now);
        var home = Area.Create("Home", 1, Now);
        _areas.Add(school);
        _areas.Add(home);

        home.Reorder(0, Now.AddMinutes(3));
        var ghost = Area.Create("Ghost", 1, Now);
        var error = Assert.Throws<DomainException>(() => _areas.SaveOrder([home, ghost]));

        Assert.Equal("That area no longer exists.", error.Message);
        Assert.Equal(1, _areas.GetById(home.Id)!.SortOrder);
        Assert.Equal(Now, _areas.GetById(home.Id)!.ModifiedAt);
    }

    [Fact]
    public void Project_RoundTripsAreaStatusAndTargetDate()
    {
        var area = Area.Create("School", 0, Now);
        _areas.Add(area);
        var project = _f.Projects.GetById(_f.Project.Id)!;
        project.MoveToArea(area.Id, Now);
        project.SetStatus(ProjectStatus.Paused, Now);
        project.SetTargetDate(new DateOnly(2027, 3, 1), Now);
        _f.Projects.Update(project);

        var read = _f.Projects.GetById(project.Id)!;

        Assert.Equal(area.Id, read.AreaId);
        Assert.Equal(ProjectStatus.Paused, read.Status);
        Assert.Equal(new DateOnly(2027, 3, 1), read.TargetDate);
        Assert.Equal("1", ProjectColumn("status"));
        Assert.Equal("2027-03-01", ProjectColumn("target_date"));
        Assert.Equal(area.Id, _f.Projects.GetAll().Single(p => p.Id == project.Id).AreaId);

        read.MoveToArea(null, Now);
        read.SetTargetDate(null, Now);
        _f.Projects.Update(read);
        var cleared = _f.Projects.GetById(project.Id)!;
        Assert.Null(cleared.AreaId);
        Assert.Null(cleared.TargetDate);
    }

    [Fact]
    public void DeletingAnArea_ClearsItsProjects_AndDeletesNothingElse()
    {
        var area = Area.Create("School", 0, Now);
        _areas.Add(area);
        var project = _f.Projects.GetById(_f.Project.Id)!;
        project.MoveToArea(area.Id, Now);
        project.SetStatus(ProjectStatus.Done, Now);
        _f.Projects.Update(project);

        _areas.Delete(area.Id);

        Assert.Null(_areas.GetById(area.Id));
        var read = _f.Projects.GetById(project.Id)!;
        Assert.Null(read.AreaId);
        Assert.Equal(ProjectStatus.Done, read.Status);
        Assert.NotNull(_f.Files.GetById(_f.File.Id));
    }

    private string? ProjectColumn(string column)
    {
        using var connection = _f.Database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT CAST({column} AS TEXT) FROM projects WHERE id = $id;";
        command.Parameters.AddWithValue("$id", _f.Project.Id.ToString());
        return command.ExecuteScalar() as string;
    }

    public void Dispose() => _f.Dispose();
}
