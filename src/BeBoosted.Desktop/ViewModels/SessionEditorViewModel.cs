using System.Globalization;
using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>Which single block the session editor is scoped to.</summary>
public enum SessionEditorMode
{
    OneOff,
    Repeating,
    New,
}

/// <summary>
/// The session-scoped editor: one block's schedule, and (for a repeating
/// schedule) the opened occurrence's completion. Task fields are read-only
/// context here, and task deletion never appears — the whole-task editor owns
/// both. Cancel and Escape never persist anything.
/// </summary>
public sealed partial class SessionEditorViewModel : ViewModelBase
{
    private readonly CalendarViewModel _owner;
    private readonly int _totalBlockCount;
    private readonly int _position;
    private readonly int _oneOffCount;
    // The persisted block as opened: removal copy names what will actually be
    // removed, never unsaved draft fields.
    private readonly DateOnly? _persistedDate;
    private readonly TimeOnly? _persistedStart;
    private readonly TimeOnly? _persistedEnd;
    private ScheduleSnapshot _snapshot = new(null, null, null, false, []);
    private bool _savedOccurrenceCompleted;
    private string _savedSessionTitle = string.Empty;
    // The move as stored (opened, or last saved): ticked, and its three fields.
    private bool _savedMoving;
    private (DateTimeOffset? Date, TimeSpan? Start, TimeSpan? End) _savedMove;
    private bool _moveFieldsFilled;
    // The series' times while a moved occurrence's own stand in them (Repeats unticked).
    private (TimeSpan? Start, TimeSpan? End)? _seriesTimesBeforeConversion;
    private Action? _pendingConfirmedAction;
    // What the gate continues with: promotion, Skip, or Restore.
    private Action? _pendingGatedAction;

    /// <param name="occurrenceException">
    /// The opened occurrence's exception while it applies (repeating mode); null for none.
    /// </param>
    internal SessionEditorViewModel(
        CalendarViewModel owner,
        SessionEditorMode mode,
        TaskItem task,
        string taskContext,
        CalendarBlock? session,
        DateOnly? occurrenceDate,
        bool isOccurrenceCompleted,
        OccurrenceException? occurrenceException,
        IReadOnlyList<CalendarBlock> allSessions)
    {
        _owner = owner;
        Mode = mode;
        TaskId = task.Id;
        TaskTitle = task.Title;
        TaskContext = taskContext;
        SessionId = session?.Id;
        OccurrenceDate = occurrenceDate;
        _totalBlockCount = allSessions.Count;
        if (session is not null)
        {
            Schedule.Load(session);
            _persistedDate = session.Date;
            _persistedStart = session.StartTime;
            _persistedEnd = session.EndTime;
            SessionTitle = session.Title ?? string.Empty;
        }

        IsOccurrenceCompleted = isOccurrenceCompleted;
        if (mode == SessionEditorMode.Repeating)
        {
            IsOccurrenceSkipped = occurrenceException is { Kind: OccurrenceExceptionKind.Skip };
            if (occurrenceException is
                {
                    Kind: OccurrenceExceptionKind.Moved,
                    MovedDate: { } movedDate,
                    MovedStart: { } movedStart,
                    MovedEnd: { } movedEnd,
                })
            {
                // An occurrence already moved opens with the box ticked and its stored values.
                _moveFieldsFilled = true;
                MoveDate = new DateTimeOffset(movedDate.ToDateTime(TimeOnly.MinValue));
                MoveStart = movedStart.ToTimeSpan();
                MoveEnd = movedEnd.ToTimeSpan();
                IsMovingOccurrence = true;
            }
        }

        if (mode == SessionEditorMode.OneOff)
        {
            (_position, _oneOffCount) = SessionListBuilder.PositionOf(allSessions, session!.Id);
            ScopeLabel = string.Create(
                CultureInfo.InvariantCulture, $"THIS SESSION · {_position} OF {_oneOffCount}");
            if (session.Outcome != BlockOutcome.None)
            {
                ResolvedNote = string.Create(
                    CultureInfo.InvariantCulture,
                    $"Resolved: {OutcomeText(session.Outcome)} · {session.Date:MMM d}");
            }

            var repeatingSiblings = allSessions.Count(s => s.Recurrence is not null);
            if (repeatingSiblings > 0)
            {
                NumberingNote = repeatingSiblings == 1
                    ? "Session numbers count one-off sessions only; the repeating schedule has no number."
                    : "Session numbers count one-off sessions only; repeating schedules have no number.";
            }
        }
        else
        {
            ScopeLabel = mode == SessionEditorMode.Repeating ? "REPEATING SCHEDULE" : "NEW SESSION";
        }

        // Unticking Repeats converts to a one-off: the occurrence section hides,
        // its staged value is discarded on save, and the date field reveals
        // prefilled with the opened occurrence.
        Schedule.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ScheduleFieldsViewModel.HasEndBeforeStart))
            {
                OnPropertyChanged(nameof(CanSave));
            }

            if (e.PropertyName == nameof(ScheduleFieldsViewModel.RepeatsWeekly))
            {
                if (Mode == SessionEditorMode.Repeating && !Schedule.RepeatsWeekly)
                {
                    // The prospective one-off is the opened occurrence where it sits now — a
                    // temporary conversion value, never the series anchor. A moved occurrence
                    // brings its own date and times; the series' times wait for a recheck.
                    if (_savedMoving && _savedMove is ({ } movedDate, { } movedStart, { } movedEnd))
                    {
                        _seriesTimesBeforeConversion = (Schedule.Start, Schedule.End);
                        Schedule.Date = movedDate;
                        Schedule.Start = movedStart;
                        Schedule.End = movedEnd;
                    }
                    else if (OccurrenceDate is { } occurrence)
                    {
                        Schedule.Date = new DateTimeOffset(occurrence.ToDateTime(TimeOnly.MinValue));
                    }

                    // The occurrence section is gone with its checkbox: the staged value is
                    // discarded now, so rechecking cannot resurrect it. Only the stored
                    // completion (_savedOccurrenceCompleted) comes back on the recheck.
                    IsOccurrenceCompleted = false;
                    // A staged move goes the same way.
                    IsMovingOccurrence = false;
                }
                else if (Mode == SessionEditorMode.Repeating && _persistedDate is { } anchor)
                {
                    // Rechecking Repeats returns to the series: the persisted
                    // anchor comes back, never a silent rebase to the occurrence.
                    Schedule.Date = new DateTimeOffset(anchor.ToDateTime(TimeOnly.MinValue));
                    // So do the series' times a moved occurrence's own replaced: never a
                    // silent change of the series to one occurrence's times.
                    if (_seriesTimesBeforeConversion is { } series)
                    {
                        _seriesTimesBeforeConversion = null;
                        Schedule.Start = series.Start;
                        Schedule.End = series.End;
                    }

                    // And a stored move comes back as stored (H1e, controller's ruling R3):
                    // turning Repeats off and on again changes nothing about the move, so Save
                    // never restores an occurrence the user did not untick. The stored
                    // completion comes back the same way (H8, the owner's ruling of 2026-11-16),
                    // so Save never reopens an occurrence the user did not untick, deleting its
                    // ledger row and note. A staged move on an occurrence that was not moved
                    // stays discarded, and so does a staged completion change.
                    IsOccurrenceCompleted = _savedOccurrenceCompleted;
                    if (_savedMoving)
                    {
                        (MoveDate, MoveStart, MoveEnd) = _savedMove;
                        IsMovingOccurrence = true;
                    }
                }

                OnPropertyChanged(nameof(ShowOccurrenceSection));
                OnPropertyChanged(nameof(ShowDateField));
                OnPropertyChanged(nameof(ShowCompletionOption));
                OnPropertyChanged(nameof(ShowSkipAction));
                OnPropertyChanged(nameof(ShowRestoreAction));
                OnPropertyChanged(nameof(ShowMoveOption));
                OnPropertyChanged(nameof(ShowMoveFields));
            }
        };

        MarkSaved();
    }

    internal TaskId TaskId { get; }

    internal CalendarBlockId? SessionId { get; }

    /// <summary>The occurrence the completion checkbox applies to (repeating mode).</summary>
    internal DateOnly? OccurrenceDate { get; }

    public SessionEditorMode Mode { get; }

    /// <summary>"THIS SESSION · 2 OF 3" · "REPEATING SCHEDULE" · "NEW SESSION".</summary>
    public string ScopeLabel { get; }

    /// <summary>Card automation name, word-spelled per the spec's Accessibility section.</summary>
    public string AccessibleName => Mode switch
    {
        SessionEditorMode.OneOff => string.Create(
            CultureInfo.InvariantCulture, $"Session {_position} of {_oneOffCount} — {TaskTitle}"),
        SessionEditorMode.Repeating => $"Repeating schedule — {TaskTitle}",
        _ => $"New session — {TaskTitle}",
    };

    /// <summary>The parent task's title — read-only context, never editable here.</summary>
    public string TaskTitle { get; }

    /// <summary>
    /// This sitting's own name ("Jane Eyre 1-10"). Empty keeps the Task's title,
    /// which is what the placeholder shows.
    /// </summary>
    [ObservableProperty]
    public partial string SessionTitle { get; set; } = string.Empty;

    public string TitlePlaceholder => TaskTitle;

    /// <summary>"DECA · due Sun, Aug 16" — project and deadline context, possibly empty.</summary>
    public string TaskContext { get; }

    public bool ShowEditWholeTask => Mode != SessionEditorMode.New;

    /// <summary>Mixed-task honesty: numbering counts one-off sessions only.</summary>
    public string? NumberingNote { get; }

    /// <summary>"Resolved: Didn't happen · Aug 18" for explicitly opened history.</summary>
    public string? ResolvedNote { get; }

    public ScheduleFieldsViewModel Schedule { get; } = new();

    /// <summary>Repeating mode hides the anchor date; unticking Repeats reveals it.</summary>
    public bool ShowDateField => Mode != SessionEditorMode.Repeating || !Schedule.RepeatsWeekly;

    public bool ShowOccurrenceSection => Mode == SessionEditorMode.Repeating && Schedule.RepeatsWeekly;

    public string OccurrenceSectionLabel => OccurrenceDate is { } occurrence
        ? "THIS OCCURRENCE · "
            + occurrence.ToString("ddd, MMM d", CultureInfo.InvariantCulture).ToUpperInvariant()
        : string.Empty;

    [ObservableProperty]
    public partial bool IsOccurrenceCompleted { get; set; }

    public string OccurrenceCheckboxText => "Mark this occurrence complete";

    public string OccurrenceNote => OccurrenceDate is { } occurrence
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"Only {occurrence:ddd, MMM d}. Other occurrences aren't affected.")
        : string.Empty;

    public string SeriesNote =>
        "Time and weekday changes apply to every occurrence of this schedule.";

    // ---- One occurrence skipped, moved, or restored (H1) ----
    // The opened occurrence is named by its original date (OccurrenceDate) everywhere: the
    // label, the sentence, and every call into the service. A move is staged and saved with
    // the schedule; Skip and Restore act at once, through the same gate as Edit whole task.

    /// <summary>The opened occurrence is skipped: no completion or move, only Restore.</summary>
    public bool IsOccurrenceSkipped { get; }

    /// <summary>`moved` or `skipped` while the occurrence is stored that way; null otherwise.</summary>
    public string? OccurrenceChip => Mode != SessionEditorMode.Repeating ? null
        : IsOccurrenceSkipped ? "skipped"
        : _savedMoving ? "moved"
        : null;

    /// <summary>The chip as the section heading draws it: upper-case, like the label beside it.</summary>
    public string? OccurrenceChipLabel => OccurrenceChip?.ToUpperInvariant();

    public bool HasOccurrenceChip => OccurrenceChip is not null;

    public bool ShowCompletionOption => ShowOccurrenceSection && !IsOccurrenceSkipped;

    /// <summary>
    /// Never on a skipped occurrence, and never on one that is complete or ticked complete
    /// (ruling 5): a staged reopen does not offer it either, so the gate's Discard cannot
    /// skip a completed occurrence.
    /// </summary>
    public bool ShowSkipAction => ShowOccurrenceSection && !IsOccurrenceSkipped
        && !IsOccurrenceCompleted && !_savedOccurrenceCompleted;

    public bool ShowRestoreAction => ShowOccurrenceSection && IsOccurrenceSkipped;

    public bool ShowMoveOption => ShowOccurrenceSection && !IsOccurrenceSkipped;

    public bool ShowMoveFields => ShowMoveOption && IsMovingOccurrence;

    /// <summary>"Move only this occurrence": reveals DATE, START and END when ticked.</summary>
    [ObservableProperty]
    public partial bool IsMovingOccurrence { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset? MoveDate { get; set; }

    [ObservableProperty]
    public partial TimeSpan? MoveStart { get; set; }

    [ObservableProperty]
    public partial TimeSpan? MoveEnd { get; set; }

    public string SkipActionText => "Skip this occurrence";

    public string RestoreActionText => "Restore to the schedule";

    public string MoveCheckboxText => "Move only this occurrence";

    partial void OnIsMovingOccurrenceChanged(bool value)
    {
        // The first tick fills the fields with where the series puts the occurrence; later
        // ticks bring back whatever they held.
        if (value && !_moveFieldsFilled && OccurrenceDate is { } original
            && _persistedStart is { } start && _persistedEnd is { } end)
        {
            _moveFieldsFilled = true;
            MoveDate = new DateTimeOffset(original.ToDateTime(TimeOnly.MinValue));
            MoveStart = start.ToTimeSpan();
            MoveEnd = end.ToTimeSpan();
        }

        OnPropertyChanged(nameof(ShowMoveFields));
    }

    partial void OnIsOccurrenceCompletedChanged(bool value) => OnPropertyChanged(nameof(ShowSkipAction));

    /// <summary>
    /// What the save does with the opened occurrence's exception. Null when there is nothing
    /// to send: a move the user never touched is left out, so a series edit that removes its
    /// weekday takes the exception with it (the addendum's ruling); a staged or changed move
    /// is sent, and a refusal shows inline. False, with the existing field sentence, only when
    /// a ticked move is missing one of its three fields.
    /// </summary>
    internal bool TryBuildOccurrenceExceptionRequest(
        out OccurrenceExceptionRequest? request, out string? error)
    {
        request = null;
        error = null;
        if (!ShowMoveOption || OccurrenceDate is not { } original)
        {
            return true;
        }

        if (!IsMovingOccurrence)
        {
            request = _savedMoving ? OccurrenceExceptionRequest.Restore(original) : null;
            return true;
        }

        if (_savedMoving && (MoveDate, MoveStart, MoveEnd) == _savedMove)
        {
            return true;
        }

        if (MoveDate is not { } date || MoveStart is not { } start || MoveEnd is not { } end)
        {
            error = "Pick a date, start, and end.";
            return false;
        }

        request = OccurrenceExceptionRequest.Move(
            original, DateOnly.FromDateTime(date.Date), TimeOnly.FromTimeSpan(start), TimeOnly.FromTimeSpan(end));
        return true;
    }

    /// <summary>Skips the opened occurrence at once; a dirty draft is resolved by the gate first.</summary>
    [RelayCommand]
    private void SkipOccurrence()
    {
        if (ShowSkipAction)
        {
            ContinueThroughGate(() => _owner.SkipOccurrenceFromSessionEditor(this));
        }
    }

    /// <summary>Puts a skipped occurrence back at once; a dirty draft is resolved by the gate first.</summary>
    [RelayCommand]
    private void RestoreOccurrence()
    {
        if (ShowRestoreAction)
        {
            ContinueThroughGate(() => _owner.RestoreOccurrenceFromSessionEditor(this));
        }
    }

    public string SaveButtonText => Mode switch
    {
        SessionEditorMode.Repeating => "Save schedule",
        SessionEditorMode.New => "Add session",
        _ => "Save session",
    };

    public string? RemoveButtonText => Mode switch
    {
        SessionEditorMode.OneOff => "Remove this session",
        SessionEditorMode.Repeating => "Remove schedule",
        _ => null,
    };

    [ObservableProperty]
    public partial bool IsStale { get; internal set; }

    /// <summary>Save is held while stale, or while END sits at/before START (frame 4n).</summary>
    public bool CanSave => !IsStale && !Schedule.HasEndBeforeStart;

    public string StaleNotice =>
        "This session no longer exists — it was removed elsewhere. Cancel to go back.";

    [ObservableProperty]
    public partial ConfirmationPrompt? Confirmation { get; private set; }

    [ObservableProperty]
    public partial GatePrompt? Gate { get; private set; }

    [ObservableProperty]
    public partial string? Error { get; internal set; }

    /// <summary>The body dims and goes inert while a confirmation or gate is open.</summary>
    public bool HasActivePrompt => Confirmation is not null || Gate is not null;

    /// <summary>Stale fields are inert too — Cancel is the emphasized exit (frame 4m left).</summary>
    public bool BodyEnabled => !IsStale && !HasActivePrompt;

    partial void OnConfirmationChanged(ConfirmationPrompt? value)
    {
        OnPropertyChanged(nameof(HasActivePrompt));
        OnPropertyChanged(nameof(BodyEnabled));
    }

    partial void OnGateChanged(GatePrompt? value)
    {
        OnPropertyChanged(nameof(HasActivePrompt));
        OnPropertyChanged(nameof(BodyEnabled));
    }

    partial void OnIsStaleChanged(bool value)
    {
        OnPropertyChanged(nameof(BodyEnabled));
        OnPropertyChanged(nameof(CanSave));
    }

    internal bool IsDirty
        => Schedule.IsDirtyAgainst(_snapshot)
            || IsOccurrenceCompleted != _savedOccurrenceCompleted
            || SessionTitle != _savedSessionTitle
            || IsMovingOccurrence != _savedMoving
            || (IsMovingOccurrence && (MoveDate, MoveStart, MoveEnd) != _savedMove);

    /// <summary>The dirty snapshot advances to the just-persisted values.</summary>
    internal void MarkSaved()
    {
        _snapshot = Schedule.Capture();
        _savedOccurrenceCompleted = IsOccurrenceCompleted;
        _savedSessionTitle = SessionTitle;
        _savedMoving = IsMovingOccurrence;
        _savedMove = (MoveDate, MoveStart, MoveEnd);
        Error = null; // an earlier failure never outlives this success
        OnPropertyChanged(nameof(OccurrenceChip));
        OnPropertyChanged(nameof(OccurrenceChipLabel));
        OnPropertyChanged(nameof(HasOccurrenceChip));
        OnPropertyChanged(nameof(ShowSkipAction));
    }

    /// <summary>Escape's first stop: an open confirmation or gate dismisses before anything navigates.</summary>
    internal bool DismissActivePrompt()
    {
        if (Confirmation is null && Gate is null)
        {
            return false;
        }

        Confirmation = null;
        Gate = null;
        _pendingConfirmedAction = null;
        _pendingGatedAction = null;
        return true;
    }

    [RelayCommand]
    private void Save()
    {
        if (!CanSave)
        {
            // Frame 4n: the END-pinned message is authoritative; a direct
            // command execution performs nothing at all.
            return;
        }

        _owner.SaveSession(this);
    }

    [RelayCommand]
    private void Cancel() => _owner.CancelSession(this);

    /// <summary>
    /// Promotes to the whole-task editor — the one path up a scope level, gated
    /// on a dirty session draft. Promotion has no return leg: closing the
    /// whole-task editor restores focus to the original invoker.
    /// </summary>
    [RelayCommand]
    private void EditWholeTask()
    {
        if (Mode == SessionEditorMode.New)
        {
            return;
        }

        ContinueThroughGate(() => _owner.PromoteToWholeTask(this));
    }

    /// <summary>
    /// A clean draft continues at once; a dirty one first asks to save or discard it, and
    /// the chosen answer continues with <paramref name="next"/>.
    /// </summary>
    private void ContinueThroughGate(Action next)
    {
        if (!IsDirty)
        {
            next();
            return;
        }

        _pendingGatedAction = next;
        Gate = new GatePrompt(
            "You have unsaved session changes.",
            Mode == SessionEditorMode.Repeating ? "Save schedule and continue" : "Save session and continue");
    }

    [RelayCommand]
    private void GateSaveAndContinue()
    {
        if (!CanSave)
        {
            // The same frame-4n restriction as Save itself: the gate holds until
            // the pinned field error is corrected (its button is disabled too).
            return;
        }

        var next = _pendingGatedAction;
        _pendingGatedAction = null;
        Gate = null;
        if (_owner.TrySaveSession(this, out _))   // persists + announces once; no return/close
        {
            next?.Invoke();
        }

        // Failure: Error/IsStale is set and the session editor stays put.
    }

    /// <summary>The discarded draft vanishes with the editor — what continues replaces or closes it.</summary>
    [RelayCommand]
    private void GateDiscardAndContinue()
    {
        var next = _pendingGatedAction;
        _pendingGatedAction = null;
        Gate = null;
        next?.Invoke();
    }

    [RelayCommand]
    private void GateKeepEditing()
    {
        _pendingGatedAction = null;
        Gate = null;
    }

    [RelayCommand]
    private void RequestRemove()
    {
        if (Mode == SessionEditorMode.New)
        {
            return;
        }

        Confirmation = BuildRemoveConfirmation();
        _pendingConfirmedAction = () => _owner.RemoveSessionFromSessionEditor(this);
    }

    [RelayCommand]
    private void ConfirmPrompt()
    {
        var pending = _pendingConfirmedAction;
        Confirmation = null;
        _pendingConfirmedAction = null;
        pending?.Invoke();
    }

    [RelayCommand]
    private void KeepPrompt()
    {
        Confirmation = null;
        _pendingConfirmedAction = null;
    }

    private ConfirmationPrompt BuildRemoveConfirmation()
    {
        if (Mode == SessionEditorMode.Repeating)
        {
            return new ConfirmationPrompt(
                "Remove the repeating schedule? Every occurrence and its completion history "
                + "go with it. The task stays.",
                "Remove schedule",
                IsTaskDeletion: false);
        }

        var date = _persistedDate is { } d
            ? d.ToString("ddd, MMM d", CultureInfo.InvariantCulture)
            : string.Empty;
        var times = _persistedStart is { } start && _persistedEnd is { } end
            ? CopyTimeRange(start, end)
            : string.Empty;
        var consequence = WholeTaskEditorViewModel.KeepConsequence(_totalBlockCount - 1);
        return new ConfirmationPrompt(
            $"Remove this session — {date} · {times}? {consequence}",
            "Remove session",
            IsTaskDeletion: false);
    }

    /// <summary>Confirmation copy uses the tight "9:00–10:00 AM" range (frames 4i–4k).</summary>
    internal static string CopyTimeRange(TimeOnly start, TimeOnly end)
    {
        var sameMeridiem = start.Hour < 12 == end.Hour < 12;
        var startText = start.ToString(sameMeridiem ? "h:mm" : "h:mm tt", CultureInfo.InvariantCulture);
        return $"{startText}–{end.ToString("h:mm tt", CultureInfo.InvariantCulture)}";
    }

    private static string OutcomeText(BlockOutcome outcome) => outcome switch
    {
        BlockOutcome.Done => "Done",
        BlockOutcome.NeedsMoreTime => "Needs more time",
        _ => "Didn't happen",
    };
}
