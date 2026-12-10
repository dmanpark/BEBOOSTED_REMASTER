using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Tests.Domain;

public sealed class LogEntryTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(-8));
    private static readonly ProjectSectionId Section = ProjectSectionId.New();
    private static readonly DateOnly Day = new(2026, 11, 24);

    [Fact]
    public void Create_TrimsTitleAndNote_AndRecordsDateResultAndTimes()
    {
        var entry = LogEntry.Create(Section, Day, "  Run 1  ", 28.5, "  Cracked at the joint ", Now);

        Assert.Equal(Section, entry.SectionId);
        Assert.Equal(Day, entry.LoggedOn);
        Assert.Equal("Run 1", entry.Title);
        Assert.Equal(28.5, entry.Result);
        Assert.Equal("Cracked at the joint", entry.Note);
        Assert.Equal(Now, entry.CreatedAt);
        Assert.Equal(Now, entry.ModifiedAt);
    }

    [Fact]
    public void Create_ABlankNoteIsNoNote_AndTheResultMayBeAbsent()
    {
        var entry = LogEntry.Create(Section, Day, "Run 1", null, "   ", Now);

        Assert.Null(entry.Note);
        Assert.Null(entry.Result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_ABlankTitleIsRefused(string title)
    {
        var error = Assert.Throws<DomainException>(() => LogEntry.Create(Section, Day, title, 1, null, Now));
        Assert.Equal("A log entry needs a title.", error.Message);
    }

    [Fact]
    public void Create_ANonFiniteResultIsRefused()
    {
        var error = Assert.Throws<DomainException>(
            () => LogEntry.Create(Section, Day, "Run 1", double.NaN, null, Now));
        Assert.Equal("A number must be a finite value.", error.Message);
    }

    [Fact]
    public void Edits_ChangeTheFieldAndStampModifiedAt_AndRefuseBadValues()
    {
        var entry = LogEntry.Create(Section, Day, "Run 1", 1, null, Now);
        var later = Now.AddMinutes(5);

        entry.Rename(" Run 2 ", later);
        entry.SetLoggedOn(Day.AddDays(1), later);
        entry.SetResult(null, later);
        entry.SetNote(" held ", later);

        Assert.Equal("Run 2", entry.Title);
        Assert.Equal(Day.AddDays(1), entry.LoggedOn);
        Assert.Null(entry.Result);
        Assert.Equal("held", entry.Note);
        Assert.Equal(later, entry.ModifiedAt);
        Assert.Equal(Now, entry.CreatedAt);
        Assert.Throws<DomainException>(() => entry.Rename(" ", later));
        Assert.Throws<DomainException>(() => entry.SetResult(double.PositiveInfinity, later));
    }

    [Fact]
    public void Rehydrate_KeepsEveryStoredValueUntouched()
    {
        var id = LogEntryId.New();

        var entry = LogEntry.Rehydrate(id, Section, Day, " raw ", 3, " raw note ", Now, Now.AddHours(1));

        Assert.Equal(id, entry.Id);
        Assert.Equal(" raw ", entry.Title);
        Assert.Equal(" raw note ", entry.Note);
        Assert.Equal(Now.AddHours(1), entry.ModifiedAt);
    }
}
