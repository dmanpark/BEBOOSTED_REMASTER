namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One stretch of a note as the reading pane renders it: plain, or highlighted because an
/// annotation or the pinned passage covers it. <see cref="Start"/> is its UTF-16 index in the
/// note's content. Plain data on purpose — the view turns each into a <c>Run</c>, which is an
/// AvaloniaObject and must be made on the UI thread.
/// </summary>
public sealed record NoteSegment(string Text, bool IsHighlighted, int Start);

/// <summary>A pinned passage: where it starts in the note, how long it is, and its text.</summary>
public sealed record PassageRange(int Start, int Length, string Text);

/// <summary>
/// Finds an annotation's passage in its note as the note reads now, and splits the note into
/// highlighted and plain segments. Matching is exact and case-sensitive; no fuzzy matching.
/// </summary>
public static class PassagePlacement
{
    /// <summary>
    /// Where the passage starts: at <paramref name="offset"/> if the text there is still the
    /// passage, otherwise at its first occurrence, otherwise nowhere (null).
    /// </summary>
    public static int? Locate(string content, string text, int offset)
    {
        if (text.Length == 0)
        {
            return null;
        }

        if (offset >= 0
            && (long)offset + text.Length <= content.Length
            && string.CompareOrdinal(content, offset, text, 0, text.Length) == 0)
        {
            return offset;
        }

        var found = content.IndexOf(text, StringComparison.Ordinal);
        return found >= 0 ? found : null;
    }

    /// <summary>
    /// The note as consecutive segments covering <paramref name="content"/> exactly, with the
    /// union of <paramref name="highlights"/> highlighted. Ranges are clipped to the content,
    /// empty ones are ignored, and overlapping or touching ranges merge into one segment, so
    /// neighbouring segments always differ. An empty note has no segments.
    /// </summary>
    public static IReadOnlyList<NoteSegment> Segments(
        string content, IEnumerable<(int Start, int Length)> highlights)
    {
        var merged = new List<(int Start, int End)>();
        foreach (var (start, end) in highlights
            .Select(range => (
                Start: (int)Math.Clamp((long)range.Start, 0, content.Length),
                End: (int)Math.Clamp((long)range.Start + range.Length, 0, content.Length)))
            .Where(range => range.End > range.Start)
            .OrderBy(range => range.Start))
        {
            if (merged.Count > 0 && start <= merged[^1].End)
            {
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, end));
            }
            else
            {
                merged.Add((start, end));
            }
        }

        var segments = new List<NoteSegment>(merged.Count * 2 + 1);
        var position = 0;
        foreach (var (start, end) in merged)
        {
            if (start > position)
            {
                segments.Add(new NoteSegment(content[position..start], false, position));
            }

            segments.Add(new NoteSegment(content[start..end], true, start));
            position = end;
        }

        if (position < content.Length)
        {
            segments.Add(new NoteSegment(content[position..], false, position));
        }

        return segments;
    }
}
