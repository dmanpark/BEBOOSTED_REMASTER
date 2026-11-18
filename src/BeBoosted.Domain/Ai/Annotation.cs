namespace BeBoosted.Domain.Ai;

/// <summary>
/// An anchored answer as a note's margin shows it: the answer, whether its provenance needs
/// review, and the resources it cites other than the note it is anchored to.
/// </summary>
public sealed record Annotation(AiAnswer Answer, bool NeedsReview, IReadOnlyList<ResourceId> Citations);
