namespace BeBoosted.Domain.Ai;

/// <summary>
/// Where an annotation sits: the note it was asked about, the selected passage, and the
/// passage's UTF-16 offset into the note's content at the time of asking.
/// </summary>
public sealed record PassageAnchor(ResourceId ResourceId, string Text, int Offset);
