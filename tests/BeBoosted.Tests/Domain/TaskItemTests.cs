using BeBoosted.Domain;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Tests.Domain;

public sealed class TaskItemTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 11, 14, 0, 0, TimeSpan.FromHours(-7));

    [Fact]
    public void Create_TrimsTitleAndStampsTimestamps()
    {
        var task = TaskItem.Create("  Finish DECA presentation  ", Now);

        Assert.Equal("Finish DECA presentation", task.Title);
        Assert.Equal(Now, task.CreatedAt);
        Assert.Equal(Now, task.ModifiedAt);
        Assert.Equal(TaskOrigin.User, task.Origin);
        Assert.False(task.IsCompleted);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_RejectsEmptyTitle(string title)
        => Assert.Throws<DomainException>(() => TaskItem.Create(title, Now));

    [Fact]
    public void SetEstimatedDuration_RejectsNonPositive()
    {
        var task = TaskItem.Create("Task", Now);
        Assert.Throws<DomainException>(() => task.SetEstimatedDuration(TimeSpan.Zero, Now));
        Assert.Throws<DomainException>(() => task.SetEstimatedDuration(TimeSpan.FromMinutes(-5), Now));
    }

    [Fact]
    public void Complete_SetsStateAndIsIdempotent()
    {
        var task = TaskItem.Create("Task", Now);
        var later = Now.AddHours(2);

        task.Complete(later);
        Assert.True(task.IsCompleted);
        Assert.Equal(later, task.CompletedAt);

        task.Complete(later.AddHours(1));
        Assert.Equal(later, task.CompletedAt); // unchanged

        task.Reopen(later.AddHours(2));
        Assert.False(task.IsCompleted);
        Assert.Null(task.CompletedAt);
    }

    [Fact]
    public void RecordNeedsMoreTime_ReplacesEstimateAndKeepsTaskOpen()
    {
        var task = TaskItem.Create("Task", Now, estimatedDuration: TimeSpan.FromMinutes(90));

        task.RecordNeedsMoreTime(TimeSpan.FromMinutes(30), Now.AddHours(3));

        Assert.Equal(TimeSpan.FromMinutes(30), task.EstimatedDuration);
        Assert.Equal(TimeSpan.FromMinutes(90), task.OriginalEstimate);
        Assert.False(task.IsCompleted);
        Assert.Equal(Now.AddHours(3), task.ModifiedAt);
    }

    [Fact]
    public void SetEstimatedDuration_KeepsTheFirstEstimateAsTheOriginal()
    {
        var task = TaskItem.Create("Task", Now);

        task.SetEstimatedDuration(TimeSpan.FromMinutes(40), Now.AddMinutes(1));
        task.SetEstimatedDuration(TimeSpan.FromMinutes(60), Now.AddMinutes(2));

        Assert.Equal(TimeSpan.FromMinutes(60), task.EstimatedDuration);
        Assert.Equal(TimeSpan.FromMinutes(40), task.OriginalEstimate);
    }

    [Fact]
    public void RecordNeedsMoreTime_RejectsCompletedTaskAndNonPositiveRemaining()
    {
        var task = TaskItem.Create("Task", Now);
        Assert.Throws<DomainException>(() => task.RecordNeedsMoreTime(TimeSpan.Zero, Now));

        task.Complete(Now);
        Assert.Throws<DomainException>(() => task.RecordNeedsMoreTime(TimeSpan.FromMinutes(10), Now));
    }

    [Fact]
    public void Rename_ValidatesAndTouches()
    {
        var task = TaskItem.Create("Old", Now);
        task.Rename(" New title ", Now.AddMinutes(5));

        Assert.Equal("New title", task.Title);
        Assert.Equal(Now.AddMinutes(5), task.ModifiedAt);
        Assert.Throws<DomainException>(() => task.Rename(" ", Now));
    }

    [Fact]
    public void LinkItem_StoresTheItem_AndUnlinkItemClearsIt()
    {
        var project = ProjectId.New();
        var item = SectionItemId.New();
        var task = TaskItem.Create("Order parts", Now, projectId: project);

        task.LinkItem(item, Now.AddMinutes(1));
        Assert.Equal(item, task.SectionItemId);
        Assert.Equal(Now.AddMinutes(1), task.ModifiedAt);

        task.UnlinkItem(Now.AddMinutes(2));
        Assert.Null(task.SectionItemId);
        Assert.Equal(Now.AddMinutes(2), task.ModifiedAt);
    }

    [Fact]
    public void UnlinkItem_WithNoItem_ChangesNothing()
    {
        var task = TaskItem.Create("Order parts", Now);

        task.UnlinkItem(Now.AddMinutes(1));

        Assert.Null(task.SectionItemId);
        Assert.Equal(Now, task.ModifiedAt);
    }

    [Fact]
    public void AssignToProject_ADifferentProject_ClearsTheLinkedItem()
    {
        var task = TaskItem.Create("Order parts", Now, projectId: ProjectId.New());
        task.LinkItem(SectionItemId.New(), Now);

        task.AssignToProject(ProjectId.New(), Now.AddMinutes(1));

        Assert.Null(task.SectionItemId);
    }

    [Fact]
    public void AssignToProject_NoProject_ClearsTheLinkedItem()
    {
        var task = TaskItem.Create("Order parts", Now, projectId: ProjectId.New());
        task.LinkItem(SectionItemId.New(), Now);

        task.AssignToProject(null, Now.AddMinutes(1));

        Assert.Null(task.SectionItemId);
    }

    [Fact]
    public void AssignToProject_TheSameProject_KeepsTheLinkedItem()
    {
        var project = ProjectId.New();
        var item = SectionItemId.New();
        var task = TaskItem.Create("Order parts", Now, projectId: project);
        task.LinkItem(item, Now);

        task.AssignToProject(project, Now.AddMinutes(1));

        Assert.Equal(item, task.SectionItemId);
    }
}
