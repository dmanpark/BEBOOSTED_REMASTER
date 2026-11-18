using System.Globalization;
using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using Serilog;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// Swap or push on drop (H2), the Week grid's half. Both gestures ask the service at the landing
/// point: a session moved on the grid (at the pointer's release, never inside a move, so key
/// presses and resizes keep today's behavior) and an Inbox task dropped on it. What a drop can
/// displace comes from <see cref="CalendarService.GetDisplaceableSessions(SessionRef, DateOnly, TimeOnly)"/>,
/// whether Swap is offered from <see cref="CalendarService.CanSwap"/>, and what a push would move,
/// and whether it fits, from <see cref="CalendarService.PreviewPush(SessionRef, DateOnly, TimeOnly)"/>:
/// this re-derives none of them. Nothing displaceable overlapped means today's path, no flyout.
/// </summary>
public sealed partial class CalendarViewModel
{
    /// <summary>
    /// The flyout for a session moved on the grid and released at <paramref name="date"/> and
    /// <paramref name="start"/>, or null when the release takes today's path. Only a session that
    /// moves on its own asks: a local one-off, with or without an outcome, or an occurrence already
    /// moved off its series. An ordinary repeating occurrence moves its series and a proposal moves
    /// in its draft, as before. A read that fails takes today's path too, which reports through its
    /// own guard if the store is failing.
    /// </summary>
    internal DropResolutionViewModel? ResolveDrop(CalendarBlockViewModel block, DateOnly date, TimeOnly start)
    {
        if (!MovesOnItsOwn(block))
        {
            return null;
        }

        var dragged = SessionOf(block);
        var displaced = ReadOrNothing(() => _calendar.GetDisplaceableSessions(dragged, date, start));
        if (displaced.Count == 0)
        {
            return null;
        }

        // Swap is offered for exactly one overlapped session, and only when the service would take it.
        var swapTarget = displaced.Count == 1 && SwapIsAccepted(dragged, displaced[0].Session) ? displaced[0] : null;
        return Resolution(
            block, null, date, start, displaced, swapTarget,
            ReadOrNull(() => _calendar.PreviewPush(dragged, date, start)));
    }

    /// <summary>
    /// The flyout for an Inbox task dropped at <paramref name="date"/> and <paramref name="start"/>,
    /// or null when the drop schedules it as today. An Inbox drop is never offered Swap.
    /// </summary>
    internal DropResolutionViewModel? ResolveDrop(TaskId taskId, DateOnly date, TimeOnly start)
    {
        var displaced = ReadOrNothing(() => _calendar.GetDisplaceableSessions(taskId, date, start));
        return displaced.Count == 0
            ? null
            : Resolution(
                null, taskId, date, start, displaced, swapTarget: null,
                ReadOrNull(() => _calendar.PreviewPush(taskId, date, start)));
    }

    /// <summary>
    /// The second ghost while a session hovers over the grid: where a push would put the first
    /// session it moves, or null. The surface asks only when the snapped date or start changes.
    /// Nothing a read throws leaves here: a hover draws no ghost instead and reports nothing.
    /// </summary>
    internal SessionPlace? DisplacedGhostFor(CalendarBlockViewModel block, DateOnly date, TimeOnly start)
        => MovesOnItsOwn(block)
            ? GhostOf(
                () => _calendar.GetDisplaceableSessions(SessionOf(block), date, start),
                () => _calendar.PreviewPush(SessionOf(block), date, start))
            : null;

    /// <summary>The same while an Inbox task hovers over the grid.</summary>
    internal SessionPlace? DisplacedGhostFor(TaskId taskId, DateOnly date, TimeOnly start)
        => GhostOf(
            () => _calendar.GetDisplaceableSessions(taskId, date, start),
            () => _calendar.PreviewPush(taskId, date, start));

    /// <summary>
    /// Swap: the two exchange date and start, each keeping its length. One write, one reload and
    /// one announcement, and one undo entry offered on the toast; a refusal reaches the notice
    /// sink unchanged and the rebuild puts the dragged session back.
    /// </summary>
    internal void SwapOnDrop(DropResolutionViewModel drop)
    {
        if (drop.Block is not { } block || drop.SwapTarget is not { } target)
        {
            return;
        }

        SwapOrPushRecord? record = null;
        TryMutate(
            () => record = _calendar.SwapSessions(SessionOf(block), target.Session),
            refresh: RebuildAndAnnounceIf(() => record is not null));
        if (record is { } swapped)
        {
            Offer(new SwapOrPushUndoEntry(_calendar, swapped, $"Swapped “{block.Title}” with “{target.Title}”"));
        }
    }

    /// <summary>
    /// Push: the dragged session (or the Inbox task's new session) at the drop point and the
    /// chain after it, as the service plans it, in one write; then as Swap. The toast counts what
    /// the push moved, less the dragged session.
    /// </summary>
    internal void PushOnDrop(DropResolutionViewModel drop)
    {
        SwapOrPushRecord? record = null;
        TryMutate(
            () => record = drop switch
            {
                { Block: { } block } => _calendar.PushLater(SessionOf(block), drop.Date, drop.Start),
                { TaskId: { } taskId } => _calendar.PushLater(taskId, drop.Date, drop.Start),
                _ => null,
            },
            refresh: RebuildAndAnnounceIf(() => record is not null));
        if (record is { } pushed)
        {
            Offer(new SwapOrPushUndoEntry(_calendar, pushed, PushedText(pushed, drop.Titles)));
        }
    }

    /// <summary>
    /// Keep the overlap: exactly what the gesture does without a flyout, so it records the plain
    /// move's or schedule's entry (H3c, ruling 6).
    /// </summary>
    internal void KeepOverlapOnDrop(DropResolutionViewModel drop)
    {
        if (drop.Block is { } block)
        {
            block.MoveTo(drop.Date, drop.Start);
        }
        else if (drop.TaskId is { } taskId)
        {
            ScheduleTask(taskId, drop.Date, drop.Start);
        }
    }

    private static bool MovesOnItsOwn(CalendarBlockViewModel block)
        => block is { IsSession: true, IsProposal: false, MovesAsSeries: false };

    /// <summary>A session by its original date: an occurrence's place in its series, a one-off's own date.</summary>
    private static SessionRef SessionOf(CalendarBlockViewModel block) => new(block.Id, block.OriginalDate);

    private DropResolutionViewModel Resolution(
        CalendarBlockViewModel? block,
        TaskId? taskId,
        DateOnly date,
        TimeOnly start,
        IReadOnlyList<DisplaceableSession> displaced,
        DisplaceableSession? swapTarget,
        PushPreview? preview)
    {
        // When the chain fits, the Push line counts what it would move; when it does not (or the
        // preview could not be read), the push will be refused, and the line counts what the drop
        // overlaps: the preview's list is then cut short and may be empty.
        var fits = preview is { Fits: true, Pushed.Count: > 0 } ? preview : null;
        var pushText = fits is { Pushed: var chain }
            ? chain.Count == 1 ? $"Push {chain[0].Title} later" : SessionsText("Push", chain.Count)
            : displaced.Count == 1 ? $"Push {displaced[0].Title} later" : SessionsText("Push", displaced.Count);

        var titles = new Dictionary<SessionRef, string>();
        foreach (var session in displaced)
        {
            titles[session.Session] = session.Title;
        }

        foreach (var session in fits?.Pushed ?? [])
        {
            titles[session.Session] = session.Title;
        }

        return new DropResolutionViewModel(
            this, block, taskId, date, start, swapTarget, pushText, fits?.Pushed[0].To, titles);
    }

    /// <summary><c>Push 3 sessions later</c> or <c>Pushed 3 sessions later</c>.</summary>
    private static string SessionsText(string verb, int count)
        => string.Create(CultureInfo.CurrentCulture, $"{verb} {count} sessions later");

    /// <summary>
    /// The push's toast: the moved sessions less the dragged one, which leads the record when the
    /// push created nothing. One is named; more are counted.
    /// </summary>
    private string PushedText(SwapOrPushRecord record, IReadOnlyDictionary<SessionRef, string> titles)
    {
        var pushed = record.Created is null ? record.Moved.Skip(1).ToList() : [.. record.Moved];
        return pushed.Count == 1
            ? $"Pushed “{TitleOf(pushed[0].Session, titles)}” later"
            : SessionsText("Pushed", pushed.Count);
    }

    /// <summary>
    /// A pushed session's title: as the drop named it, or as the rebuilt grid shows it (a push
    /// keeps the date, so it is on the visible week).
    /// </summary>
    private string TitleOf(SessionRef session, IReadOnlyDictionary<SessionRef, string> titles)
        => titles.TryGetValue(session, out var title)
            ? title
            : Days.SelectMany(day => day.Blocks)
                .FirstOrDefault(block => block.Id == session.Id && block.OriginalDate == session.OccurrenceDate)?.Title
                ?? "(deleted task)";

    private bool SwapIsAccepted(SessionRef dragged, SessionRef target)
    {
        try
        {
            return _calendar.CanSwap(dragged, target);
        }
        catch (Exception error)
        {
            Log.Error(error, "Reading whether a swap fits failed; Swap is not offered");
            return false;
        }
    }

    private static IReadOnlyList<DisplaceableSession> ReadOrNothing(Func<IReadOnlyList<DisplaceableSession>> read)
    {
        try
        {
            return read();
        }
        catch (Exception error)
        {
            Log.Error(error, "Reading what a drop displaces failed; the drop takes today's path");
            return [];
        }
    }

    private static PushPreview? ReadOrNull(Func<PushPreview> read)
    {
        try
        {
            return read();
        }
        catch (Exception error)
        {
            Log.Error(error, "Reading a push preview failed; Push is named from the overlap");
            return null;
        }
    }

    /// <summary>The preview is asked only after the overlap query returned something (it throws where the query is empty).</summary>
    private static SessionPlace? GhostOf(Func<IReadOnlyList<DisplaceableSession>> query, Func<PushPreview> preview)
    {
        try
        {
            return query().Count > 0 && preview() is { Fits: true, Pushed: [var first, ..] } ? first.To : null;
        }
        catch (Exception error)
        {
            Log.Debug(error, "A drop's hover read failed; no displaced ghost is drawn");
            return null;
        }
    }
}
