using BeBoosted.Desktop.Views;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.Tests.Views;

/// <summary>
/// The Board's thumbnail cache (final review I4): one entry per resource, at most 64 of them,
/// the least recently used going first; an image edited since replaces its entry rather than
/// adding one beside it.
/// </summary>
public sealed class BoardThumbnailCacheTests
{
    private static readonly DateTimeOffset Modified = new(2026, 8, 11, 9, 0, 0, TimeSpan.Zero);

    private sealed class Decodes
    {
        public int Count { get; private set; }

        public Func<string?> For(string image) => () =>
        {
            Count++;
            return image;
        };
    }

    [Fact]
    public void TheCache_HoldsAtMost64Thumbnails()
    {
        var cache = new BoardThumbnailCache<string>();
        var decodes = new Decodes();

        for (var i = 0; i < 100; i++)
        {
            cache.GetOrDecode(ResourceId.New(), Modified, 200, decodes.For($"image {i}"));
        }

        Assert.Equal(64, BoardThumbnailCache<string>.Capacity);
        Assert.Equal(64, cache.Count);
    }

    [Fact]
    public void AThumbnailAlreadyHeld_IsNotDecodedAgain()
    {
        var cache = new BoardThumbnailCache<string>();
        var decodes = new Decodes();
        var id = ResourceId.New();

        var first = cache.GetOrDecode(id, Modified, 200, decodes.For("first"));
        var second = cache.GetOrDecode(id, Modified, 200, decodes.For("second"));

        Assert.Equal(("first", "first", 1), (first, second, decodes.Count));
    }

    [Fact]
    public void AnEditedImage_ReplacesItsEntry_RatherThanAddingOne()
    {
        var cache = new BoardThumbnailCache<string>();
        var decodes = new Decodes();
        var id = ResourceId.New();
        cache.GetOrDecode(id, Modified, 200, decodes.For("before"));

        var after = cache.GetOrDecode(id, Modified.AddMinutes(5), 200, decodes.For("after"));

        Assert.Equal(("after", 1, 2), (after, cache.Count, decodes.Count));
    }

    [Fact]
    public void TheLeastRecentlyUsed_IsTheOneLetGo()
    {
        var cache = new BoardThumbnailCache<string>();
        var decodes = new Decodes();
        var ids = Enumerable.Range(0, 64).Select(_ => ResourceId.New()).ToList();
        foreach (var id in ids)
        {
            cache.GetOrDecode(id, Modified, 200, decodes.For("held"));
        }

        // The oldest is used again, so the second oldest is the one let go.
        cache.GetOrDecode(ids[0], Modified, 200, decodes.For("again"));
        cache.GetOrDecode(ResourceId.New(), Modified, 200, decodes.For("new"));
        var before = decodes.Count;

        cache.GetOrDecode(ids[0], Modified, 200, decodes.For("again"));
        Assert.Equal(before, decodes.Count);

        cache.GetOrDecode(ids[1], Modified, 200, decodes.For("again"));
        Assert.Equal(before + 1, decodes.Count);
        Assert.Equal(64, cache.Count);
    }

    [Fact]
    public void AWiderThumbnail_DecodesAgain_InPlace_AndANarrowerOneReusesIt()
    {
        var cache = new BoardThumbnailCache<string>();
        var decodes = new Decodes();
        var id = ResourceId.New();
        cache.GetOrDecode(id, Modified, 200, decodes.For("narrow"));

        var wide = cache.GetOrDecode(id, Modified, 400, decodes.For("wide"));
        var reused = cache.GetOrDecode(id, Modified, 200, decodes.For("narrow again"));

        Assert.Equal(("wide", "wide", 1, 2), (wide, reused, cache.Count, decodes.Count));
    }

    [Fact]
    public void AnImageThatWouldNotDecode_IsHeldAsNothing_AndNotTriedAgain()
    {
        var cache = new BoardThumbnailCache<string>();
        var decodes = new Decodes();
        var id = ResourceId.New();
        Func<string?> fails = () =>
        {
            decodes.For("unused")();
            return null;
        };

        Assert.Null(cache.GetOrDecode(id, Modified, 200, fails));
        Assert.Null(cache.GetOrDecode(id, Modified, 200, fails));
        Assert.Equal(1, decodes.Count);
    }

    [Theory]
    [InlineData(1.0, 190)]
    [InlineData(1.5, 285)]
    [InlineData(2.0, 380)]
    [InlineData(3.0, 380)]
    public void TheDecodeWidth_IsTheCardsImageWidth_AtTheScreensScale_AtMostTwice(double scale, int expected)
        => Assert.Equal(expected, BoardThumbnailCache<string>.DecodeWidthFor(scale));
}
