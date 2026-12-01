using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Application.Projects;

/// <summary>
/// One card on a project's Board: a resource with what the card needs from its File.
/// <see cref="FileLink"/> is the owning File's link kind, null for an ordinary File.
/// <see cref="Title"/> is the display title (the user's own name when set).
/// </summary>
public sealed record BoardCard(
    ResourceId Id,
    ProjectFileId FileId,
    string FileTitle,
    LinkedSourceKind? FileLink,
    ResourceKind Kind,
    string Title,
    string? Extension,
    string? Url,
    string? NotePreview,
    string? StoredPath,
    DateTimeOffset AddedAt,
    DateTimeOffset? PinnedAt);

/// <summary>The Board's two regions: pinned cards in pin order, then every other card newest first.</summary>
public sealed record BoardView(IReadOnlyList<BoardCard> Pinned, IReadOnlyList<BoardCard> Cards);
