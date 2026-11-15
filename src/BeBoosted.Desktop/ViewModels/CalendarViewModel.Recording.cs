using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// H3c, the Calendar's half: the entries every undoable change records on the ledger, in the
/// owner's words, built when the change is made (ruling 4), and the run of key presses that makes
/// one entry (ruling 5). An entry is recorded only once its change has committed; a refused or
/// failed change records nothing. The entries the other surfaces record (Today, the editors,
/// Projects) are built here too, so every surface words a kind of change the same way.
/// </summary>
public sealed partial class CalendarViewModel
{
    /// <summary>
    /// The entry the newest key press recorded, with what the next press needs to join it: the
    /// key (a nudge or a resize), the session and occurrence, and how the press left the session.
    /// </summary>
    private KeyRun? _keyRun;

    private sealed record KeyRun(
        IUndoEntry Entry, PlaceChange Change, CalendarBlockId Id, DateOnly OccurrenceDate, SessionFields? Left);

    /// <summary>
    /// The fields of a session any write to it changes. Equal before a press and after the press
    /// before it, nothing wrote to the session in between.
    /// </summary>
    private sealed record SessionFields(
        string? Title,
        DateOnly Date,
        TimeOnly Start,
        TimeOnly End,
        bool IsRepeating,
        BlockOutcome Outcome,
        DateTimeOffset? OutcomeRecordedAt,
        DateTimeOffset ModifiedAt)
    {
        public static SessionFields? Of(CalendarBlock? block)
            => block is null
                ? null
                : new(
                    block.Title, block.Date, block.StartTime, block.EndTime, block.Recurrence is not null,
                    block.Outcome, block.OutcomeRecordedAt, block.ModifiedAt);
    }

    private static bool IsKey(PlaceChange change) => change is PlaceChange.MoveKey or PlaceChange.ResizeKey;

    private static bool IsResize(PlaceChange change) => change is PlaceChange.Resize or PlaceChange.ResizeKey;

    /// <summary>
    /// A one-off session or a whole series moved, from the Week; <paramref name="shownOn"/> is the
    /// occurrence a series was moved from. A move to the date and start it already has (a drag
    /// released on its own place) keeps its length too, so it changes nothing and writes nothing.
    /// </summary>
    internal void MoveBlock(CalendarBlockId id, DateOnly date, TimeOnly start, PlaceChange change, DateOnly? shownOn)
        => Reschedule(
            id, change, shownOn,
            unchanged: stored => stored.Date == date && stored.StartTime == start,
            write: () =>
            {
                var block = _calendar.MoveBlock(id, date, start, out var moved);
                return (block, moved);
            });

    /// <summary>A one-off session or a whole series resized, from the Week; to the end it already has, it writes nothing.</summary>
    internal void ResizeBlockTo(CalendarBlockId id, TimeOnly end, PlaceChange change)
        => Reschedule(
            id, change, shownOn: null,
            unchanged: stored => stored.EndTime == end,
            write: () =>
            {
                var block = _calendar.ResizeBlock(id, end, out var resized);
                return (block, resized);
            });

    /// <summary>
    /// One occurrence already moved off its series, moved or resized on the Week. A press of the
    /// same key as the newest entry's, on the same occurrence, joins that entry when the occurrence
    /// is still where that entry left it.
    /// </summary>
    internal void MoveOccurrence(
        CalendarBlockId id, DateOnly originalDate, DateOnly date, TimeOnly start, TimeOnly end, PlaceChange change)
    {
        var run = RunJoinedBy(change, id, originalDate);
        var moved = false;
        OccurrenceChange? record = null;
        TryMutate(
            () => moved = _calendar.MoveOccurrence(id, originalDate, date, start, end, out record),
            refresh: RebuildAndAnnounceIf(() => moved));
        if (record is null)
        {
            return;
        }

        var joined = run is { Entry: OccurrenceUndoEntry { Change: var first } } && first.After == record.Before
            ? OccurrenceEntry(record with { Title = first.Title, Before = first.Before }, change)
            : null;
        OfferStep(OccurrenceEntry(record, change), joined, run, change, id, originalDate, left: null);
    }

    /// <summary>
    /// One write that moves or resizes a one-off session or a whole series, then its entry. A key
    /// press joins the newest entry when that is the same key's on the same session and the session
    /// is exactly as that entry left it; anything that wrote to it in between and is not an entry
    /// (an editor's Save, a Reopen) starts a new one, so an undo never takes that write back too.
    /// A change that changes nothing (<paramref name="unchanged"/> of the session as stored) writes
    /// nothing, records nothing and announces nothing, as one occurrence's move already does: a
    /// write would stamp the session, and the entry before it, which matches the session exactly,
    /// would turn stale though nothing the user can see had changed. The view is rebuilt either
    /// way, so a drag's preview never outlives the gesture.
    /// </summary>
    private void Reschedule(
        CalendarBlockId id,
        PlaceChange change,
        DateOnly? shownOn,
        Func<CalendarBlock, bool> unchanged,
        Func<(CalendarBlock Block, RescheduledSession Record)> write)
    {
        var run = RunJoinedBy(change, id, default);
        var changed = false;
        RescheduledSession? record = null;
        SessionFields? left = null;
        TryMutate(
            () =>
            {
                // A session that is gone goes on to the write, which refuses it as before.
                var stored = _calendar.GetBlock(id);
                if (stored is not null && unchanged(stored))
                {
                    return;
                }

                if (run is not null && SessionFields.Of(stored) != run.Left)
                {
                    run = null;
                }

                var (block, rescheduled) = write();
                (record, left, changed) = (rescheduled, SessionFields.Of(block), true);
            },
            refresh: RebuildAndAnnounceIf(() => changed));
        if (record is null)
        {
            return;
        }

        var joined = run is { Entry: MoveUndoEntry { Moved: var first } }
            ? new RescheduledSession(first.Title, first.Before, record.After)
            : null;
        OfferStep(
            RescheduledEntry(record, change, shownOn),
            joined is null ? null : new MoveUndoEntry(_calendar, joined, RescheduledText(joined, change, shownOn)),
            run, change, id, default, left);
    }

    /// <summary>The run a press of <paramref name="change"/> on this session joins, if the newest entry is that run's.</summary>
    private KeyRun? RunJoinedBy(PlaceChange change, CalendarBlockId id, DateOnly occurrenceDate)
        => IsKey(change)
            && _keyRun is { } run
            && run.Change == change
            && run.Id == id
            && run.OccurrenceDate == occurrenceDate
            && ReferenceEquals(_ledger.Newest, run.Entry)
                ? run
                : null;

    /// <summary>
    /// Puts the run's <paramref name="joined"/> entry in the place of the run it joins (its time the
    /// latest press's), or else records the press's <paramref name="own"/> entry, and offers it on
    /// the toast as <see cref="Offer"/> does. A replace refused because another entry was recorded
    /// meanwhile records the press's own step, never the joined one: that one would start from
    /// where the run began and overlap the run's entry still on the ledger. Nothing is recorded
    /// when the press has no entry of its own and joins nothing.
    /// </summary>
    private void OfferStep(
        IUndoEntry? own,
        IUndoEntry? joined,
        KeyRun? run,
        PlaceChange change,
        CalendarBlockId id,
        DateOnly occurrenceDate,
        SessionFields? left)
    {
        IUndoEntry entry;
        if (run is not null && joined is not null && _ledger.TryReplaceNewest(run.Entry, joined))
        {
            entry = joined;
        }
        else if (own is not null)
        {
            entry = own;
            _ledger.Record(own);
        }
        else
        {
            return;
        }

        _keyRun = IsKey(change) ? new KeyRun(entry, change, id, occurrenceDate, left) : null;
        _visibleToastEntry = entry;
        ShowUndoToast(entry.Description);
    }

    // ---- The entries, as every surface words them ----

    /// <summary><c>Scheduled “Essay” · Mon 9:00 AM</c>: the session the schedule created, by its id.</summary>
    internal ScheduleUndoEntry ScheduledEntry(ScheduledSession scheduled)
        => new(
            _calendar, scheduled,
            UndoEntryText.Scheduled(scheduled.Title, scheduled.Session.Date, scheduled.Session.StartTime));

    /// <summary>A move or resize's entry; null when it left the session's date, start and end as they were.</summary>
    internal MoveUndoEntry? RescheduledEntry(RescheduledSession moved, PlaceChange change, DateOnly? shownOn)
        => (moved.Before.Date, moved.Before.StartTime, moved.Before.EndTime)
            == (moved.After.Date, moved.After.StartTime, moved.After.EndTime)
                ? null
                : new MoveUndoEntry(_calendar, moved, RescheduledText(moved, change, shownOn));

    /// <summary>Today's Change time: a move when the date or start changed, else a resize; null when nothing did.</summary>
    internal MoveUndoEntry? ChangeTimeEntry(RescheduledSession moved)
        => RescheduledEntry(
            moved,
            moved.Before.Date == moved.After.Date && moved.Before.StartTime == moved.After.StartTime
                ? PlaceChange.Resize
                : PlaceChange.Move,
            shownOn: null);

    /// <summary>
    /// <c>Moved “Essay” to Thu 4:00 PM</c> (the weekday on every move: a series names the occurrence
    /// it was moved from, which keeps its day) or <c>Resized “Essay” to 1 h 30</c> (the new length).
    /// </summary>
    private static string RescheduledText(RescheduledSession moved, PlaceChange change, DateOnly? shownOn)
        => IsResize(change)
            ? UndoEntryText.Resized(moved.Title, moved.After.EndTime - moved.After.StartTime)
            : UndoEntryText.Moved(
                moved.Title,
                moved.After.IsRepeating ? shownOn ?? moved.After.Date : moved.After.Date,
                moved.After.StartTime);

    /// <summary>
    /// One occurrence's change: <c>Restored “Gym” on Tue, Nov 11</c> when it left no exception (a move
    /// back to where the series puts it is a restore), <c>Skipped “Gym” on Tue, Nov 11</c>, <c>Resized “Gym”
    /// to 1 h 30</c> for a resize, and otherwise <c>Moved “Gym” on Tue, Nov 11 to Wed 7:00 AM</c>.
    /// </summary>
    internal OccurrenceUndoEntry OccurrenceEntry(OccurrenceChange change, PlaceChange how)
    {
        var text = change.After switch
        {
            null => UndoEntryText.Restored(change.Title, change.OccurrenceDate),
            { MovedDate: { } date, MovedStart: { } start, MovedEnd: { } end } => IsResize(how)
                ? UndoEntryText.Resized(change.Title, end - start)
                : UndoEntryText.MovedOccurrence(change.Title, change.OccurrenceDate, date, start),
            _ => UndoEntryText.Skipped(change.Title, change.OccurrenceDate),
        };
        return new OccurrenceUndoEntry(_calendar, change, text);
    }

    /// <summary>
    /// An editor's removal: <c>Removed the repeating schedule of “Gym”</c>, <c>Removed a session of
    /// “Essay” · Thu 4:00 PM</c>, or for more than one session <c>Unscheduled all 3 sessions of “Essay”</c>.
    /// </summary>
    internal RemovalUndoEntry RemovalEntry(RemovedSessions removed)
        => new(
            _calendar, removed,
            removed.Sessions switch
            {
                [{ Session.IsRepeating: true }] => UndoEntryText.RemovedTheRepeatingSchedule(removed.Title),
                [{ Session: var only }] => UndoEntryText.RemovedASession(removed.Title, only.Date, only.StartTime),
                var all => UndoEntryText.UnscheduledAll(removed.Title, all.Count),
            });

    /// <summary>
    /// <c>Marked “Essay” done</c>, <c>… needs more time · 40 min left</c> or <c>… didn't happen</c>. The
    /// minutes left are the ones the outcome wrote: the service always writes them on Needs more
    /// time's ledger row.
    /// </summary>
    internal OutcomeUndoEntry OutcomeEntry(RecordedOutcome recorded, PlanningProposalId? remainderDraft = null)
        => new(
            _calendar, recorded, remainderDraft,
            recorded.Outcome switch
            {
                BlockOutcome.NeedsMoreTime => UndoEntryText.NeedsMoreTime(
                    recorded.Title, recorded.After.LedgerRow?.RemainingMinutes ?? 0),
                BlockOutcome.DidntHappen => UndoEntryText.DidntHappen(recorded.Title),
                _ => UndoEntryText.MarkedDone(recorded.Title),
            });
}
