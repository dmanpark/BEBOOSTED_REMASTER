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

    [Fact]
    public void Create_StartsWithNoNoteNoUnitAndHigherIsBetter()
    {
        var section = ProjectSection.Create(Project, SectionKind.Log, "Load tests", null, 0, Now);

        Assert.Null(section.NoteResourceId);
        Assert.Null(section.ResultUnit);
        Assert.True(section.HigherIsBetter);
    }

    [Fact]
    public void SetResultFormat_TrimsTheUnit_TreatsBlankAsNone_AndStampsModifiedAt()
    {
        var section = ProjectSection.Create(Project, SectionKind.Log, "Load tests", null, 0, Now);

        section.SetResultFormat("  kg ", false, Now.AddMinutes(1));

        Assert.Equal("kg", section.ResultUnit);
        Assert.False(section.HigherIsBetter);
        Assert.Equal(Now.AddMinutes(1), section.ModifiedAt);

        section.SetResultFormat("   ", true, Now.AddMinutes(2));

        Assert.Null(section.ResultUnit);
        Assert.True(section.HigherIsBetter);
    }

    [Fact]
    public void SetNoteResource_SetsAndClearsTheNote_AndStampsModifiedAt()
    {
        var section = ProjectSection.Create(Project, SectionKind.Writing, "Story", null, 0, Now);
        var note = ResourceId.New();

        section.SetNoteResource(note, Now.AddMinutes(1));
        Assert.Equal(note, section.NoteResourceId);
        Assert.Equal(Now.AddMinutes(1), section.ModifiedAt);

        section.SetNoteResource(null, Now.AddMinutes(2));
        Assert.Null(section.NoteResourceId);
    }
}
