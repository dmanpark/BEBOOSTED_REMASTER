using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;

namespace BeBoosted.Tests.Domain;

public sealed class SessionNoteTests
{
    private const string TooLong = "A handoff note is one line — keep it under 280 characters.";
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 14, 30, 0, TimeSpan.FromHours(-8));
    private static readonly DateOnly Date = new(2026, 11, 6);

    [Fact]
    public void Note_IsTrimmed()
    {
        var note = new SessionNote(CalendarBlockId.New(), Date, "  stopped at 2.3  ", Now);

        Assert.Equal("stopped at 2.3", note.Note);
    }

    [Fact]
    public void Note_OfExactly280CharactersAfterTrimming_IsAllowed()
    {
        var note = new SessionNote(CalendarBlockId.New(), Date, "  " + new string('a', 280) + "  ", Now);

        Assert.Equal(280, note.Note.Length);
    }

    [Fact]
    public void Note_Of281CharactersAfterTrimming_IsRefusedWithTheOneLineSentence()
    {
        var error = Assert.Throws<DomainException>(
            () => new SessionNote(CalendarBlockId.New(), Date, new string('a', 281), Now));

        Assert.Equal(TooLong, error.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" \t ")]
    public void Note_ThatIsEmptyAfterTrimming_IsRefused(string text)
    {
        var error = Assert.Throws<DomainException>(
            () => new SessionNote(CalendarBlockId.New(), Date, text, Now));

        Assert.Equal(TooLong, error.Message);
    }

    [Fact]
    public void Note_KeepsTheOtherFieldsAsGiven()
    {
        var blockId = CalendarBlockId.New();

        var note = new SessionNote(blockId, Date, "x", Now);

        Assert.Equal(blockId, note.BlockId);
        Assert.Equal(Date, note.OccurrenceDate);
        Assert.Equal(Now, note.WrittenAt);
    }
}
