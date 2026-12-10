using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Tests.Domain;

/// <summary>
/// A project's folder segment is claimed in a later step than construction: <see
/// cref="Project.Create"/> leaves it at the empty "not yet claimed" sentinel so the
/// id it generates can seed the sanitized name (<c>ResourceLayout.FolderFor</c>),
/// and only <see cref="Project.RelocateTo"/> — called once a reservation has
/// succeeded — records the claimed segment.
/// </summary>
public sealed class ProjectTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 19, 9, 0, 0, TimeSpan.FromHours(-7));

    private static Project NewProject() => Project.Create("DECA", "#5B8DEF", Now);

    [Fact]
    public void Create_StartsWithTheEmptyFolderSegmentSentinel()
    {
        var project = NewProject();

        Assert.Equal(string.Empty, project.FolderSegment);
    }

    [Fact]
    public void RelocateTo_RecordsTheSegment_AndTouchesTheProject()
    {
        var project = NewProject();

        project.RelocateTo("DECA", Now.AddMinutes(5));

        Assert.Equal("DECA", project.FolderSegment);
        Assert.Equal(Now.AddMinutes(5), project.ModifiedAt);
    }

    [Fact]
    public void RelocateTo_RejectsABlankSegment()
    {
        var project = NewProject();

        Assert.Throws<DomainException>(() => project.RelocateTo("   ", Now));

        Assert.Equal(string.Empty, project.FolderSegment);
    }

    [Fact]
    public void Rehydrate_CarriesTheStoredFolderSegment()
    {
        var project = Project.Rehydrate(
            ProjectId.New(), "DECA", "#5B8DEF", Now, Now, "DECA-2", null, ProjectStatus.Active, null);

        Assert.Equal("DECA-2", project.FolderSegment);
    }

    [Fact]
    public void Create_StartsActiveWithNoAreaAndNoTargetDate()
    {
        var project = NewProject();

        Assert.Equal(ProjectStatus.Active, project.Status);
        Assert.Null(project.AreaId);
        Assert.Null(project.TargetDate);
    }

    [Fact]
    public void SetStatus_RecordsTheStatus_AndTouchesTheProject()
    {
        var project = NewProject();

        project.SetStatus(ProjectStatus.Paused, Now.AddMinutes(5));

        Assert.Equal(ProjectStatus.Paused, project.Status);
        Assert.Equal(Now.AddMinutes(5), project.ModifiedAt);
    }

    [Fact]
    public void SetStatus_RejectsAValueOutsideTheEnum()
    {
        var project = NewProject();

        Assert.Throws<DomainException>(() => project.SetStatus((ProjectStatus)9, Now));

        Assert.Equal(ProjectStatus.Active, project.Status);
    }

    [Fact]
    public void MoveToArea_RecordsTheArea_AndNullClearsIt()
    {
        var project = NewProject();
        var area = AreaId.New();

        project.MoveToArea(area, Now.AddMinutes(5));
        Assert.Equal(area, project.AreaId);
        Assert.Equal(Now.AddMinutes(5), project.ModifiedAt);

        project.MoveToArea(null, Now.AddMinutes(6));
        Assert.Null(project.AreaId);
    }

    [Fact]
    public void SetTargetDate_RecordsTheDate_AndNullClearsIt()
    {
        var project = NewProject();

        project.SetTargetDate(new DateOnly(2027, 3, 1), Now.AddMinutes(5));
        Assert.Equal(new DateOnly(2027, 3, 1), project.TargetDate);
        Assert.Equal(Now.AddMinutes(5), project.ModifiedAt);

        project.SetTargetDate(null, Now.AddMinutes(6));
        Assert.Null(project.TargetDate);
    }

    [Fact]
    public void Rehydrate_CarriesTheAreaStatusAndTargetDate()
    {
        var area = AreaId.New();

        var project = Project.Rehydrate(
            ProjectId.New(), "DECA", "#5B8DEF", Now, Now, "DECA", area, ProjectStatus.Done, new DateOnly(2027, 3, 1));

        Assert.Equal(area, project.AreaId);
        Assert.Equal(ProjectStatus.Done, project.Status);
        Assert.Equal(new DateOnly(2027, 3, 1), project.TargetDate);
    }
}
