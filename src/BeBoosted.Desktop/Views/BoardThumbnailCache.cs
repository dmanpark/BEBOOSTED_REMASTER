using BeBoosted.Domain;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// The Board's decoded thumbnails (final review I4): one entry per resource, so an image edited
/// since (a newer modified time) replaces its entry instead of adding one beside it; at most
/// <see cref="Capacity"/> entries, the least recently used let go first. Nothing is disposed: an
/// <c>Image</c> may still be showing a thumbnail that has left the cache, so dropping the
/// reference is all this does. Not thread-safe; the Board's view uses it on the UI thread only.
/// Generic so a test can hold strings instead of native bitmaps.
/// </summary>
internal sealed class BoardThumbnailCache<TImage>
    where TImage : class
{
    /// <summary>More than a Board shows at once, few enough to keep the decoded bitmaps small.</summary>
    public const int Capacity = 64;

    /// <summary>
    /// The width a card's image shows at, in device-independent pixels: a 216px card (the three
    /// columns of 216px the Board's grid makes at 728px) less its 12px padding and 1px border on
    /// each side.
    /// </summary>
    public const int DisplayedWidth = 190;

    /// <summary>The most a high-DPI screen multiplies <see cref="DisplayedWidth"/> by.</summary>
    public const double MaxScale = 2;

    private readonly Dictionary<ResourceId, LinkedListNode<Entry>> _entries = [];

    /// <summary>Most recently used first.</summary>
    private readonly LinkedList<Entry> _order = new();

    public int Count => _entries.Count;

    /// <summary>The decode width for a screen at <paramref name="renderScaling"/>: the card's width, at most twice it.</summary>
    public static int DecodeWidthFor(double renderScaling)
        => (int)Math.Ceiling(DisplayedWidth * Math.Clamp(renderScaling, 1, MaxScale));

    /// <summary>
    /// The thumbnail held for this resource when it was made from the same modified time at
    /// least <paramref name="width"/> wide; otherwise <paramref name="decode"/>'s result, which
    /// takes the resource's place. A failed decode (null) is held too, so it is not retried
    /// until the image changes.
    /// </summary>
    public TImage? GetOrDecode(ResourceId id, DateTimeOffset modifiedAt, int width, Func<TImage?> decode)
    {
        if (_entries.TryGetValue(id, out var node))
        {
            _order.Remove(node);
            if (node.Value.ModifiedAt == modifiedAt && node.Value.Width >= width)
            {
                _order.AddFirst(node);
                return node.Value.Image;
            }

            _entries.Remove(id);
        }

        var image = decode();
        _entries[id] = _order.AddFirst(new Entry(id, modifiedAt, width, image));
        while (_entries.Count > Capacity && _order.Last is { } oldest)
        {
            _order.RemoveLast();
            _entries.Remove(oldest.Value.Id);
        }

        return image;
    }

    private sealed record Entry(ResourceId Id, DateTimeOffset ModifiedAt, int Width, TImage? Image);
}
