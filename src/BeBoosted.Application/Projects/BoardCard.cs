using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Application.Projects;

/// <summary>
/// One card on a project's Board: a resource with what the card needs from its File.
/// <see cref="FileLink"/> is the owning File's link kind, null for an ordinary File.
/// <see cref="Title"/> is the display title (the user's own name when set).
/// <see cref="OriginalFileName"/> and <see cref="ModifiedAt"/> are what a document's body and an
/// image's cached thumbnail need, so the Board reads no row per card; <see cref="GroupId"/> is
/// the group in its File the card sits in, for Move to.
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
    DateTimeOffset? PinnedAt,
    string? OriginalFileName,
    DateTimeOffset ModifiedAt,
    ResourceGroupId? GroupId);

/// <summary>The Board's two regions: pinned cards in pin order, then every other card newest first.</summary>
public sealed record BoardView(IReadOnlyList<BoardCard> Pinned, IReadOnlyList<BoardCard> Cards);

/// <summary>
/// What a card move reports for its notice: how many cards moved, and how many of their
/// documents are still outside their new folder (in use by another program, or waiting on a
/// reconcile that failed or was deferred). The move has succeeded either way.
/// </summary>
public sealed record CardMoveResult(int Moved, int Waiting);
