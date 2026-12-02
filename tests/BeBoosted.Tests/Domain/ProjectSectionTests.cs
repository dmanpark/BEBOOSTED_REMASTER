using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Tests.Domain;

public sealed class ProjectSectionTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(-8));
    private static readonly ProjectId Project = ProjectId.New();

    [Fact]
    public void Create_TrimsTitleAndLabel_AndRecordsKindOrderAndTimes()
    {
        var section = ProjectSection.Create(Project, SectionKind.Tracker, "  Parts  ", "  Qty ", 2, Now);

        Assert.Equal(Project, section.ProjectId);
        Assert.Equal(SectionKind.Tracker, section.Kind);
        Assert.Equal("Parts", section.Title);
        Assert.Equal("Qty", section.NumberLabel);
        Assert.Equal(2, section.SortOrder);
        Assert.Equal(Now, section.CreatedAt);
        Assert.Equal(Now, section.ModifiedAt);
    }

    [Fact]
    public void Create_ABlankLabelIsNoLabel()
        => Assert.Null(ProjectSection.Create(Project, SectionKind.Tracker, "Parts", "  ", 0, Now).NumberLabel);

    [Fact]
    public void SectionKind_NumbersAreTheStoredValues()
    {
        Assert.Equal(0, (int)SectionKind.Tracker);
        Assert.Equal(1, (int)SectionKind.Sequence);
        Assert.Equal(2, (int)SectionKind.Log);
        Assert.Equal(3, (int)SectionKind.Writing);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_RejectsABlankTitle(string title)
        => Assert.Throws<DomainException>(
            () => ProjectSection.Create(Project, SectionKind.Tracker, title, null, 0, Now));

    [Fact]
    public void Create_RejectsAKindThatDoesNotExist()
        => Assert.Throws<DomainException>(
            () => ProjectSection.Create(Project, (SectionKind)9, "Parts", null, 0, Now));

    [Fact]
    public void Create_RejectsANegativeOrder()
        => Assert.Throws<DomainException>(
            () => ProjectSection.Create(Project, SectionKind.Tracker, "Parts", null, -1, Now));

    [Fact]
    public void Rename_AndRelabel_TouchTheSection()
    {
        var section = ProjectSection.Create(Project, SectionKind.Tracker, "Parts", "Qty", 0, Now);

        section.Rename(" Bill of materials ", Now.AddMinutes(1));
        section.SetNumberLabel(" HP ", Now.AddMinutes(2));

        Assert.Equal("Bill of materials", section.Title);
        Assert.Equal("HP", section.NumberLabel);
        Assert.Equal(Now.AddMinutes(2), section.ModifiedAt);

        section.SetNumberLabel(null, Now.AddMinutes(3));
        Assert.Null(section.NumberLabel);
    }

    [Fact]
    public void Rename_RejectsABlankTitle_AndKeepsTheOldOne()
    {
        var section = ProjectSection.Create(Project, SectionKind.Tracker, "Parts", null, 0, Now);

        Assert.Throws<DomainException>(() => section.Rename("  ", Now.AddMinutes(1)));

        Assert.Equal("Parts", section.Title);
        Assert.Equal(Now, section.ModifiedAt);
    }

    [Fact]
    public void Reorder_RecordsTheOrder_AndRejectsANegativeOne()
    {
        var section = ProjectSection.Create(Project, SectionKind.Tracker, "Parts", null, 1, Now);

        section.Reorder(0, Now.AddMinutes(1));
        Assert.Equal(0, section.SortOrder);

        Assert.Throws<DomainException>(() => section.Reorder(-1, Now.AddMinutes(2)));
        Assert.Equal(0, section.SortOrder);
    }
}
