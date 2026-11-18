using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Where an annotation's passage sits in its note today, and how the note splits into
/// highlighted and plain segments. Matching is exact and ordinal: the offset first, then the
/// first occurrence of the text, otherwise nowhere.
/// </summary>
public sealed class PassagePlacementTests
{
    private const string Content = "The fire motif returns. Later, the fire motif returns at Thornfield.";

    [Fact]
    public void APassageStillAtItsOffset_IsPlacedThere()
    {
        var second = Content.LastIndexOf("the fire motif", StringComparison.Ordinal);

        Assert.Equal(second, PassagePlacement.Locate(Content, "the fire motif", second));
    }

    [Fact]
    public void APassageThatRepeats_IsPlacedAtItsOffset_NotItsFirstOccurrence()
    {
        var first = Content.IndexOf("fire motif", StringComparison.Ordinal);
        var second = Content.LastIndexOf("fire motif", StringComparison.Ordinal);
        Assert.NotEqual(first, second);

        Assert.Equal(second, PassagePlacement.Locate(Content, "fire motif", second));
    }

    [Fact]
    public void APassageThatMoved_IsFoundByItsFirstOccurrence()
    {
        var first = Content.IndexOf("fire motif", StringComparison.Ordinal);

        Assert.Equal(first, PassagePlacement.Locate(Content, "fire motif", 3));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(66)]
    [InlineData(int.MaxValue)]
    public void AnOffsetOutOfBounds_FallsBackToTheText(int offset)
    {
        Assert.Equal(
            Content.IndexOf("Thornfield", StringComparison.Ordinal),
            PassagePlacement.Locate(Content, "Thornfield", offset));
    }

    [Fact]
    public void APassageNoLongerInTheNote_IsUnplaced()
        => Assert.Null(PassagePlacement.Locate(Content, "the water motif", 4));

    [Fact]
    public void MatchingIsCaseSensitive()
        => Assert.Null(PassagePlacement.Locate(Content, "THE FIRE MOTIF", 0));

    [Fact]
    public void AnEmptyPassage_IsUnplaced()
        => Assert.Null(PassagePlacement.Locate(Content, string.Empty, 0));

    [Fact]
    public void WithNothingHighlighted_TheNoteIsOnePlainSegment()
    {
        var segment = Assert.Single(PassagePlacement.Segments(Content, []));

        Assert.Equal(new NoteSegment(Content, false, 0), segment);
    }

    [Fact]
    public void AnEmptyNote_HasNoSegments()
        => Assert.Empty(PassagePlacement.Segments(string.Empty, [(0, 0)]));

    [Fact]
    public void OneRange_SplitsTheNoteIntoThreeSegments()
    {
        var segments = PassagePlacement.Segments("abcdefghij", [(3, 4)]);

        Assert.Equal(
            [new NoteSegment("abc", false, 0), new NoteSegment("defg", true, 3), new NoteSegment("hij", false, 7)],
            segments);
    }

    [Fact]
    public void OverlappingRanges_MergeIntoOneHighlight()
    {
        var segments = PassagePlacement.Segments("abcdefghij", [(5, 3), (2, 4)]);

        Assert.Equal(
            [new NoteSegment("ab", false, 0), new NoteSegment("cdefgh", true, 2), new NoteSegment("ij", false, 8)],
            segments);
    }

    [Fact]
    public void AdjacentRanges_MergeIntoOneHighlight()
    {
        var segments = PassagePlacement.Segments("abcdefghij", [(0, 3), (3, 2), (8, 2)]);

        Assert.Equal(
            [new NoteSegment("abcde", true, 0), new NoteSegment("fgh", false, 5), new NoteSegment("ij", true, 8)],
            segments);
    }

    [Fact]
    public void ARangeContainedInAnother_AddsNothing()
    {
        var segments = PassagePlacement.Segments("abcdefghij", [(1, 8), (3, 2)]);

        Assert.Equal(
            [new NoteSegment("a", false, 0), new NoteSegment("bcdefghi", true, 1), new NoteSegment("j", false, 9)],
            segments);
    }

    [Fact]
    public void RangesPastTheEnd_AreClippedAndEmptyRangesIgnored()
    {
        var segments = PassagePlacement.Segments("abcdefghij", [(8, 50), (4, 0), (-3, 4)]);

        Assert.Equal(
            [new NoteSegment("a", true, 0), new NoteSegment("bcdefgh", false, 1), new NoteSegment("ij", true, 8)],
            segments);
    }

    [Fact]
    public void TheSegmentsAlwaysConcatenateToTheContent()
    {
        var segments = PassagePlacement.Segments(Content, [(4, 10), (10, 20), (40, 5), (45, 1), (60, 100)]);

        Assert.Equal(Content, string.Concat(segments.Select(segment => segment.Text)));
        var expectedStart = 0;
        foreach (var segment in segments)
        {
            Assert.Equal(expectedStart, segment.Start);
            Assert.NotEmpty(segment.Text);
            expectedStart += segment.Text.Length;
        }

        // Merged: no two neighbouring segments share a state.
        Assert.All(segments.Zip(segments.Skip(1)), pair => Assert.NotEqual(pair.First.IsHighlighted, pair.Second.IsHighlighted));
    }
}
