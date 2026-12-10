using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Tests.Domain;

public sealed class AreaTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(-8));

    [Fact]
    public void Create_TrimsTheName_AndRecordsOrderAndTimes()
    {
        var area = Area.Create("  School  ", 3, Now);

        Assert.Equal("School", area.Name);
        Assert.Equal(3, area.SortOrder);
        Assert.Equal(Now, area.CreatedAt);
        Assert.Equal(Now, area.ModifiedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_RejectsABlankName(string name)
        => Assert.Throws<DomainException>(() => Area.Create(name, 0, Now));

    [Fact]
    public void Rename_TrimsTheName_AndTouchesTheArea()
    {
        var area = Area.Create("School", 0, Now);

        area.Rename("  Home  ", Now.AddMinutes(5));

        Assert.Equal("Home", area.Name);
        Assert.Equal(Now.AddMinutes(5), area.ModifiedAt);
    }

    [Fact]
    public void Rename_RejectsABlankName_AndKeepsTheOldOne()
    {
        var area = Area.Create("School", 0, Now);

        Assert.Throws<DomainException>(() => area.Rename("  ", Now.AddMinutes(5)));

        Assert.Equal("School", area.Name);
        Assert.Equal(Now, area.ModifiedAt);
    }

    [Fact]
    public void Reorder_RecordsTheOrder_AndTouchesTheArea()
    {
        var area = Area.Create("School", 0, Now);

        area.Reorder(2, Now.AddMinutes(5));

        Assert.Equal(2, area.SortOrder);
        Assert.Equal(Now.AddMinutes(5), area.ModifiedAt);
    }

    [Fact]
    public void Reorder_RejectsANegativeOrder_AndKeepsTheOldOne()
    {
        var area = Area.Create("School", 1, Now);

        var error = Assert.Throws<DomainException>(() => area.Reorder(-1, Now.AddMinutes(5)));

        Assert.Equal("Area order cannot be negative.", error.Message);
        Assert.Equal(1, area.SortOrder);
        Assert.Equal(Now, area.ModifiedAt);
    }
}
