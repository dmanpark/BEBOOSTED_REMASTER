using BeBoosted.Application.Calendar;
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Sequence sections (Slice D, Task D2; frame D1): the rail lists them beside the Trackers; a
/// Sequence shows numbered steps with the Daily list's round checkbox, the title, spec text and
/// the linked-task line that expand under the step, an inline Add step and drag to reorder. A
/// step's check is its Done status. Clicking a step opens the item panel with the done flag in
/// place of the segmented status. + Section offers Tracker and Sequence. Every write reloads
/// once and announces once.
/// </summary>
public sealed class SequenceSectionViewModelTests
{
    private sealed record Scene(
        ShellViewModel Shell,
        SectionService Sections,
        CalendarService Calendar,
        SeededWorkspace Seeded,
        ProjectSection Procedure)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");

        public SequenceSectionViewModel Sequence => Detail.Sequence ?? throw new InvalidOperationException("No Sequence.");

        public ProjectRailEntryViewModel Entry(string title) => Detail.RailEntries.Single(e => e.Title == title);

        public void Select(string title) => Detail.SelectedRailEntry = Entry(title);

        public SectionItem Stored(string title) => Sections.GetItems(Procedure.Id).Single(i => i.Title == title);
    }

    /// <summary>
    /// The <c>bb seed</c> sample set with a Sequence "Build procedure" added to Physics Bridge
    /// after its Tracker "Materials": four steps, the first checked, the third with spec text.
    /// </summary>
    private static Scene Open()
    {
        var shell = TestShell.Create();
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        var sections = TestShell.SectionServiceOf(shell);
        var procedure = sections.CreateSection(seeded.PhysicsBridge.Id, SectionKind.Sequence, "Build procedure", null);
        var cut = sections.CreateItem(procedure.Id, "Cut balsa strips to length");
        sections.SetItemStatus(cut.Id, ItemStatus.Done);
        sections.CreateItem(procedure.Id, "Glue the bottom chords");
        var gussets = sections.CreateItem(procedure.Id, "Glue the gussets");
        sections.SetItemSpec(gussets.Id, "PVA, clamp 30 min.");
        sections.CreateItem(procedure.Id, "Assemble the side trusses");
        shell.Projects.OpenProject(seeded.PhysicsBridge.Id);
        return new Scene(shell, sections, TestShell.CalendarServiceOf(shell), seeded, procedure);
    }

    private static Scene OpenProcedure()
    {
        var scene = Open();
        scene.Select("Build procedure");
        return scene;
    }

    /// <summary>Counts the Sequence's reloads (one Reset of its steps each) and the shell's announcements.</summary>
    private sealed class Counts
    {
        public Counts(Scene scene)
        {
            scene.Sequence.Steps.CollectionChanged += (_, e) =>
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

    private static List<string> Titles(SequenceSectionViewModel sequence) => [.. sequence.Steps.Select(s => s.Title)];

    private static SequenceStepViewModel Step(Scene scene, string title) => scene.Sequence.Steps.Single(s => s.Title == title);

    // ---- the rail -------------------------------------------------------------------------

    [Fact]
    public void TheRail_ListsSequencesBesideTrackers_InTheirOrder_AndASequenceHasNoLabels()
    {
        var scene = Open();

        Assert.Equal(["Board", "Materials", "Build procedure"], scene.Detail.RailEntries.Select(e => e.Title));
        var entry = scene.Entry("Build procedure");
        Assert.True(entry.IsSequence);
        Assert.False(entry.IsTracker);
        Assert.False(entry.HasLabels);
        Assert.True(scene.Entry("Materials").HasLabels);
        Assert.False(scene.Entry("Materials").IsSequence);
    }

    [Fact]
    public void SelectingASequence_ShowsItsStepsNumberedInOrder_WithTheirChecks_InPlaceOfTheBoard()
    {
        var scene = OpenProcedure();

        Assert.False(scene.Detail.IsBoardSelected);
        Assert.False(scene.Detail.IsTrackerSelected);
        Assert.True(scene.Detail.IsSequenceSelected);
        Assert.Null(scene.Detail.Tracker);
        var sequence = scene.Sequence;
        Assert.Equal("Build procedure", sequence.Title);
        Assert.Equal("SEQUENCE", sequence.KindLabel);
        Assert.Equal(
            ["Cut balsa strips to length", "Glue the bottom chords", "Glue the gussets", "Assemble the side trusses"],
            Titles(sequence));
        Assert.Equal(["01", "02", "03", "04"], sequence.Steps.Select(s => s.NumberText));
        Assert.Equal([true, false, false, false], sequence.Steps.Select(s => s.IsDone));
    }

    [Theory]
    [InlineData(0, "01")]
    [InlineData(8, "09")]
    [InlineData(9, "10")]
    [InlineData(99, "100")]
    public void AStepsNumber_IsItsPlace_TwoDigitsAtLeast(int index, string expected)
        => Assert.Equal(expected, SequenceStepViewModel.NumberFor(index));

    [Fact]
    public void SelectingTheBoardOrATracker_ClearsTheSequence()
    {
        var scene = OpenProcedure();

        scene.Select("Materials");
        Assert.Null(scene.Detail.Sequence);
        Assert.True(scene.Detail.IsTrackerSelected);
        Assert.False(scene.Detail.IsSequenceSelected);

        scene.Select("Build procedure");
        scene.Select("Board");
        Assert.Null(scene.Detail.Sequence);
        Assert.Null(scene.Detail.Tracker);
        Assert.True(scene.Detail.IsBoardSelected);
    }

    // ---- the check ------------------------------------------------------------------------

    [Fact]
    public void CheckingAStep_MarksItDone_AndUncheckingSetsItBackToPlanned_EachWithOneReloadAndOneAnnouncement()
    {
        var scene = OpenProcedure();
        var counts = new Counts(scene);
        var chords = Step(scene, "Glue the bottom chords");
        Assert.Equal("Check off Glue the bottom chords", chords.CheckName);

        chords.ToggleDoneCommand.Execute(null);

        Assert.Equal(ItemStatus.Done, scene.Stored("Glue the bottom chords").Status);
        var checkedRow = Step(scene, "Glue the bottom chords");
        Assert.True(checkedRow.IsDone);
        Assert.Equal("Uncheck Glue the bottom chords", checkedRow.CheckName);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));

        checkedRow.ToggleDoneCommand.Execute(null);

        Assert.Equal(ItemStatus.Planned, scene.Stored("Glue the bottom chords").Status);
        Assert.False(Step(scene, "Glue the bottom chords").IsDone);
        Assert.Equal((2, 2), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void CheckingAStep_LeavesItsLinkedTaskOpen()
    {
        var scene = Open();
        var step = scene.Stored("Glue the bottom chords");
        var task = scene.Calendar.CreateTask(new TaskDetailsRequest(
            "Glue chords", scene.Seeded.PhysicsBridge.Id, null, null, step.Id));
        scene.Select("Build procedure");

        Step(scene, "Glue the bottom chords").ToggleDoneCommand.Execute(null);

        Assert.Equal(ItemStatus.Done, scene.Stored("Glue the bottom chords").Status);
        var stored = TestShell.CalendarServiceOf(scene.Shell).GetTask(task.Id);
        Assert.False(stored?.IsCompleted);
        Assert.Equal(step.Id, stored?.SectionItemId);
        Assert.Equal(["Glue chords"], Step(scene, "Glue the bottom chords").LinkedTasks.Select(t => t.Title));
    }

    [Fact]
    public void CheckingAStepDeletedElsewhere_SaysSo_AndTheStepGoes()
    {
        var scene = OpenProcedure();
        var chords = Step(scene, "Glue the bottom chords");
        scene.Sections.DeleteItem(chords.Id);

        chords.ToggleDoneCommand.Execute(null);

        Assert.Equal("That item no longer exists.", scene.Shell.Failures.Message);
        scene.Detail.Refresh();
        Assert.DoesNotContain("Glue the bottom chords", Titles(scene.Sequence));
    }

    // ---- Add step -------------------------------------------------------------------------

    [Fact]
    public void AddStep_AppendsAnUncheckedStep_NumbersIt_ClearsTheRow_WithOneReloadAndOneAnnouncement()
    {
        var scene = OpenProcedure();
        var counts = new Counts(scene);
        scene.Sequence.NewStepTitle = "Cure 24 h";

        Assert.True(scene.Sequence.TryAddStep());

        var last = scene.Sequence.Steps[^1];
        Assert.Equal(("Cure 24 h", "05", false), (last.Title, last.NumberText, last.IsDone));
        Assert.Equal(ItemStatus.Planned, scene.Stored("Cure 24 h").Status);
        Assert.Equal(string.Empty, scene.Sequence.NewStepTitle);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void AddStep_WithABlankTitle_SaysWhy_AndKeepsTheText()
    {
        var scene = OpenProcedure();
        scene.Sequence.NewStepTitle = "   ";

        Assert.False(scene.Sequence.TryAddStep());

        Assert.Equal("An item needs a title.", scene.Shell.Failures.Message);
        Assert.Equal("   ", scene.Sequence.NewStepTitle);
        Assert.Equal(4, scene.Sections.GetItems(scene.Procedure.Id).Count);
        Assert.Equal(4, scene.Sequence.Steps.Count);
    }

    // ---- reorder --------------------------------------------------------------------------

    [Fact]
    public void DroppingAStepOnAnother_TakesItsPlace_AndTheNumbersFollow_WithOneReloadAndOneAnnouncement()
    {
        var scene = OpenProcedure();
        var counts = new Counts(scene);
        var sequence = scene.Sequence;

        Assert.True(sequence.CanMoveStep(sequence.Steps[3], sequence.Steps[1]));
        Assert.True(sequence.MoveStep(sequence.Steps[3], sequence.Steps[1]));

        Assert.Equal(
            ["Cut balsa strips to length", "Assemble the side trusses", "Glue the bottom chords", "Glue the gussets"],
            Titles(sequence));
        Assert.Equal(
            Titles(sequence),
            scene.Sections.GetItems(scene.Procedure.Id).Select(i => i.Title));
        Assert.Equal("02", Step(scene, "Assemble the side trusses").NumberText);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));

        // Downward: the step goes after the one it was dropped on.
        Assert.True(sequence.MoveStep(sequence.Steps[0], sequence.Steps[2]));
        Assert.Equal(
            ["Assemble the side trusses", "Glue the bottom chords", "Cut balsa strips to length", "Glue the gussets"],
            Titles(sequence));
    }

    [Fact]
    public void DroppingAStepOnItself_WritesNothing()
    {
        var scene = OpenProcedure();
        var counts = new Counts(scene);
        var step = scene.Sequence.Steps[1];

        Assert.False(scene.Sequence.CanMoveStep(step, step));
        Assert.False(scene.Sequence.MoveStep(step, step));
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void DroppingAStepDeletedElsewhere_SaysSo()
    {
        var scene = OpenProcedure();
        var sequence = scene.Sequence;
        var target = sequence.Steps[0];
        scene.Sections.DeleteItem(target.Id);

        Assert.False(sequence.MoveStep(sequence.Steps[3], target));

        Assert.Equal("That item no longer exists.", scene.Shell.Failures.Message);
    }

    // ---- spec text and the linked-task line ---------------------------------------------------

    [Fact]
    public void AStepWithSpecText_Expands_AndTheExpansionSurvivesTheReloadAfterAWrite()
    {
        var scene = OpenProcedure();
        var gussets = Step(scene, "Glue the gussets");
        Assert.True(gussets.CanExpand);
        Assert.False(gussets.IsExpanded);
        Assert.Equal("PVA, clamp 30 min.", gussets.Spec);
        Assert.True(gussets.HasSpec);
        Assert.Equal("Show details of Glue the gussets", gussets.ExpandName);

        gussets.ToggleExpandedCommand.Execute(null);

        Assert.True(gussets.IsExpanded);
        Assert.Equal("Hide details of Glue the gussets", gussets.ExpandName);

        Step(scene, "Glue the bottom chords").ToggleDoneCommand.Execute(null);
        Assert.True(Step(scene, "Glue the gussets").IsExpanded);
        Assert.False(Step(scene, "Glue the bottom chords").IsExpanded);

        Step(scene, "Glue the gussets").ToggleExpandedCommand.Execute(null);
        Assert.False(Step(scene, "Glue the gussets").IsExpanded);
    }

    [Fact]
    public void AStepWithNeitherSpecNorLinkedTask_HasNothingToExpand()
    {
        var scene = OpenProcedure();
        var chords = Step(scene, "Glue the bottom chords");

        Assert.False(chords.CanExpand);
        chords.ToggleExpandedCommand.Execute(null);
        Assert.False(chords.IsExpanded);
    }

    // ---- attached cards as chips (Slice D) ----------------------------------------------------

    private static BeBoosted.Domain.Projects.Resource ReferenceCard(Scene scene, string title)
        => TestShell.ProjectServiceOf(scene.Shell).GetResources(scene.Seeded.Reference.Id).Single(r => r.Title == title);

    [Fact]
    public void AStepsAttachedCards_ShowAsChips_WithTheirKindAndTitle_InTheStepsOrder()
    {
        var scene = Open();
        var gussets = scene.Stored("Glue the gussets");
        scene.Sections.AttachCard(gussets.Id, ReferenceCard(scene, "Gusset template").Id);
        scene.Sections.AttachCard(gussets.Id, ReferenceCard(scene, "Glue cure times").Id);

        scene.Select("Build procedure");

        var step = Step(scene, "Glue the gussets");
        Assert.True(step.HasAttached);
        Assert.Equal(
            [("PDF", "Gusset template"), ("NOTE", "Glue cure times")],
            step.Attached.Select(c => (c.KindLabel, c.Title)));
        Assert.All(scene.Sequence.Steps.Where(s => s.Title != "Glue the gussets"), s => Assert.False(s.HasAttached));
    }

    [Fact]
    public void RemovingAnAttachedCardFromTheBoard_TakesItsChipAway()
    {
        var scene = Open();
        var gussets = scene.Stored("Glue the gussets");
        scene.Sections.AttachCard(gussets.Id, ReferenceCard(scene, "Glue cure times").Id);
        scene.Select("Build procedure");
        Assert.True(Step(scene, "Glue the gussets").HasAttached);

        scene.Detail.Board.Cards.Single(c => c.Title == "Glue cure times").RemoveCommand.Execute(null);
        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.False(Step(scene, "Glue the gussets").HasAttached);
        Assert.Empty(Step(scene, "Glue the gussets").Attached);
    }

    [Fact]
    public void ALinkedOpenTask_ShowsUnderItsStep_WithItsNextSession_AndOpensTheTaskEditor()
    {
        var scene = Open();
        var step = scene.Stored("Glue the bottom chords");
        var task = scene.Calendar.CreateTask(new TaskDetailsRequest(
            "Glue chords", scene.Seeded.PhysicsBridge.Id, null, null, step.Id));
        // Two days after the design date (Tue, Aug 11 2026): Thursday.
        scene.Calendar.AddSession(task.Id, new TaskScheduleRequest(
            TestShell.DesignDate.AddDays(2), new TimeOnly(15, 0), new TimeOnly(16, 30), null));
        scene.Calendar.AddSession(task.Id, new TaskScheduleRequest(
            TestShell.DesignDate.AddDays(5), new TimeOnly(15, 0), new TimeOnly(16, 30), null));
        scene.Detail.Refresh();
        scene.Select("Build procedure");
        TaskId? edited = null;
        scene.Shell.Projects.TaskEditRequested += id => edited = id;

        var chords = Step(scene, "Glue the bottom chords");

        Assert.True(chords.CanExpand);
        Assert.False(chords.HasSpec);
        var link = Assert.Single(chords.LinkedTasks);
        Assert.Equal(("Glue chords", "THU 3:00 – 4:30 PM", true), (link.Title, link.SessionText, link.HasSession));
        Assert.Equal("Edit task Glue chords", link.EditName);
        link.EditCommand.Execute(null);
        Assert.Equal(task.Id, edited);
    }

    [Fact]
    public void ALinkedTaskWithNoUpcomingSession_ShowsItsTitleAlone_AndACompletedOneIsLeftOut()
    {
        var scene = Open();
        var step = scene.Stored("Glue the gussets");
        scene.Calendar.CreateTask(new TaskDetailsRequest("Buy clamps", scene.Seeded.PhysicsBridge.Id, null, null, step.Id));
        var done = scene.Calendar.CreateTask(new TaskDetailsRequest(
            "Mix the glue", scene.Seeded.PhysicsBridge.Id, null, null, step.Id));
        scene.Calendar.CompleteTask(done.Id);
        scene.Detail.Refresh();
        scene.Select("Build procedure");

        var link = Assert.Single(Step(scene, "Glue the gussets").LinkedTasks);

        Assert.Equal(("Buy clamps", string.Empty, false), (link.Title, link.SessionText, link.HasSession));
    }

    [Fact]
    public void ALinkedTasksSessionLine_IsTheDayInCapsThenTheCapitalisedTimeRange_ForSameAndCrossMeridiemSessions()
    {
        var scene = Open();
        var step = scene.Stored("Glue the gussets");
        var morning = scene.Calendar.CreateTask(new TaskDetailsRequest(
            "Sand edges", scene.Seeded.PhysicsBridge.Id, null, null, step.Id));
        var afternoon = scene.Calendar.CreateTask(new TaskDetailsRequest(
            "Press panels", scene.Seeded.PhysicsBridge.Id, null, null, step.Id));
        var day = TestShell.DesignDate.AddDays(2);
        scene.Calendar.AddSession(morning.Id, new TaskScheduleRequest(day, new TimeOnly(11, 0), new TimeOnly(12, 30), null));
        scene.Calendar.AddSession(afternoon.Id, new TaskScheduleRequest(day, new TimeOnly(15, 0), new TimeOnly(16, 30), null));
        scene.Detail.Refresh();
        scene.Select("Build procedure");

        var lines = Step(scene, "Glue the gussets").LinkedTasks.ToDictionary(l => l.Title, l => l.SessionText);

        var dayCaps = day.ToString("ddd", System.Globalization.CultureInfo.InvariantCulture).ToUpperInvariant();
        Assert.Equal($"{dayCaps} 11:00 AM – 12:30 PM", lines["Sand edges"]);
        Assert.Equal($"{dayCaps} 3:00 – 4:30 PM", lines["Press panels"]);
    }

    [Fact]
    public void TheNewSectionLabelField_IsNamedForTheChosenKind_NumberLabelForATracker_ResultLabelForALog()
    {
        var detail = Open().Detail;

        Assert.Equal("Number label", detail.NewSectionLabelName);

        detail.NewSectionKinds[2].SelectCommand.Execute(null);
        Assert.Equal(SectionKind.Log, detail.NewSectionKind);
        Assert.Equal("Result label", detail.NewSectionLabelName);

        detail.NewSectionKinds[0].SelectCommand.Execute(null);
        Assert.Equal("Number label", detail.NewSectionLabelName);
    }

    [Fact]
    public void TheEditLabelsField_IsNamedResultLabelOnALogsRailEntry_AndNumberLabelOnATrackers()
    {
        var scene = Open();
        scene.Sections.CreateSection(scene.Seeded.PhysicsBridge.Id, SectionKind.Log, "Load runs", "Failure load");
        scene.Detail.Refresh();

        Assert.Equal("Result label", scene.Entry("Load runs").LabelFieldName);
        Assert.Equal("Number label", scene.Entry("Materials").LabelFieldName);
    }

    // ---- the item panel ---------------------------------------------------------------------

    [Fact]
    public void ClickingAStep_OpensTheItemPanel_WithTheDoneFlag_InPlaceOfTheStatusAndNumber()
    {
        var scene = OpenProcedure();
        var counts = new Counts(scene);
        var chords = Step(scene, "Glue the bottom chords");

        chords.OpenCommand.Execute(null);

        var panel = Assert.IsType<ItemPanelViewModel>(scene.Detail.ItemPanel);
        Assert.Equal(chords.Id, panel.ItemId);
        Assert.True(panel.IsSequence);
        Assert.False(panel.ShowsStatus);
        Assert.False(panel.ShowsNumber);
        Assert.False(panel.IsDone);
        Assert.Equal("Check off Glue the bottom chords", panel.DoneName);
        Assert.True(Step(scene, "Glue the bottom chords").IsSelected);
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void TheDoneFlag_ChecksTheStep_InThePanelAndTheList_WithOneReloadAndOneAnnouncement()
    {
        var scene = OpenProcedure();
        Step(scene, "Glue the bottom chords").OpenCommand.Execute(null);
        var counts = new Counts(scene);
        var panel = scene.Detail.ItemPanel!;

        panel.ToggleDoneCommand.Execute(null);

        Assert.Equal(ItemStatus.Done, scene.Stored("Glue the bottom chords").Status);
        Assert.True(panel.IsDone);
        Assert.Equal("Uncheck Glue the bottom chords", panel.DoneName);
        Assert.True(Step(scene, "Glue the bottom chords").IsDone);
        Assert.True(Step(scene, "Glue the bottom chords").IsSelected);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));

        panel.ToggleDoneCommand.Execute(null);
        Assert.Equal(ItemStatus.Planned, scene.Stored("Glue the bottom chords").Status);
    }

    [Fact]
    public void ATrackersPanel_KeepsTheSegmentedStatusAndTheNumber()
    {
        var scene = Open();
        scene.Select("Materials");
        scene.Detail.Tracker!.Rows[0].OpenCommand.Execute(null);

        var panel = scene.Detail.ItemPanel!;

        Assert.False(panel.IsSequence);
        Assert.True(panel.ShowsStatus);
        Assert.True(panel.ShowsNumber);
    }

    [Fact]
    public void LeavingTheSequence_ClosesItsPanel()
    {
        var scene = OpenProcedure();
        Step(scene, "Glue the gussets").OpenCommand.Execute(null);
        var panel = scene.Detail.ItemPanel!;

        scene.Select("Materials");

        Assert.Null(scene.Detail.ItemPanel);
        Assert.True(panel.IsClosed);
    }

    [Fact]
    public void ClosingThePanel_ClearsTheStepsMark()
    {
        var scene = OpenProcedure();
        Step(scene, "Glue the gussets").OpenCommand.Execute(null);

        scene.Detail.CloseItemPanel();

        Assert.All(scene.Sequence.Steps, s => Assert.False(s.IsSelected));
    }

    // ---- + Section ----------------------------------------------------------------------------

    [Fact]
    public void NewSection_OffersTrackerAndSequence_InTheCopysWords_WithTrackerChosen()
    {
        var detail = Open().Detail;

        // Log joined in Task D3 and Writing in D4 (their own test classes cover them).
        Assert.Equal(
            [
                "Tracker · Named items with a status", "Sequence · Steps in order",
                "Log · Dated entries with a result", "Writing · One long note",
            ],
            detail.NewSectionKinds.Select(k => k.Label));
        Assert.Equal([true, false, false, false], detail.NewSectionKinds.Select(k => k.IsSelected));
        Assert.Equal(SectionKind.Tracker, detail.NewSectionKind);
        Assert.True(detail.ShowsNewSectionLabel);
    }

    [Fact]
    public void ChoosingSequence_HidesTheNumberLabel_AndCreatesASequenceWithNoLabel_ThatOpens()
    {
        var scene = Open();
        var announcements = 0;
        scene.Shell.Calendar.DataChanged += () => announcements++;
        scene.Detail.BeginNewSection();
        scene.Detail.NewSectionKinds[1].SelectCommand.Execute(null);
        scene.Detail.NewSectionName = "Test procedure";
        scene.Detail.NewSectionLabel = "Ignored";

        Assert.Equal(SectionKind.Sequence, scene.Detail.NewSectionKind);
        Assert.Equal([false, true, false, false], scene.Detail.NewSectionKinds.Select(k => k.IsSelected));
        Assert.False(scene.Detail.ShowsNewSectionLabel);
        Assert.True(scene.Detail.TryCreateSection());

        var stored = scene.Sections.GetSections(scene.Seeded.PhysicsBridge.Id)[^1];
        Assert.Equal((SectionKind.Sequence, "Test procedure", (string?)null), (stored.Kind, stored.Title, stored.NumberLabel));
        Assert.Same(scene.Entry("Test procedure"), scene.Detail.SelectedRailEntry);
        Assert.Equal("Test procedure", scene.Sequence.Title);
        Assert.Empty(scene.Sequence.Steps);
        Assert.Equal(1, announcements);
    }

    [Fact]
    public void BeginNewSection_GoesBackToTracker()
    {
        var scene = Open();
        scene.Detail.NewSectionKinds[1].SelectCommand.Execute(null);

        scene.Detail.BeginNewSection();

        Assert.Equal(SectionKind.Tracker, scene.Detail.NewSectionKind);
        Assert.True(scene.Detail.ShowsNewSectionLabel);
    }

    // ---- the rail's menu on a Sequence ----------------------------------------------------------

    [Fact]
    public void RenamingTheSequence_RenamesItsHeader_KeepingTheSelection()
    {
        var scene = OpenProcedure();
        var sequence = scene.Sequence;
        var entry = scene.Entry("Build procedure");
        entry.BeginRename();
        entry.RenameTitle = "Assembly";

        Assert.True(entry.TryCommitRename());

        Assert.Same(sequence, scene.Detail.Sequence);
        Assert.Equal("Assembly", scene.Sequence.Title);
        Assert.Same(entry, scene.Detail.SelectedRailEntry);
    }

    [Fact]
    public void DeletingTheSequence_CountsItsSteps_AndConfirmingFallsBackToTheBoard()
    {
        var scene = OpenProcedure();

        scene.Entry("Build procedure").RequestDeleteCommand.Execute(null);

        Assert.Equal(
            "Delete 'Build procedure'? Its 4 items go with it. Tasks linked to them stay, unlinked. Board cards stay.",
            scene.Detail.Confirmation?.Message);
        scene.Detail.ConfirmPromptCommand.Execute(null);
        Assert.DoesNotContain(scene.Sections.GetSections(scene.Seeded.PhysicsBridge.Id), s => s.Kind == SectionKind.Sequence);
        Assert.Null(scene.Detail.Sequence);
        Assert.True(scene.Detail.IsBoardSelected);
    }

    // ---- deleting a step (F4) ---------------------------------------------------------------

    [Fact]
    public void DeletingAStep_AsksInTheCopysWords_AndKeepChangesNothing()
    {
        var scene = OpenProcedure();
        var counts = new Counts(scene);

        Step(scene, "Glue the gussets").RequestDeleteCommand.Execute(null);

        var prompt = scene.Detail.Confirmation;
        Assert.NotNull(prompt);
        Assert.Equal(
            "Delete 'Glue the gussets'? Tasks linked to it stay, unlinked. Attached cards stay on the Board.",
            prompt.Message);
        Assert.Equal(("Delete", "Keep"), (prompt.ConfirmLabel, prompt.KeepLabel));

        scene.Detail.KeepPromptCommand.Execute(null);

        Assert.Null(scene.Detail.Confirmation);
        Assert.Equal(4, scene.Sections.GetItems(scene.Procedure.Id).Count);
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void ShellEscape_OnAStepsDeleteCard_KeepsTheStep()
    {
        var scene = OpenProcedure();
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        var counts = new Counts(scene);
        Step(scene, "Glue the gussets").RequestDeleteCommand.Execute(null);
        Assert.NotNull(scene.Detail.Confirmation);

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Null(scene.Detail.Confirmation);
        Assert.Contains(scene.Sections.GetItems(scene.Procedure.Id), i => i.Title == "Glue the gussets");
        Assert.Equal(4, scene.Sequence.Steps.Count);
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void DeletingAStep_OnConfirm_RemovesIt_AndTheStepsAfterItCloseTheGap()
    {
        var scene = OpenProcedure();
        var counts = new Counts(scene);

        Step(scene, "Glue the bottom chords").RequestDeleteCommand.Execute(null);
        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal(
            [("01", "Cut balsa strips to length"), ("02", "Glue the gussets"), ("03", "Assemble the side trusses")],
            scene.Sequence.Steps.Select(s => (s.NumberText, s.Title)));
        Assert.Equal(3, scene.Sections.GetItems(scene.Procedure.Id).Count);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void DeletingTheStepWhosePanelIsOpen_ClosesThePanel()
    {
        var scene = OpenProcedure();
        var gussets = Step(scene, "Glue the gussets");
        gussets.OpenCommand.Execute(null);
        Assert.NotNull(scene.Detail.ItemPanel);

        gussets.RequestDeleteCommand.Execute(null);
        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Null(scene.Detail.ItemPanel);
    }
}
