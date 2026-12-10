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
/// <see cref="Detached"/> is how many of the cards left their project and, in the same unit,
/// were detached from the items they were attached to there.
/// </summary>
public sealed record CardMoveResult(int Moved, int Waiting, int Detached = 0);

/// <summary>
/// What a File move reports: how many of its documents are still outside its new folder (see
/// <see cref="CardMoveResult"/>), and how many of its cards were detached, in the move's own
/// unit, from items in the project it left.
/// </summary>
public sealed record FileMoveResult(int Waiting, int Detached);
