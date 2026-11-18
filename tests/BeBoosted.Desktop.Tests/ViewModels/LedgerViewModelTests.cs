using System.Globalization;
using Avalonia.Input;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Platform;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// H3d: the session ledger's drawer as view models. Its rows follow the Calendar's one ledger
/// newest first, live (an entry recorded, replaced by a run of key presses, undone, pruned or
/// trimmed at fifty), each `{time} · {description}` with the app's clock; a row's Undo undoes that
/// row's entry by the ledger's one path, gated as Ctrl+Z is. The shell's flag, toggle and Escape
/// step put it in the Horizon's place. Today is Tuesday 11 August 2026; en-US.
/// </summary>
public sealed class LedgerViewModelTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Monday = Tuesday.AddDays(-1);
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);
    private static readonly DateOnly Friday = Tuesday.AddDays(3);

    private const string Stale = "has changed since, so this can't be undone.";
    private const string NewerDraftRefusal = "A newer plan draft is active — discard it before undoing this approval.";

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    /// <summary>A clock the test moves by hand, within today.</summary>
    private sealed class HandClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(Tuesday.ToDateTime(At(14, 10)));

        public DateOnly Today => Tuesday;
    }

    /// <summary>
    /// A keymap whose display string differs from the default one's (the macOS form), and which
    /// remembers the gestures it was asked to show.
    /// </summary>
    private sealed class MacLikeKeymap : IKeymapService
    {
        public List<KeyGesture> Shown { get; } = [];

        public KeyModifiers PrimaryModifier => KeyModifiers.Meta;

        public KeyGesture ComposerGesture => new(Key.J, KeyModifiers.Meta);

        public KeyGesture LedgerGesture => new(Key.L, KeyModifiers.Meta | KeyModifiers.Shift);

        public KeyGesture UndoGesture => new(Key.Z, KeyModifiers.Meta);

        public string DisplayString(KeyGesture gesture)
        {
            Shown.Add(gesture);
            return gesture.Key switch
            {
                Key.L => "⇧⌘L",
                Key.Z => "⌘Z",
                _ => "⌘J",
            };
        }
    }

    /// <summary>The shell over in-memory stores, in en-US; disposing restores the culture.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public Rig(IKeymapService? keymap = null)
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Blocks.Tasks = Tasks;
            Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
            Notes = new InMemorySessionNoteRepository(Blocks);
            Shell = TestShell.Create(
                tasks: Tasks, blocks: Blocks, projects: Projects, completions: Completions,
                outcomeLedger: Outcomes, notes: Notes, clock: Clock, exceptions: Exceptions, keymap: keymap);
            Calendar.ViewKind = CalendarViewKind.Week;
            Calendar.VisibleDate = Tuesday;
        }

        public HandClock Clock { get; } = new();

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryProjectRepository Projects { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemorySessionOutcomeLedger Outcomes { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public InMemorySessionNoteRepository Notes { get; }

        public ShellViewModel Shell { get; }

        public CalendarViewModel Calendar => Shell.Calendar;

        public LedgerViewModel Ledger => Shell.Ledger;

        /// <summary>Each row as the drawer shows it: <c>{time} · {description}</c>, newest first.</summary>
        public List<string> RowTexts => [.. Ledger.Rows.Select(row => $"{row.TimeText} · {row.Description}")];

        public LedgerRowViewModel RowOf(string description)
            => Assert.Single(Ledger.Rows, row => row.Description == description);

        public TaskItem AddTask(string title, int minutes = 60)
        {
            var task = TaskItem.Create(title, Clock.Now, estimatedDuration: TimeSpan.FromMinutes(minutes));
            Tasks.Add(task);
            return task;
        }

        public CalendarBlock AddSession(TaskItem task, DateOnly date, TimeOnly start, TimeOnly end)
        {
            var session = CalendarBlock.CreateTaskSession(task.Id, date, start, end, Clock.Now);
            Blocks.Add(session);
            return session;
        }

        public void Show(CalendarViewKind kind)
        {
            Calendar.ViewKind = kind;
            Calendar.Reload();
        }

        /// <summary>The Week's block for this one-off session.</summary>
        public CalendarBlockViewModel Block(CalendarBlock session)
            => Calendar.Days.SelectMany(day => day.Blocks).Single(block => block.Id == session.Id && !block.IsProposal);

        public CalendarBlock Stored(CalendarBlock session)
            => Blocks.GetById(session.Id) ?? throw new InvalidOperationException("The session is gone.");

        /// <summary>Moves the clock on by <paramref name="minutes"/>, as time passes between changes.</summary>
        public void Later(int minutes) => Clock.Now = Clock.Now.AddMinutes(minutes);

        public WholeTaskEditorViewModel OpenTask(TaskItem task)
        {
            Calendar.OpenTaskEditorForTask(task.Id);
            return Assert.IsType<WholeTaskEditorViewModel>(Calendar.ActiveTaskEditor);
        }

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    // ---- Rows, the empty state and the footer ----

    [Fact]
    public void Rows_AreNewestFirst_EachTheTimeItWasRecordedOnTheAppsClock_ThenItsOwnWords()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        var lab = rig.AddSession(rig.AddTask("Lab report"), Thursday, At(16), At(17));
        rig.Show(CalendarViewKind.Week);

        rig.Block(essay).ToggleSessionDoneCommand.Execute(null);   // 2:10 PM
        rig.Later(32);
        rig.Calendar.UnscheduleBlock(lab.Id);                       // 2:42 PM

        Assert.Equal(
            ["2:42 PM · Unscheduled “Lab report” · Thu 4:00 PM", "2:10 PM · Marked “Essay” done"],
            rig.RowTexts);
        Assert.False(rig.Ledger.IsEmpty);

        // Each row's words are the entry's own, never rebuilt.
        Assert.Equal(
            rig.Calendar.Ledger.Entries.Select(recorded => recorded.Entry.Description),
            rig.Ledger.Rows.Select(row => row.Description));
    }

    [Fact]
    public void WithNothingRecorded_TheLedgerIsEmpty_AndTheFirstChangeFillsIt()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        var changes = new List<string?>();
        rig.Ledger.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        Assert.True(rig.Ledger.IsEmpty);
        Assert.Empty(rig.Ledger.Rows);

        rig.Block(essay).ToggleSessionDoneCommand.Execute(null);

        Assert.False(rig.Ledger.IsEmpty);
        Assert.Contains(nameof(LedgerViewModel.IsEmpty), changes);

        rig.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.True(rig.Ledger.IsEmpty);
        Assert.Empty(rig.Ledger.Rows);
    }

    [Fact]
    public void TheFooter_NamesTheKeymapsGestureForTheLedger_InItsOwnDisplayForm()
    {
        var keymap = new MacLikeKeymap();
        using var rig = new Rig(keymap);

        Assert.Equal("⇧⌘L toggles this list.", rig.Ledger.FooterText);
        Assert.Contains(keymap.LedgerGesture, keymap.Shown);
    }

    [Fact]
    public void TheDefaultKeymap_GivesTheLedgerCtrlShiftL_OffMacOS()
    {
        var keymap = new DefaultKeymapService();
        Assert.SkipWhen(OperatingSystem.IsMacOS(), "the macOS form is ⇧⌘L");

        Assert.Equal(new KeyGesture(Key.L, KeyModifiers.Control | KeyModifiers.Shift), keymap.LedgerGesture);
        Assert.Equal("Ctrl+Shift+L", keymap.DisplayString(keymap.LedgerGesture));

        using var rig = new Rig();
        Assert.Equal("Ctrl+Shift+L toggles this list.", rig.Ledger.FooterText);
    }

    /// <summary>H7: the undo gesture the chat's line names, as the ledger's was added in H3d.</summary>
    [Fact]
    public void TheDefaultKeymap_GivesUndoCtrlZ_OffMacOS()
    {
        var keymap = new DefaultKeymapService();
        Assert.SkipWhen(OperatingSystem.IsMacOS(), "the macOS form is ⌘Z");

        Assert.Equal(new KeyGesture(Key.Z, KeyModifiers.Control), keymap.UndoGesture);
        Assert.Equal("Ctrl+Z", keymap.DisplayString(keymap.UndoGesture));
    }

    // ---- A row's Undo ----

    [Fact]
    public void ARowsUndo_UndoesThatEntry_AnOlderOne_ItsRowGoes_AndTheToastStillOffersTheNewest()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        var lab = rig.AddSession(rig.AddTask("Lab report"), Thursday, At(16), At(17));
        rig.Show(CalendarViewKind.Week);
        rig.Block(essay).ToggleSessionDoneCommand.Execute(null);
        rig.Later(5);
        rig.Calendar.UnscheduleBlock(lab.Id);

        rig.RowOf("Marked “Essay” done").UndoCommand.Execute(null);

        Assert.Equal(BlockOutcome.None, rig.Stored(essay).Outcome);
        Assert.Null(rig.Blocks.GetById(lab.Id));
        Assert.Equal(["2:15 PM · Unscheduled “Lab report” · Thu 4:00 PM"], rig.RowTexts);
        Assert.True(rig.Calendar.IsUndoToastVisible);
        Assert.True(rig.Calendar.IsUndoAvailable);
        Assert.Equal("Unscheduled “Lab report” · Thu 4:00 PM", rig.Calendar.UndoToastText);
        Assert.Null(rig.Shell.Failures.Message);

        // The newest row's Undo takes back the newest, and the list is empty.
        rig.RowOf("Unscheduled “Lab report” · Thu 4:00 PM").UndoCommand.Execute(null);

        Assert.NotNull(rig.Blocks.GetById(lab.Id));
        Assert.True(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void AStaleRowsUndo_ShowsItsSentence_AndTheRowGoes_LeavingTheOthers()
    {
        using var rig = new Rig();
        var reading = rig.AddTask("Read chapter");
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        rig.Block(essay).ToggleSessionDoneCommand.Execute(null);
        rig.Calendar.ScheduleTask(reading.Id, Thursday, At(9));
        rig.Block(essay).ToggleSessionDoneCommand.Execute(null); // the Reopen: no entry, but the Done is stale

        rig.RowOf("Marked “Essay” done").UndoCommand.Execute(null);

        Assert.Equal("“Essay” " + Stale, rig.Shell.Failures.Message);
        Assert.Equal(["2:10 PM · Scheduled “Read chapter” · Thu 9:00 AM"], rig.RowTexts);
        Assert.Single(rig.Blocks.GetForTask(reading.Id));
    }

    [Fact]
    public void ARowsUndo_IsDisabledUnderAnEditor_AsCtrlZIs_AndEnabledOnceItCloses()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Essay");
        var essay = rig.AddSession(task, Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        rig.Block(essay).ToggleSessionDoneCommand.Execute(null);
        var row = Assert.Single(rig.Ledger.Rows);
        var flips = 0;
        row.UndoCommand.CanExecuteChanged += (_, _) => flips++;
        Assert.True(row.UndoCommand.CanExecute(null));

        var editor = rig.OpenTask(task);

        Assert.False(row.UndoCommand.CanExecute(null));
        Assert.False(rig.Shell.UndoNewestEntryCommand.CanExecute(null));
        Assert.True(flips > 0, "the row was never told its gate changed");
        row.UndoCommand.Execute(null);
        Assert.Equal(BlockOutcome.Done, rig.Stored(essay).Outcome);
        Assert.Single(rig.Ledger.Rows);

        editor.CancelCommand.Execute(null);

        Assert.True(row.UndoCommand.CanExecute(null));
        row.UndoCommand.Execute(null);
        Assert.Equal(BlockOutcome.None, rig.Stored(essay).Outcome);
    }

    /// <summary>
    /// The review's N5: under each of the two sorts a row's Undo is disabled, and is told so, as
    /// Ctrl+Z is; once the sort closes it is enabled again, and told so.
    /// </summary>
    [Fact]
    public void ARowsUndo_IsDisabledUnderEachSort_AndToldSo_AndEnabledOnceItCloses()
    {
        using var rig = new Rig();
        foreach (var (name, title) in new[] { ("Thesis", "Outline"), ("DECA", "Deck") })
        {
            var project = Project.Create(name, "#7B8FA6", rig.Clock.Now);
            rig.Projects.Add(project);
            rig.Tasks.Add(TaskItem.Create(title, rig.Clock.Now, estimatedDuration: TimeSpan.FromMinutes(60), projectId: project.Id));
        }

        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        rig.Calendar.UnscheduleBlock(essay.Id);
        var row = Assert.Single(rig.Ledger.Rows);
        var flips = 0;
        row.UndoCommand.CanExecuteChanged += (_, _) => flips++;

        rig.Shell.StartPrioritySortCommand.Execute(null);
        var taskSort = Assert.IsType<PrioritySortViewModel>(rig.Shell.ActiveSort);
        Assert.False(row.UndoCommand.CanExecute(null));
        Assert.Equal(1, flips);
        taskSort.CloseCommand.Execute(null);
        Assert.Null(rig.Shell.ActiveSort);
        Assert.True(row.UndoCommand.CanExecute(null));
        Assert.Equal(2, flips);

        rig.Shell.StartProjectSortCommand.Execute(null);
        var projectSort = Assert.IsType<ProjectSortViewModel>(rig.Shell.ActiveProjectSort);
        Assert.False(row.UndoCommand.CanExecute(null));
        Assert.Equal(3, flips);
        projectSort.CloseCommand.Execute(null);
        Assert.Null(rig.Shell.ActiveProjectSort);
        Assert.True(row.UndoCommand.CanExecute(null));
        Assert.Equal(4, flips);
    }

    /// <summary>
    /// The H3c review's note (N4): when Needs more time cannot open its re-slot draft because a plan
    /// draft is open, its sentence takes the toast and the entry is only on the ledger. Its row is
    /// the way back.
    /// </summary>
    [Fact]
    public void NeedsMoreTime_WhoseNoticeTakesTheToast_IsUndoneFromItsRow()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Essay");
        var essay = rig.AddSession(task, Tuesday, At(9), At(10));
        rig.AddTask("Outline", 45);
        rig.Calendar.CreateDraft(PlanningPeriod.ForWeek(Tuesday));
        Assert.True(rig.Calendar.HasDraft);

        rig.Calendar.RecordOutcome(essay.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(40));

        Assert.True(rig.Calendar.IsUndoToastVisible);
        Assert.False(rig.Calendar.IsUndoAvailable, "the toast offers the entry, not the notice");
        Assert.StartsWith("A plan draft is open, so the remaining", rig.Calendar.UndoToastText, StringComparison.Ordinal);
        var row = Assert.Single(rig.Ledger.Rows);
        Assert.Equal("Marked “Essay” needs more time · 40 min left", row.Description);

        row.UndoCommand.Execute(null);

        Assert.Equal(BlockOutcome.None, rig.Stored(essay).Outcome);
        Assert.Equal(TimeSpan.FromMinutes(60), rig.Tasks.GetById(task.Id)?.EstimatedDuration);
        Assert.True(rig.Ledger.IsEmpty);
        Assert.Null(rig.Shell.Failures.Message);
    }

    /// <summary>
    /// The H3a-O1 review's ask: a refusal that can clear, followed by its remedy, succeeds from a row.
    /// Needs more time on another session opens its re-slot draft after the plan was approved, so
    /// the approval's row is refused with "discard it" and stays; once that draft is discarded, the
    /// same row's Undo takes the approval back.
    /// </summary>
    [Fact]
    public void AClearableRefusal_KeepsTheRow_AndAfterItsRemedy_TheSameRowsUndoSucceeds()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.AddTask("Outline", 45);
        rig.Calendar.CreateDraft(PlanningPeriod.ForWeek(Tuesday));
        rig.Calendar.ApproveDraftCommand.Execute(null);
        var approvalText = Assert.Single(rig.Ledger.Rows).Description;
        Assert.Equal("Approved “Outline”", approvalText);
        var approved = rig.Blocks.GetAll().Where(block => block.Id != essay.Id).Select(block => block.Id).ToList();
        Assert.Single(approved);
        rig.Show(CalendarViewKind.Today);
        rig.Calendar.RecordOutcome(essay.Id, BlockOutcome.NeedsMoreTime, TimeSpan.FromMinutes(40));
        Assert.True(rig.Calendar.HasDraft, "Needs more time opened no re-slot draft");
        Assert.Equal(2, rig.Ledger.Rows.Count);

        rig.RowOf(approvalText).UndoCommand.Execute(null);

        Assert.Equal(NewerDraftRefusal, rig.Shell.Failures.Message);
        Assert.Equal(2, rig.Ledger.Rows.Count);
        Assert.All(approved, id => Assert.NotNull(rig.Blocks.GetById(id)));

        rig.Calendar.DiscardDraftCommand.Execute(null);
        Assert.False(rig.Calendar.HasDraft);
        rig.Shell.Failures.Clear();

        rig.RowOf(approvalText).UndoCommand.Execute(null);

        Assert.Null(rig.Shell.Failures.Message);
        Assert.All(approved, id => Assert.Null(rig.Blocks.GetById(id)));
        // DurationText joins the number and the unit with a no-break space.
        Assert.Equal(["Marked “Essay” needs more time · 40 min left"], rig.Ledger.Rows.Select(row => row.Description));
    }

    /// <summary>
    /// The H3b review's out-of-order case, as the owner's rule decides it: a session removed, then
    /// its task deleted. The removal's row is undone first: its session cannot come back without its
    /// task, so it is stale, shows the sentence and goes. The delete's row then brings the task back,
    /// without that session (the recorded limitation: undo the newer change first).
    /// </summary>
    [Fact]
    public void UndoingOutOfOrder_TheRemovalBeforeTheDelete_IsStale_AndTheDeleteStillRestoresTheTask()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Essay");
        var removed = rig.AddSession(task, Thursday, At(16), At(17));
        var kept = rig.AddSession(task, Friday, At(9), At(10));
        var editor = rig.OpenTask(task);
        editor.RequestRemoveRow(Assert.Single(editor.Sessions, row => row.Data.Id == removed.Id));
        editor.ConfirmPromptCommand.Execute(null);
        editor.RequestDeleteCommand.Execute(null);
        editor.ConfirmPromptCommand.Execute(null);
        Assert.Null(rig.Calendar.ActiveTaskEditor);
        Assert.Equal(
            ["Deleted “Essay” and 1 session", "Removed a session of “Essay” · Thu 4:00 PM"],
            rig.Ledger.Rows.Select(row => row.Description));

        rig.RowOf("Removed a session of “Essay” · Thu 4:00 PM").UndoCommand.Execute(null);

        Assert.Equal("“Essay” " + Stale, rig.Shell.Failures.Message);
        Assert.Equal(["Deleted “Essay” and 1 session"], rig.Ledger.Rows.Select(row => row.Description));
        Assert.Null(rig.Tasks.GetById(task.Id));
        rig.Shell.Failures.Clear();

        rig.RowOf("Deleted “Essay” and 1 session").UndoCommand.Execute(null);

        Assert.Null(rig.Shell.Failures.Message);
        Assert.Equal("Essay", rig.Tasks.GetById(task.Id)?.Title);
        Assert.Equal([kept.Id], rig.Blocks.GetForTask(task.Id).Select(block => block.Id));
        Assert.True(rig.Ledger.IsEmpty);
    }

    // ---- The rows are live ----

    [Fact]
    public void ANewChange_AddsItsRowAtTheTop_AndTheOtherRowsStayTheSameRows()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        var lab = rig.AddSession(rig.AddTask("Lab report"), Thursday, At(16), At(17));
        rig.Show(CalendarViewKind.Week);
        rig.Block(essay).ToggleSessionDoneCommand.Execute(null);
        var first = Assert.Single(rig.Ledger.Rows);
        rig.Later(3);

        rig.Calendar.UnscheduleBlock(lab.Id);

        Assert.Equal(2, rig.Ledger.Rows.Count);
        Assert.Equal("2:13 PM · Unscheduled “Lab report” · Thu 4:00 PM", rig.RowTexts[0]);
        Assert.Same(first, rig.Ledger.Rows[1]);
    }

    [Fact]
    public void ACoalescedNudge_UpdatesItsRowInPlace_WithWhereTheSessionIsNow_AndTheLatestPresssTime()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        var lab = rig.AddSession(rig.AddTask("Lab report"), Thursday, At(16), At(17));
        rig.Show(CalendarViewKind.Week);
        rig.Calendar.UnscheduleBlock(lab.Id);
        var older = Assert.Single(rig.Ledger.Rows);
        rig.Later(1);
        rig.Calendar.NudgeBlock(rig.Block(essay), 15);
        var row = rig.Ledger.Rows[0];
        Assert.Equal("2:11 PM · Moved “Essay” to Tue 9:15 AM", rig.RowTexts[0]);
        var changed = new List<string?>();
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        rig.Later(1);
        rig.Calendar.NudgeBlock(rig.Block(essay), 15);
        rig.Later(1);
        rig.Calendar.NudgeBlock(rig.Block(essay), 15);

        Assert.Equal(2, rig.Ledger.Rows.Count);
        Assert.Same(row, rig.Ledger.Rows[0]);
        Assert.Same(older, rig.Ledger.Rows[1]);
        Assert.Equal("2:13 PM · Moved “Essay” to Tue 9:45 AM", rig.RowTexts[0]);
        Assert.Contains(nameof(LedgerRowViewModel.Description), changed);
        Assert.Contains(nameof(LedgerRowViewModel.TimeText), changed);

        // The row's Undo is the joined entry's: back to where the first press found it.
        row.UndoCommand.Execute(null);

        Assert.Equal((At(9), At(10)), (rig.Stored(essay).StartTime, rig.Stored(essay).EndTime));
        Assert.Equal(["2:10 PM · Unscheduled “Lab report” · Thu 4:00 PM"], rig.RowTexts);
    }

    /// <summary>
    /// The H3c review's note: a row's Undo of the newest entry while a run of key presses is live
    /// leaves the run behind; the next press starts a new entry instead of joining the undone one.
    /// </summary>
    [Fact]
    public void UndoingARunsRow_ThenPressingAgain_StartsANewEntry()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        rig.Calendar.NudgeBlock(rig.Block(essay), 15);
        rig.Calendar.NudgeBlock(rig.Block(essay), 15);
        Assert.Single(rig.Ledger.Rows).UndoCommand.Execute(null);
        Assert.Equal(At(9), rig.Stored(essay).StartTime);

        rig.Calendar.NudgeBlock(rig.Block(essay), 15);

        var row = Assert.Single(rig.Ledger.Rows);
        Assert.Equal("Moved “Essay” to Tue 9:15 AM", row.Description);
        row.UndoCommand.Execute(null);
        Assert.Equal(At(9), rig.Stored(essay).StartTime);
    }

    [Fact]
    public void TheFiftyFirstEntry_DropsTheOldestRow()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Show(CalendarViewKind.Week);
        for (var step = 0; step < MutationLedger.Capacity; step++)
        {
            rig.Later(1);
            // A drag each time, not a key press: one entry per move.
            rig.Block(essay).MoveTo(Tuesday, At(10 + (step % 2)));
        }

        Assert.Equal(MutationLedger.Capacity, rig.Ledger.Rows.Count);
        var oldest = rig.Ledger.Rows[^1];
        var newest = rig.Ledger.Rows[0];
        Assert.Equal("2:11 PM · Moved “Essay” to Tue 10:00 AM", $"{oldest.TimeText} · {oldest.Description}");
        rig.Later(1);

        rig.Calendar.UnscheduleBlock(essay.Id);

        Assert.Equal(MutationLedger.Capacity, rig.Ledger.Rows.Count);
        Assert.DoesNotContain(oldest, rig.Ledger.Rows);
        Assert.Same(newest, rig.Ledger.Rows[1]);
        Assert.Equal("3:01 PM · Unscheduled “Essay” · Tue 11:00 AM", rig.RowTexts[0]);
        Assert.Equal("2:12 PM · Moved “Essay” to Tue 11:00 AM", rig.RowTexts[^1]);
    }

    [Fact]
    public void AnApprovalPrunedByADelete_LeavesTheList()
    {
        using var rig = new Rig();
        var outline = rig.AddTask("Outline", 45);
        rig.Calendar.CreateDraft(PlanningPeriod.ForWeek(Tuesday));
        rig.Calendar.ApproveDraftCommand.Execute(null);
        Assert.Equal(["Approved “Outline”"], rig.Ledger.Rows.Select(row => row.Description));
        var editor = rig.OpenTask(outline);

        editor.RequestDeleteCommand.Execute(null);
        editor.ConfirmPromptCommand.Execute(null);

        Assert.Equal(["Deleted “Outline” and 1 session"], rig.Ledger.Rows.Select(row => row.Description));
    }

    /// <summary>
    /// The H3c review's note: an entry made in Projects never shows its toast there (the toast lives
    /// in the Calendar section), so the drawer, which opens over Projects too, is where it is seen.
    /// </summary>
    [Fact]
    public void AChangeMadeInProjects_HasItsRow_AndTheDrawerOpensOverProjects()
    {
        using var rig = new Rig();
        rig.Shell.NavigateCommand.Execute(AppSection.Projects);
        rig.Shell.Projects.NewProjectName = "Schoolwork";
        Assert.True(rig.Shell.Projects.TryCreateProject());
        var detail = Assert.IsType<ProjectDetailViewModel>(rig.Shell.Projects.Detail);
        var task = TaskItem.Create("Stats HW", rig.Clock.Now, projectId: detail.Project.Id);
        rig.Tasks.Add(task);
        var series = CalendarBlock.CreateTaskSession(
            task.Id, Tuesday, At(16), At(17), rig.Clock.Now, RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        rig.Blocks.Add(series);
        detail.Refresh();

        Assert.Single(detail.Tasks, row => row.TaskId == task.Id).ToggleDoneCommand.Execute(null);

        Assert.Equal(["2:10 PM · Marked “Stats HW” done"], rig.RowTexts);
        Assert.True(rig.Shell.ToggleLedgerCommand.CanExecute(null));
        rig.Shell.ToggleLedgerCommand.Execute(null);
        Assert.True(rig.Shell.IsLedgerOpen);

        Assert.Single(rig.Ledger.Rows).UndoCommand.Execute(null);

        Assert.Null(rig.Completions.Get(series.Id, Tuesday));
        Assert.True(rig.Ledger.IsEmpty);
        var shown = Assert.IsType<ProjectDetailViewModel>(rig.Shell.Projects.Detail);
        Assert.False(Assert.Single(shown.Tasks, row => row.TaskId == task.Id).IsDone, "the project still shows it done");
    }

    // ---- The drawer's place (ruling 9) ----

    [Fact]
    public void TheLedgerAndTheHorizon_TakeTheSamePlace_OpeningOneClosesTheOther_AndTheInboxStays()
    {
        using var rig = new Rig();
        rig.Shell.IsInboxOpen = true;
        rig.Shell.IsHorizonOpen = true;

        rig.Shell.ToggleLedgerCommand.Execute(null);

        Assert.True(rig.Shell.IsLedgerOpen);
        Assert.False(rig.Shell.IsHorizonOpen);
        Assert.False(rig.Calendar.IsHorizonOpen);
        Assert.True(rig.Calendar.IsLedgerOpen, "the toast is not told to stand beside the drawer");
        Assert.True(rig.Shell.IsInboxOpen);

        rig.Shell.ToggleHorizonCommand.Execute(null);

        Assert.True(rig.Shell.IsHorizonOpen);
        Assert.False(rig.Shell.IsLedgerOpen);
        Assert.False(rig.Calendar.IsLedgerOpen);
        Assert.True(rig.Shell.IsInboxOpen);

        rig.Shell.ToggleLedgerCommand.Execute(null);
        rig.Shell.ToggleLedgerCommand.Execute(null);

        Assert.False(rig.Shell.IsLedgerOpen);
        Assert.False(rig.Shell.IsHorizonOpen);
        Assert.True(rig.Shell.IsInboxOpen);
    }

    [Fact]
    public void Escape_ClosesTheLedgerWhereTheHorizonsStepIs_ThenTheInbox()
    {
        using var rig = new Rig();
        rig.Shell.IsInboxOpen = true;
        rig.Shell.ToggleLedgerCommand.Execute(null);
        rig.Shell.Chat.IsExpanded = true;

        rig.Shell.EscapePressedCommand.Execute(null);
        Assert.False(rig.Shell.Chat.IsExpanded);
        Assert.True(rig.Shell.IsLedgerOpen);

        rig.Shell.EscapePressedCommand.Execute(null);
        Assert.False(rig.Shell.IsLedgerOpen);
        Assert.True(rig.Shell.IsInboxOpen);

        rig.Shell.EscapePressedCommand.Execute(null);
        Assert.False(rig.Shell.IsInboxOpen);
    }

    [Fact]
    public void OpeningTheLedger_LeavesTheDesk()
    {
        using var rig = new Rig();
        var essay = rig.AddSession(rig.AddTask("Essay"), Tuesday, At(9), At(10));
        rig.Shell.OpenDesk(essay.Id, Tuesday);
        Assert.True(rig.Shell.IsDeskActive);

        rig.Shell.ToggleLedgerCommand.Execute(null);

        Assert.True(rig.Shell.IsLedgerOpen);
        Assert.False(rig.Shell.IsDeskActive);
    }

    [Fact]
    public void TheToggle_IsOffUnderTheEditorAndTheSorts_AsTheHorizonsIs_AndCloseAlwaysWorks()
    {
        using var rig = new Rig();
        var task = rig.AddTask("Essay");
        rig.AddTask("Outline");
        rig.Shell.ToggleLedgerCommand.Execute(null);
        var flips = 0;
        rig.Shell.ToggleLedgerCommand.CanExecuteChanged += (_, _) => flips++;

        var editor = rig.OpenTask(task);
        Assert.False(rig.Shell.ToggleLedgerCommand.CanExecute(null));
        Assert.True(flips > 0, "the toggle was never told its gate changed");
        Assert.True(rig.Shell.CloseLedgerCommand.CanExecute(null));
        editor.CancelCommand.Execute(null);
        Assert.True(rig.Shell.ToggleLedgerCommand.CanExecute(null));

        rig.Shell.StartPrioritySortCommand.Execute(null);
        Assert.True(rig.Shell.IsSortActive);
        Assert.False(rig.Shell.ToggleLedgerCommand.CanExecute(null));

        rig.Shell.CloseLedgerCommand.Execute(null);
        Assert.False(rig.Shell.IsLedgerOpen);
    }
}
