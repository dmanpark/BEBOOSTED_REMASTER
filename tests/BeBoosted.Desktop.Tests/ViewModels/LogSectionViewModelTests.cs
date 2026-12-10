using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Log sections (Slice D, Task D3; frame D2): the rail lists them beside Trackers and Sequences;
/// a Log shows the mono summary line <c>LATEST 28 kg · BEST 31 kg</c> (best by the section's
/// direction; entries without a result count for neither), an Add entry row prefilled with the
/// clock's today, and its entries newest first with the date in mono, the title, the result and
/// the note. + Section offers Log with its label, unit and direction; the rail's Edit labels
/// edits the same three. Every write reloads once and announces once.
/// </summary>
public sealed class LogSectionViewModelTests
{
    private sealed record Scene(ShellViewModel Shell, SectionService Sections, SeededWorkspace Seeded, ProjectSection LoadTests)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");

        public LogSectionViewModel Log => Detail.Log ?? throw new InvalidOperationException("No Log.");

        public ProjectRailEntryViewModel Entry(string title) => Detail.RailEntries.Single(e => e.Title == title);

        public void Select(string title) => Detail.SelectedRailEntry = Entry(title);

        public ProjectSection StoredSection()
            => Sections.GetSections(Seeded.PhysicsBridge.Id).Single(s => s.Id == LoadTests.Id);
    }

    private static readonly DateOnly Today = TestShell.DesignDate;

    /// <summary>
    /// The <c>bb seed</c> sample set with a Log "Load tests" (result "Failure load", unit "kg",
    /// higher is better) added to Physics Bridge after its Tracker, holding frame D2's four tests.
    /// </summary>
    private static Scene Open(bool higherIsBetter = true, string? unit = "kg")
    {
        var shell = TestShell.Create();
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        var sections = TestShell.SectionServiceOf(shell);
        var log = sections.CreateSection(
            seeded.PhysicsBridge.Id, SectionKind.Log, "Load tests", "Failure load", unit, higherIsBetter);
        sections.AddLogEntry(log.Id, Today.AddDays(-21), "Test 1 · prototype", 12, "No gussets yet.");
        sections.AddLogEntry(log.Id, Today.AddDays(-14), "Test 2 · single truss", 19, null);
        sections.AddLogEntry(log.Id, Today.AddDays(-7), "Test 3 · full bridge v1", 31, "Deflected about 6 mm before failure.");
        sections.AddLogEntry(
            log.Id, Today.AddDays(-3), "Test 4 · full bridge v2", 28, "Snapped at the left gusset. Glue joint failed, not the wood.");
        shell.Projects.OpenProject(seeded.PhysicsBridge.Id);
        return new Scene(shell, sections, seeded, log);
    }

    private static Scene OpenLoadTests(bool higherIsBetter = true, string? unit = "kg")
    {
        var scene = Open(higherIsBetter, unit);
        scene.Select("Load tests");
        return scene;
    }

    /// <summary>Counts the Log's reloads (one Reset of its entries each) and the shell's announcements.</summary>
    private sealed class Counts
    {
        public Counts(Scene scene)
        {
            scene.Log.Entries.CollectionChanged += (_, e) =>
            {
                if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                {
                    Reloads++;
                }
            };
            scene.Shell.Calendar.DataChanged += () => Announcements++;
        }

        public int Reloads { get; private set; }

        public int Announcements { get; private set; }
    }

    private static List<string> Titles(LogSectionViewModel log) => [.. log.Entries.Select(e => e.Title)];

    // ---- the rail and the view -------------------------------------------------------------

    [Fact]
    public void TheRail_ListsTheLogAfterTheTracker_AndALogHasLabels()
    {
        var scene = Open();

        Assert.Equal(["Board", "Materials", "Load tests"], scene.Detail.RailEntries.Select(e => e.Title));
        var entry = scene.Entry("Load tests");
        Assert.True(entry.IsLog);
        Assert.False(entry.IsTracker);
        Assert.False(entry.IsSequence);
        Assert.True(entry.HasLabels);
        Assert.False(scene.Entry("Materials").IsLog);
    }

    [Fact]
    public void SelectingALog_ShowsItsEntriesNewestFirst_InPlaceOfTheBoard()
    {
        var scene = OpenLoadTests();

        Assert.True(scene.Detail.IsLogSelected);
        Assert.False(scene.Detail.IsBoardSelected);
        Assert.False(scene.Detail.IsTrackerSelected);
        Assert.False(scene.Detail.IsSequenceSelected);
        var log = scene.Log;
        Assert.Equal("Load tests", log.Title);
        Assert.Equal("LOG", log.KindLabel);
        Assert.Equal(
            ["Test 4 · full bridge v2", "Test 3 · full bridge v1", "Test 2 · single truss", "Test 1 · prototype"],
            Titles(log));
        Assert.Equal(["AUG 8", "AUG 4", "JUL 28", "JUL 21"], log.Entries.Select(e => e.DateText));
        Assert.Equal(["28 kg", "31 kg", "19 kg", "12 kg"], log.Entries.Select(e => e.ResultText));
        Assert.Equal(
            ["Snapped at the left gusset. Glue joint failed, not the wood.", "Deflected about 6 mm before failure.", "", "No gussets yet."],
            log.Entries.Select(e => e.Note));
        Assert.Equal([true, true, false, true], log.Entries.Select(e => e.HasNote));
    }

    [Fact]
    public void SelectingTheBoardOrATracker_ClearsTheLog()
    {
        var scene = OpenLoadTests();

        scene.Select("Materials");
        Assert.Null(scene.Detail.Log);
        Assert.True(scene.Detail.IsTrackerSelected);

        scene.Select("Load tests");
        scene.Select("Board");
        Assert.Null(scene.Detail.Log);
        Assert.True(scene.Detail.IsBoardSelected);
    }

    // ---- the summary line -------------------------------------------------------------------

    [Fact]
    public void TheSummary_IsTheLatestAndTheHighest_WhenHigherIsBetter()
    {
        var log = OpenLoadTests().Log;

        Assert.True(log.HasSummary);
        Assert.Equal("LATEST 28 kg · BEST 31 kg", log.SummaryText);
    }

    [Fact]
    public void TheSummary_IsTheLatestAndTheLowest_WhenLowerIsBetter()
    {
        var log = OpenLoadTests(higherIsBetter: false).Log;

        Assert.Equal("LATEST 28 kg · BEST 12 kg", log.SummaryText);
    }

    [Fact]
    public void WithoutAUnit_TheSummaryAndResultsShowTheBareNumbers()
    {
        var log = OpenLoadTests(unit: null).Log;

        Assert.Equal("LATEST 28 · BEST 31", log.SummaryText);
        Assert.Equal("28", log.Entries[0].ResultText);
    }

    [Fact]
    public void ANewerEntryWithoutAResult_ShowsNoResult_AndIsLeftOutOfTheSummary()
    {
        var scene = Open(higherIsBetter: false);
        scene.Sections.AddLogEntry(scene.LoadTests.Id, Today.AddDays(-1), "Test 5 · glue only", null, null);
        scene.Select("Load tests");

        var newest = scene.Log.Entries[0];
        Assert.Equal("Test 5 · glue only", newest.Title);
        Assert.Equal(string.Empty, newest.ResultText);
        Assert.False(newest.HasResult);
        Assert.Equal("LATEST 28 kg · BEST 12 kg", scene.Log.SummaryText);
    }

    [Fact]
    public void ALogWithNoResults_ShowsNoSummary()
    {
        var scene = Open();
        var empty = scene.Sections.CreateSection(scene.Seeded.PhysicsBridge.Id, SectionKind.Log, "Backtests", "Sharpe");
        scene.Sections.AddLogEntry(empty.Id, Today, "RSI rule, 2019 to 2024", null, null);
        scene.Detail.Refresh();
        scene.Select("Backtests");

        Assert.False(scene.Log.HasSummary);
        Assert.Equal(string.Empty, scene.Log.SummaryText);
        Assert.Single(scene.Log.Entries);
    }

    [Fact]
    public void FractionalResults_KeepUpToThreeDecimals_WithoutTrailingZeros()
    {
        Assert.Equal("1.4", LogSectionViewModel.ResultTextFor(1.40, null));
        Assert.Equal("0.125 kg", LogSectionViewModel.ResultTextFor(0.125, "kg"));
        Assert.Equal("-2 %", LogSectionViewModel.ResultTextFor(-2, "%"));
        Assert.Equal(string.Empty, LogSectionViewModel.ResultTextFor(null, "kg"));
    }

    // ---- Add entry ------------------------------------------------------------------------------

    [Fact]
    public void TheAddEntryRow_IsPrefilledWithTheClocksToday_AndAsksForTheUnit()
    {
        var log = OpenLoadTests().Log;

        Assert.Equal(Today, log.NewEntryDate);
        Assert.Equal("AUG 11", log.NewEntryDateText);
        Assert.Equal("kg", log.ResultPlaceholder);
        Assert.Equal(string.Empty, log.NewEntryTitle);
        Assert.Equal(string.Empty, log.NewEntryResult);
    }

    [Fact]
    public void WithoutAUnit_TheResultFieldAsksForTheLabel_OrForAResult()
    {
        Assert.Equal("Failure load", OpenLoadTests(unit: null).Log.ResultPlaceholder);
        Assert.Equal("Result", LogSectionViewModel.ResultPlaceholderFor(null, null));
    }

    [Fact]
    public void AddEntry_StoresTodaysEntry_PutsItFirst_AndClearsTheRow_WithOneReloadAndOneAnnouncement()
    {
        var scene = OpenLoadTests();
        var counts = new Counts(scene);
        scene.Log.NewEntryTitle = "Test 5 · full bridge v3";
        scene.Log.NewEntryResult = "33.5";

        Assert.True(scene.Log.TryAddEntry());

        var stored = scene.Sections.GetLogEntries(scene.LoadTests.Id)[0];
        Assert.Equal((Today, "Test 5 · full bridge v3", (double?)33.5), (stored.LoggedOn, stored.Title, stored.Result));
        Assert.Equal("Test 5 · full bridge v3", scene.Log.Entries[0].Title);
        Assert.Equal("33.5 kg", scene.Log.Entries[0].ResultText);
        Assert.Equal("LATEST 33.5 kg · BEST 33.5 kg", scene.Log.SummaryText);
        Assert.Equal((string.Empty, string.Empty), (scene.Log.NewEntryTitle, scene.Log.NewEntryResult));
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void AddEntry_OnAPickedDate_StoresThatDate_AndTheRowGoesBackToToday()
    {
        var scene = OpenLoadTests();
        scene.Log.SetNewEntryDate(Today.AddDays(-5));
        Assert.Equal("AUG 6", scene.Log.NewEntryDateText);
        scene.Log.NewEntryTitle = "Test 3b · repaired v1";

        Assert.True(scene.Log.TryAddEntry());

        Assert.Equal(
            ["Test 4 · full bridge v2", "Test 3b · repaired v1", "Test 3 · full bridge v1"],
            Titles(scene.Log).Take(3));
        Assert.Equal(Today, scene.Log.NewEntryDate);
    }

    [Fact]
    public void AddEntry_WithoutAResult_StoresNoResult_AndTheSummaryKeepsItsNumbers()
    {
        var scene = OpenLoadTests();
        scene.Log.NewEntryTitle = "Test 5 · glue only";
        scene.Log.NewEntryResult = "  ";

        Assert.True(scene.Log.TryAddEntry());

        Assert.Null(scene.Sections.GetLogEntries(scene.LoadTests.Id)[0].Result);
        Assert.Equal("LATEST 28 kg · BEST 31 kg", scene.Log.SummaryText);
    }

    [Fact]
    public void AddEntry_WithABlankTitle_SaysWhy_AndKeepsWhatWasTyped()
    {
        var scene = OpenLoadTests();
        scene.Log.NewEntryTitle = "   ";
        scene.Log.NewEntryResult = "30";

        Assert.False(scene.Log.TryAddEntry());

        Assert.Equal("A log entry needs a title.", scene.Shell.Failures.Message);
        Assert.Equal(("   ", "30"), (scene.Log.NewEntryTitle, scene.Log.NewEntryResult));
        Assert.Equal(4, scene.Sections.GetLogEntries(scene.LoadTests.Id).Count);
    }

    [Fact]
    public void AddEntry_WithAResultThatIsNotANumber_SaysEnterANumber_AndWritesNothing()
    {
        var scene = OpenLoadTests();
        scene.Log.NewEntryTitle = "Test 5";
        scene.Log.NewEntryResult = "about 30";

        Assert.False(scene.Log.TryAddEntry());

        Assert.Equal("Enter a number.", scene.Shell.Failures.Message);
        Assert.Equal(("Test 5", "about 30"), (scene.Log.NewEntryTitle, scene.Log.NewEntryResult));
        Assert.Equal(4, scene.Sections.GetLogEntries(scene.LoadTests.Id).Count);
    }

    [Fact]
    public void AddEntry_WithANote_StoresAndShowsTheNote_AndTheFieldClears()
    {
        var scene = OpenLoadTests();
        scene.Log.NewEntryTitle = "Test 5 · full bridge v3";
        scene.Log.NewEntryNote = "  Held until the clamp slipped.  ";

        Assert.True(scene.Log.TryAddEntry());

        Assert.Equal("Held until the clamp slipped.", scene.Sections.GetLogEntries(scene.LoadTests.Id)[0].Note);
        Assert.Equal("Held until the clamp slipped.", scene.Log.Entries[0].Note);
        Assert.True(scene.Log.Entries[0].HasNote);
        Assert.Equal(string.Empty, scene.Log.NewEntryNote);
    }

    [Fact]
    public void AddEntry_WithABlankNote_StoresNoNote()
    {
        var scene = OpenLoadTests();
        scene.Log.NewEntryTitle = "Test 5 · glue only";
        scene.Log.NewEntryNote = "   ";

        Assert.True(scene.Log.TryAddEntry());

        Assert.Null(scene.Sections.GetLogEntries(scene.LoadTests.Id)[0].Note);
        Assert.False(scene.Log.Entries[0].HasNote);
    }

    [Fact]
    public void AFailedAdd_KeepsTheNote()
    {
        var scene = OpenLoadTests();
        scene.Log.NewEntryTitle = "   ";
        scene.Log.NewEntryNote = "Held until the clamp slipped.";

        Assert.False(scene.Log.TryAddEntry());

        Assert.Equal("A log entry needs a title.", scene.Shell.Failures.Message);
        Assert.Equal("Held until the clamp slipped.", scene.Log.NewEntryNote);
    }

    [Fact]
    public void AddEntry_ToALogDeletedElsewhere_SaysSo()
    {
        var scene = OpenLoadTests();
        scene.Sections.DeleteSection(scene.LoadTests.Id);
        scene.Log.NewEntryTitle = "Test 5";

        Assert.False(scene.Log.TryAddEntry());

        Assert.Equal("That section no longer exists.", scene.Shell.Failures.Message);
    }

    // ---- + Section ------------------------------------------------------------------------------

    [Fact]
    public void NewSection_OffersLog_InTheCopysWords()
    {
        var detail = Open().Detail;

        Assert.Equal(
            [
                "Tracker · Named items with a status", "Sequence · Steps in order",
                "Log · Dated entries with a result", "Writing · One long note",
            ],
            detail.NewSectionKinds.Select(k => k.Label));
        Assert.False(detail.ShowsNewSectionLogFields);
    }

    [Fact]
    public void ChoosingLog_AsksForTheLabelUnitAndDirection_AndCreatesALogWithThem_ThatOpens()
    {
        var scene = Open();
        var announcements = 0;
        scene.Shell.Calendar.DataChanged += () => announcements++;
        scene.Detail.BeginNewSection();
        scene.Detail.NewSectionKinds[2].SelectCommand.Execute(null);
        scene.Detail.NewSectionName = "Sprint times";
        scene.Detail.NewSectionLabel = "Time";
        scene.Detail.NewSectionUnit = "s";
        scene.Detail.NewSectionLowerIsBetter = true;

        Assert.Equal(SectionKind.Log, scene.Detail.NewSectionKind);
        Assert.True(scene.Detail.ShowsNewSectionLabel);
        Assert.True(scene.Detail.ShowsNewSectionLogFields);
        Assert.False(scene.Detail.NewSectionHigherIsBetter);
        Assert.True(scene.Detail.TryCreateSection());

        var stored = scene.Sections.GetSections(scene.Seeded.PhysicsBridge.Id)[^1];
        Assert.Equal(
            (SectionKind.Log, "Sprint times", "Time", "s", false),
            (stored.Kind, stored.Title, stored.NumberLabel, stored.ResultUnit, stored.HigherIsBetter));
        Assert.Same(scene.Entry("Sprint times"), scene.Detail.SelectedRailEntry);
        Assert.Equal("Sprint times", scene.Log.Title);
        Assert.Empty(scene.Log.Entries);
        Assert.False(scene.Log.HasSummary);
        Assert.Equal(1, announcements);
    }

    [Fact]
    public void ATrackerOrSequence_TakesNoUnitOrDirection_WhateverWasTypedBeforeChoosingIt()
    {
        var scene = Open();
        scene.Detail.BeginNewSection();
        scene.Detail.NewSectionKinds[2].SelectCommand.Execute(null);
        scene.Detail.NewSectionUnit = "kg";
        scene.Detail.NewSectionLowerIsBetter = true;
        scene.Detail.NewSectionKinds[0].SelectCommand.Execute(null);
        scene.Detail.NewSectionName = "Parts";

        Assert.False(scene.Detail.ShowsNewSectionLogFields);
        Assert.True(scene.Detail.TryCreateSection());

        var stored = scene.Sections.GetSections(scene.Seeded.PhysicsBridge.Id)[^1];
        Assert.Equal(
            (SectionKind.Tracker, (string?)null, true), (stored.Kind, stored.ResultUnit, stored.HigherIsBetter));
    }

    [Fact]
    public void BeginNewSection_ClearsTheUnit_AndGoesBackToHigherIsBetter()
    {
        var scene = Open();
        scene.Detail.NewSectionUnit = "kg";
        scene.Detail.NewSectionLowerIsBetter = true;

        scene.Detail.BeginNewSection();

        Assert.Equal(string.Empty, scene.Detail.NewSectionUnit);
        Assert.True(scene.Detail.NewSectionHigherIsBetter);
        Assert.False(scene.Detail.NewSectionLowerIsBetter);
    }

    // ---- the rail's menu on a Log ---------------------------------------------------------------

    [Fact]
    public void EditLabels_OnALog_StartsFromItsLabelUnitAndDirection()
    {
        var entry = Open(higherIsBetter: false).Entry("Load tests");

        entry.BeginEditLabels();

        Assert.Equal(("Failure load", "kg", false, true), (entry.LabelText, entry.UnitText, entry.HigherIsBetter, entry.LowerIsBetter));
        Assert.Equal("Save labels", entry.SaveLabelsName);
    }

    [Fact]
    public void EditLabels_OnALog_SavesAllThree_AndTheSummaryFollowsTheNewDirection_WithOneReloadAndOneAnnouncement()
    {
        var scene = OpenLoadTests();
        var counts = new Counts(scene);
        var log = scene.Log;
        var entry = scene.Entry("Load tests");
        entry.BeginEditLabels();
        entry.LabelText = "Deflection";
        entry.UnitText = "lb";
        entry.LowerIsBetter = true;

        Assert.True(entry.TryCommitLabels());

        var stored = scene.StoredSection();
        Assert.Equal(("Deflection", "lb", false), (stored.NumberLabel, stored.ResultUnit, stored.HigherIsBetter));
        Assert.Same(log, scene.Detail.Log);
        Assert.Equal("LATEST 28 lb · BEST 12 lb", log.SummaryText);
        Assert.Equal("28 lb", log.Entries[0].ResultText);
        Assert.Equal("lb", log.ResultPlaceholder);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void EditLabels_OnALogDeletedElsewhere_SaysSo()
    {
        var scene = Open();
        var entry = scene.Entry("Load tests");
        entry.BeginEditLabels();
        scene.Sections.DeleteSection(scene.LoadTests.Id);

        Assert.False(entry.TryCommitLabels());

        Assert.Equal("That section no longer exists.", scene.Shell.Failures.Message);
    }

    [Fact]
    public void EditLabels_OnATracker_StillSavesOnlyTheNumberLabel()
    {
        var scene = Open();
        var entry = scene.Entry("Materials");
        entry.BeginEditLabels();
        entry.LabelText = "Count";

        Assert.True(entry.TryCommitLabels());

        Assert.Equal("Save number label", entry.SaveLabelsName);
        var stored = scene.Sections.GetSections(scene.Seeded.PhysicsBridge.Id).Single(s => s.Title == "Materials");
        Assert.Equal(("Count", (string?)null, true), (stored.NumberLabel, stored.ResultUnit, stored.HigherIsBetter));
    }

    [Fact]
    public void RenamingTheLog_RenamesItsHeader_KeepingTheSelection()
    {
        var scene = OpenLoadTests();
        var log = scene.Log;
        var entry = scene.Entry("Load tests");
        entry.BeginRename();
        entry.RenameTitle = "Bridge tests";

        Assert.True(entry.TryCommitRename());

        Assert.Same(log, scene.Detail.Log);
        Assert.Equal("Bridge tests", scene.Log.Title);
        Assert.Same(entry, scene.Detail.SelectedRailEntry);
    }

    [Theory]
    [InlineData(0, "Delete 'Load tests'? It's empty, so nothing else goes with it.")]
    [InlineData(1, "Delete 'Load tests'? Its 1 entry goes with it.")]
    [InlineData(4, "Delete 'Load tests'? Its 4 entries go with it.")]
    public void DeletingALog_CountsItsEntries(int entries, string expected)
        => Assert.Equal(expected, ProjectDetailViewModel.DeleteLogText("Load tests", entries));

    [Fact]
    public void DeletingTheLog_AsksWithItsEntryCount_AndConfirmingTakesItsEntries_AndFallsBackToTheBoard()
    {
        var scene = OpenLoadTests();

        scene.Entry("Load tests").RequestDeleteCommand.Execute(null);

        Assert.Equal("Delete 'Load tests'? Its 4 entries go with it.", scene.Detail.Confirmation?.Message);
        scene.Detail.ConfirmPromptCommand.Execute(null);
        Assert.DoesNotContain(scene.Sections.GetSections(scene.Seeded.PhysicsBridge.Id), s => s.Kind == SectionKind.Log);
        Assert.Empty(scene.Sections.GetLogEntries(scene.LoadTests.Id));
        Assert.Null(scene.Detail.Log);
        Assert.True(scene.Detail.IsBoardSelected);
    }

    // ---- editing and deleting an entry (F4) ---------------------------------------------------

    private static LogEntryRowViewModel Row(Scene scene, string title) => scene.Log.Entries.Single(e => e.Title == title);

    private static LogEntryRowViewModel Row(Scene scene, LogEntryId id) => scene.Log.Entries.Single(e => e.Id == id);

    private static LogEntry StoredEntry(Scene scene, LogEntryId id)
        => scene.Sections.GetLogEntries(scene.LoadTests.Id).Single(e => e.Id == id);

    [Fact]
    public void DeletingAnEntry_AsksInTheCopysWords_AndKeepChangesNothing()
    {
        var scene = OpenLoadTests();
        var counts = new Counts(scene);

        Row(scene, "Test 2 · single truss").RequestDeleteCommand.Execute(null);

        var prompt = scene.Detail.Confirmation;
        Assert.NotNull(prompt);
        Assert.Equal("Delete 'Test 2 · single truss'? Nothing else is deleted.", prompt.Message);
        Assert.Equal(("Delete", "Keep"), (prompt.ConfirmLabel, prompt.KeepLabel));

        scene.Detail.KeepPromptCommand.Execute(null);

        Assert.Null(scene.Detail.Confirmation);
        Assert.Equal(4, scene.Sections.GetLogEntries(scene.LoadTests.Id).Count);
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void ShellEscape_OnAnEntrysDeleteCard_OverARowInEditMode_ClosesOnlyTheCard()
    {
        var scene = OpenLoadTests();
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        var row = Row(scene, "Test 2 · single truss");
        row.EditCommand.Execute(null);
        row.EditNote = "Held well.";
        var counts = new Counts(scene);
        row.RequestDeleteCommand.Execute(null);
        Assert.NotNull(scene.Detail.Confirmation);

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Null(scene.Detail.Confirmation);
        Assert.Equal(4, scene.Sections.GetLogEntries(scene.LoadTests.Id).Count);
        Assert.Same(row, scene.Log.EditingRow);
        Assert.True(row.IsEditing);
        Assert.Equal("Held well.", row.EditNote);
        Assert.Null(StoredEntry(scene, row.Id).Note);
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void DeletingAnEntry_OnConfirm_RemovesOnlyIt_ReloadingAndAnnouncingOnce()
    {
        var scene = OpenLoadTests();
        var counts = new Counts(scene);

        Row(scene, "Test 2 · single truss").RequestDeleteCommand.Execute(null);
        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal(
            ["Test 4 · full bridge v2", "Test 3 · full bridge v1", "Test 1 · prototype"], Titles(scene.Log));
        Assert.Equal(3, scene.Sections.GetLogEntries(scene.LoadTests.Id).Count);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void DeletingTheBestEntry_RecomputesBest()
    {
        var scene = OpenLoadTests();
        Assert.Equal("LATEST 28 kg · BEST 31 kg", scene.Log.SummaryText);

        Row(scene, "Test 3 · full bridge v1").RequestDeleteCommand.Execute(null);
        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal("LATEST 28 kg · BEST 28 kg", scene.Log.SummaryText);
    }

    [Fact]
    public void DeletingTheLatestEntry_RecomputesLatest()
    {
        var scene = OpenLoadTests();

        Row(scene, "Test 4 · full bridge v2").RequestDeleteCommand.Execute(null);
        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal("LATEST 31 kg · BEST 31 kg", scene.Log.SummaryText);
    }

    [Fact]
    public void DeletingAnEntryDeletedElsewhere_SaysSo()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 2 · single truss");
        row.RequestDeleteCommand.Execute(null);
        scene.Sections.DeleteLogEntry(row.Id);

        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal("That entry no longer exists.", scene.Shell.Failures.Message);
        Assert.Equal(3, scene.Log.Entries.Count);
    }

    [Fact]
    public void Edit_TurnsTheRowIntoItsFields_WithTheStoredValues()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 3 · full bridge v1");
        Assert.False(row.IsEditing);

        row.EditCommand.Execute(null);

        Assert.True(row.IsEditing);
        Assert.Equal("Test 3 · full bridge v1", row.EditTitle);
        Assert.Equal("31", row.EditResult);
        Assert.Equal("Deflected about 6 mm before failure.", row.EditNote);
        Assert.Equal("AUG 4", row.EditDateText);
        Assert.Equal("Entry date AUG 4", row.EditDateName);
        Assert.Single(scene.Log.Entries, e => e.IsEditing);
    }

    [Fact]
    public void ACommitThatChangesNothing_WritesNothing()
    {
        var scene = OpenLoadTests();
        Row(scene, "Test 3 · full bridge v1").EditCommand.Execute(null);
        var counts = new Counts(scene);

        Assert.True(scene.Log.CommitEditTitle());
        Assert.True(scene.Log.CommitEditResult());
        Assert.True(scene.Log.CommitEditNote());

        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void EditingTheResult_SavesIt_RecomputesTheSummary_AndTheRowStaysInEditMode()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 4 · full bridge v2");
        row.EditCommand.Execute(null);
        var counts = new Counts(scene);

        row.EditResult = "35";
        Assert.True(scene.Log.CommitEditResult());

        Assert.Equal(35, StoredEntry(scene, row.Id).Result);
        Assert.Equal("LATEST 35 kg · BEST 35 kg", scene.Log.SummaryText);
        Assert.True(Row(scene, row.Id).IsEditing);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void EditingTheDate_MovesTheEntry_AndRecomputesLatest()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 1 · prototype");
        row.EditCommand.Execute(null);

        Assert.True(scene.Log.SetEditDate(Today));

        Assert.Equal(Today, StoredEntry(scene, row.Id).LoggedOn);
        Assert.Equal("Test 1 · prototype", scene.Log.Entries[0].Title);
        Assert.Equal("LATEST 12 kg · BEST 31 kg", scene.Log.SummaryText);
        Assert.True(Row(scene, row.Id).IsEditing);
    }

    [Fact]
    public void Escape_CommitsThePendingEdits_AndReturnsTheRowToDisplay()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 2 · single truss");
        row.EditCommand.Execute(null);
        row.EditTitle = "Test 2 · single truss, braced";
        row.EditResult = "21";
        row.EditNote = "Cross-bracing added.";

        Assert.True(scene.Log.FinishEdit());

        var stored = StoredEntry(scene, row.Id);
        Assert.Equal(
            ("Test 2 · single truss, braced", (double?)21, (string?)"Cross-bracing added."),
            (stored.Title, stored.Result, stored.Note));
        Assert.DoesNotContain(scene.Log.Entries, e => e.IsEditing);
        Assert.Equal("21 kg", Row(scene, row.Id).ResultText);
    }

    [Fact]
    public void ABlankTitle_IsRefused_AndTheRowStaysInEditMode()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 2 · single truss");
        row.EditCommand.Execute(null);
        row.EditTitle = "  ";

        Assert.False(scene.Log.CommitEditTitle());

        Assert.Equal("A log entry needs a title.", scene.Shell.Failures.Message);
        Assert.Equal("Test 2 · single truss", StoredEntry(scene, row.Id).Title);
        Assert.True(Row(scene, row.Id).IsEditing);
    }

    [Fact]
    public void Escape_WithAResultThatIsNotANumber_IsRefused_AndTheRowStaysInEditMode()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 2 · single truss");
        row.EditCommand.Execute(null);
        row.EditResult = "about 20";

        Assert.False(scene.Log.FinishEdit());

        Assert.Equal("Enter a number.", scene.Shell.Failures.Message);
        Assert.Equal(19, StoredEntry(scene, row.Id).Result);
        Assert.True(Row(scene, row.Id).IsEditing);
    }

    [Fact]
    public void OpeningAnotherRowsEdit_CommitsTheFirst_AndOnlyOneRowEdits()
    {
        var scene = OpenLoadTests();
        var first = Row(scene, "Test 2 · single truss");
        first.EditCommand.Execute(null);
        first.EditNote = "Held well.";

        Row(scene, "Test 1 · prototype").EditCommand.Execute(null);

        Assert.Equal("Held well.", StoredEntry(scene, first.Id).Note);
        var editing = Assert.Single(scene.Log.Entries, e => e.IsEditing);
        Assert.Equal("Test 1 · prototype", editing.Title);
    }

    [Fact]
    public void OpeningAnotherRowsEdit_WhenTheFirstCannotSave_KeepsTheFirstEditing()
    {
        var scene = OpenLoadTests();
        var first = Row(scene, "Test 2 · single truss");
        first.EditCommand.Execute(null);
        first.EditTitle = " ";

        Row(scene, "Test 1 · prototype").EditCommand.Execute(null);

        Assert.Equal("A log entry needs a title.", scene.Shell.Failures.Message);
        var editing = Assert.Single(scene.Log.Entries, e => e.IsEditing);
        Assert.Equal(first.Id, editing.Id);
    }

    [Fact]
    public void TheShellsEscape_CommitsTheEditedRow_AndAFailedCommitKeepsItEditing()
    {
        var scene = OpenLoadTests();
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        var row = Row(scene, "Test 1 · prototype");
        row.EditCommand.Execute(null);
        row.EditResult = "not a number";

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Equal("Enter a number.", scene.Shell.Failures.Message);
        var stillEditing = Row(scene, row.Id);
        Assert.True(stillEditing.IsEditing);

        stillEditing.EditResult = "14";
        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Equal(14, StoredEntry(scene, row.Id).Result);
        Assert.Null(scene.Log.EditingRow);
        Assert.DoesNotContain(scene.Log.Entries, e => e.IsEditing);
        Assert.NotNull(scene.Detail.Log);
    }

    // ---- leaving with a row in edit mode (F4 fix round 1) -------------------------------------

    [Fact]
    public void SelectingAnotherSection_CommitsTheEditedRow()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 4 · full bridge v2");
        row.EditCommand.Execute(null);
        row.EditResult = "35";

        scene.Select("Materials");

        Assert.Equal(35, StoredEntry(scene, row.Id).Result);
        Assert.Null(scene.Detail.Log);
        Assert.True(scene.Detail.IsTrackerSelected);
    }

    [Fact]
    public void SelectingAnotherSection_WhenTheCommitIsRefused_GoesAnyway_WithTheNotice()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 4 · full bridge v2");
        row.EditCommand.Execute(null);
        row.EditTitle = " ";

        scene.Select("Materials");

        Assert.Equal("A log entry needs a title.", scene.Shell.Failures.Message);
        Assert.Equal("Test 4 · full bridge v2", StoredEntry(scene, row.Id).Title);
        Assert.True(scene.Detail.IsTrackerSelected);
    }

    [Fact]
    public void LeavingThePage_CommitsTheEditedRow()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 2 · single truss");
        row.EditCommand.Execute(null);
        row.EditNote = "Held at 19 kg.";

        scene.Shell.Projects.CloseDetail();

        Assert.Equal("Held at 19 kg.", StoredEntry(scene, row.Id).Note);
        Assert.Null(scene.Shell.Projects.Detail);
    }

    [Fact]
    public void LeavingThePage_WhenTheCommitIsRefused_StaysPut_WithTheNotice()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 2 · single truss");
        row.EditCommand.Execute(null);
        row.EditResult = "about 20";

        scene.Shell.Projects.CloseDetail();

        Assert.Equal("Enter a number.", scene.Shell.Failures.Message);
        Assert.NotNull(scene.Shell.Projects.Detail);
        Assert.True(Row(scene, row.Id).IsEditing);

        Row(scene, row.Id).EditResult = "about 20";
        Assert.False(scene.Shell.Projects.OnLeft());
        Row(scene, row.Id).EditResult = "20";
        Assert.True(scene.Shell.Projects.OnLeft());
        Assert.Equal(20, StoredEntry(scene, row.Id).Result);
    }

    // ---- an outside refresh while a row is being edited (H2) -----------------------------------

    [Fact]
    public void AnOutsideRefresh_KeepsTheRowEditing_WithWhatWasTyped_AndWritesNothing()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 2 · single truss");
        row.EditCommand.Execute(null);
        row.EditTitle = "Test 2 · single truss, braced";
        row.EditResult = "21";
        row.EditNote = "Cross-bracing added.";
        var counts = new Counts(scene);

        scene.Shell.Calendar.NotifyTasksMutated();

        Assert.Equal(1, counts.Reloads);
        var reloaded = Row(scene, row.Id);
        Assert.NotSame(row, reloaded);
        Assert.Same(reloaded, scene.Log.EditingRow);
        Assert.True(reloaded.IsEditing);
        Assert.Equal(
            ("Test 2 · single truss, braced", "21", "Cross-bracing added."),
            (reloaded.EditTitle, reloaded.EditResult, reloaded.EditNote));
        var stored = StoredEntry(scene, row.Id);
        Assert.Equal(
            ("Test 2 · single truss", (double?)19, (string?)null),
            (stored.Title, stored.Result, stored.Note));
    }

    [Fact]
    public void AnOutsideRefresh_TakesAnOutsideChange_ToAFieldNothingWasTypedIn()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 2 · single truss");
        row.EditCommand.Execute(null);
        row.EditResult = "21";
        var entry = StoredEntry(scene, row.Id);
        scene.Sections.UpdateLogEntry(entry.Id, entry.LoggedOn, "Test 2 · renamed elsewhere", entry.Result, "Noted elsewhere.");

        scene.Shell.Calendar.NotifyTasksMutated();

        var reloaded = Row(scene, row.Id);
        Assert.True(reloaded.IsEditing);
        Assert.Equal(
            ("Test 2 · renamed elsewhere", "21", "Noted elsewhere."),
            (reloaded.EditTitle, reloaded.EditResult, reloaded.EditNote));
    }

    [Fact]
    public void AnOutsideRefresh_AfterTheEditedEntryWasDeleted_LeavesEditMode()
    {
        var scene = OpenLoadTests();
        var row = Row(scene, "Test 2 · single truss");
        row.EditCommand.Execute(null);
        row.EditTitle = "Test 2 · single truss, braced";
        scene.Sections.DeleteLogEntry(row.Id);

        scene.Shell.Calendar.NotifyTasksMutated();

        Assert.Null(scene.Log.EditingRow);
        Assert.DoesNotContain(scene.Log.Entries, e => e.IsEditing);
        Assert.True(scene.Log.FinishEdit());
        Assert.Equal(3, scene.Log.Entries.Count);
    }

    [Fact]
    public void AnOutsideRefresh_KeepsTheAddEntryRowsTypedFields()
    {
        var scene = OpenLoadTests();
        scene.Log.SetNewEntryDate(Today.AddDays(-1));
        scene.Log.NewEntryTitle = "Test 5 · glued gussets";
        scene.Log.NewEntryResult = "33";
        scene.Log.NewEntryNote = "Still drying.";

        scene.Shell.Calendar.NotifyTasksMutated();

        Assert.Equal(
            (Today.AddDays(-1), "Test 5 · glued gussets", "33", "Still drying."),
            (scene.Log.NewEntryDate, scene.Log.NewEntryTitle, scene.Log.NewEntryResult, scene.Log.NewEntryNote));
        Assert.Equal(4, scene.Log.Entries.Count);
    }
}
