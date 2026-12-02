using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Tests.Domain;

public sealed class SectionItemTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(-8));
    private static readonly ProjectSectionId Section = ProjectSectionId.New();

    [Fact]
    public void Create_TrimsTheTitle_StartsPlanned_AndRecordsOrderAndTimes()
    {
        var item = SectionItem.Create(Section, "  Copper wire  ", 4, Now);

        Assert.Equal(Section, item.SectionId);
        Assert.Equal("Copper wire", item.Title);
        Assert.Equal(ItemStatus.Planned, item.Status);
        Assert.Null(item.Number);
        Assert.Null(item.Spec);
        Assert.Null(item.DoneAt);
        Assert.Equal(4, item.SortOrder);
        Assert.Equal(Now, item.CreatedAt);
        Assert.Equal(Now, item.ModifiedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_RejectsABlankTitle(string title)
        => Assert.Throws<DomainException>(() => SectionItem.Create(Section, title, 0, Now));

    [Fact]
    public void Create_RejectsANegativeOrder()
        => Assert.Throws<DomainException>(() => SectionItem.Create(Section, "Copper wire", -1, Now));

    [Fact]
    public void Rename_TrimsTheTitle_AndRejectsABlankOne()
    {
        var item = SectionItem.Create(Section, "Copper wire", 0, Now);

        item.Rename("  Steel wire ", Now.AddMinutes(1));
        Assert.Equal("Steel wire", item.Title);
        Assert.Equal(Now.AddMinutes(1), item.ModifiedAt);

        Assert.Throws<DomainException>(() => item.Rename("  ", Now.AddMinutes(2)));
        Assert.Equal("Steel wire", item.Title);
        Assert.Equal(Now.AddMinutes(1), item.ModifiedAt);
    }

    [Fact]
    public void ItemStatus_NumbersAreTheStoredValues()
    {
        Assert.Equal(0, (int)ItemStatus.Planned);
        Assert.Equal(1, (int)ItemStatus.InProgress);
        Assert.Equal(2, (int)ItemStatus.Done);
        Assert.Equal(3, (int)ItemStatus.Dropped);
    }

    [Fact]
    public void SetStatus_ToDone_RecordsWhenItWasDone()
    {
        var item = SectionItem.Create(Section, "Copper wire", 0, Now);

        item.SetStatus(ItemStatus.Done, Now.AddHours(1));

        Assert.Equal(ItemStatus.Done, item.Status);
        Assert.Equal(Now.AddHours(1), item.DoneAt);
        Assert.Equal(Now.AddHours(1), item.ModifiedAt);
    }

    [Fact]
    public void SetStatus_LeavingDone_ClearsWhenItWasDone()
    {
        var item = SectionItem.Create(Section, "Copper wire", 0, Now);
        item.SetStatus(ItemStatus.Done, Now.AddHours(1));

        item.SetStatus(ItemStatus.InProgress, Now.AddHours(2));

        Assert.Equal(ItemStatus.InProgress, item.Status);
        Assert.Null(item.DoneAt);
    }

    [Fact]
    public void SetStatus_DoneAgain_KeepsTheFirstDoneTime()
    {
        var item = SectionItem.Create(Section, "Copper wire", 0, Now);
        item.SetStatus(ItemStatus.Done, Now.AddHours(1));

        item.SetStatus(ItemStatus.Done, Now.AddHours(3));

        Assert.Equal(Now.AddHours(1), item.DoneAt);
    }

    [Theory]
    [InlineData(ItemStatus.Planned)]
    [InlineData(ItemStatus.InProgress)]
    [InlineData(ItemStatus.Dropped)]
    public void SetStatus_ToAnythingButDone_LeavesNoDoneTime(ItemStatus status)
    {
        var item = SectionItem.Create(Section, "Copper wire", 0, Now);

        item.SetStatus(status, Now.AddHours(1));

        Assert.Null(item.DoneAt);
    }

    [Fact]
    public void SetStatus_RejectsAValueThatIsNotAStatus_AndChangesNothing()
    {
        var item = SectionItem.Create(Section, "Copper wire", 0, Now);

        Assert.Throws<DomainException>(() => item.SetStatus((ItemStatus)9, Now.AddHours(1)));

        Assert.Equal(ItemStatus.Planned, item.Status);
        Assert.Equal(Now, item.ModifiedAt);
    }

    [Fact]
    public void SetNumber_StoresAndClearsIt()
    {
        var item = SectionItem.Create(Section, "Copper wire", 0, Now);

        item.SetNumber(12.5, Now.AddMinutes(1));
        Assert.Equal(12.5, item.Number);

        item.SetNumber(null, Now.AddMinutes(2));
        Assert.Null(item.Number);
        Assert.Equal(Now.AddMinutes(2), item.ModifiedAt);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void SetNumber_RejectsAValueThatIsNotFinite_AndKeepsTheOldOne(double value)
    {
        var item = SectionItem.Create(Section, "Copper wire", 0, Now);
        item.SetNumber(3, Now.AddMinutes(1));

        Assert.Throws<DomainException>(() => item.SetNumber(value, Now.AddMinutes(2)));

        Assert.Equal(3, item.Number);
        Assert.Equal(Now.AddMinutes(1), item.ModifiedAt);
    }

    [Fact]
    public void SetSpec_TrimsIt_AndABlankOneClearsIt()
    {
        var item = SectionItem.Create(Section, "Copper wire", 0, Now);

        item.SetSpec("  18 gauge, 30 m  ", Now.AddMinutes(1));
        Assert.Equal("18 gauge, 30 m", item.Spec);

        item.SetSpec("   ", Now.AddMinutes(2));
        Assert.Null(item.Spec);
    }

    [Fact]
    public void Reorder_RecordsTheOrder_AndRejectsANegativeOne()
    {
        var item = SectionItem.Create(Section, "Copper wire", 1, Now);

        item.Reorder(3, Now.AddMinutes(1));
        Assert.Equal(3, item.SortOrder);

        Assert.Throws<DomainException>(() => item.Reorder(-1, Now.AddMinutes(2)));
        Assert.Equal(3, item.SortOrder);
        Assert.Equal(Now.AddMinutes(1), item.ModifiedAt);
    }
}
