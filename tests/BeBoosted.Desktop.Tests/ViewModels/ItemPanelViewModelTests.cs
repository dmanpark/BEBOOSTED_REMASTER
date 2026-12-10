using System.Globalization;
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// The item panel (Slice C, Task C4): clicking a Tracker item opens it over the right column with
/// its title, segmented status, number under the section's label, spec text, the evidence line and
/// its linked tasks' own session counts. Each field saves on commit with one reload and one
/// announcement; the status is the owner's alone and never touches a linked task; × or Escape closes.
/// </summary>
public sealed class ItemPanelViewModelTests
{
    private sealed record Scene(ShellViewModel Shell, SectionService Sections, SeededWorkspace Seeded, InMemoryTaskRepository Tasks)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");

        public TrackerSectionViewModel Tracker => Detail.Tracker ?? throw new InvalidOperationException("No Tracker.");

        public ItemPanelViewModel Panel => Detail.ItemPanel ?? throw new InvalidOperationException("No panel.");

        public void Select(string title) => Detail.SelectedRailEntry = Detail.RailEntries.Single(e => e.Title == title);

        public ItemPanelViewModel Open(string item)
        {
            Tracker.Rows.Single(r => r.Title == item).OpenCommand.Execute(null);
            return Panel;
        }

        public SectionItem Stored(SectionItemId id) => Sections.GetItems(Tracker.SectionId).Single(i => i.Id == id);
    }

    /// <summary>The <c>bb seed</c> sample set, on Overgrome's "Mobs" Tracker (labelled HP).</summary>
    private static Scene OpenMobs()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(seeded.Overgrome.Id);
        var scene = new Scene(shell, TestShell.SectionServiceOf(shell), seeded, tasks);
        scene.Select("Mobs");
        return scene;
    }

    /// <summary>Counts the panel's reloads (one Reset of its linked tasks each) and the shell's announcements.</summary>
    private sealed class Counts
    {
        public Counts(Scene scene)
        {
            scene.Panel.LinkedTasks.CollectionChanged += (_, e) =>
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

    // ---- opening ----------------------------------------------------------------------------

    [Fact]
    public void ClickingAnItem_OpensItsPanel_WithEveryField_AndSelectsItsRow()
    {
        var scene = OpenMobs();
        Assert.Null(scene.Detail.ItemPanel);
        Assert.False(scene.Detail.IsItemPanelOpen);

        var panel = scene.Open("Spore Crawler");

        Assert.True(scene.Detail.IsItemPanelOpen);
        Assert.Equal("Spore Crawler", panel.Title);
        Assert.Equal(ItemStatus.InProgress, panel.Status);
        Assert.Equal(
            [("Planned", false), ("In progress", true), ("Done", false), ("Dropped", false)],
            panel.StatusOptions.Select(o => (o.Label, o.IsSelected)));
        Assert.Equal("HP", panel.NumberLabel);
        Assert.Equal("40", panel.NumberText);
        Assert.Equal("Slow; bursts into spores when hit.", panel.SpecText);

        // "Sketch the Spore Crawler": Done 60 min ten days before the seed's today (Tue, Aug 11)
        // and 90 min two days before it.
        Assert.Equal("2 sessions · 2 h 30 · last Sun, Aug 9", panel.EvidenceText);
        Assert.True(panel.HasEvidence);
        var task = Assert.Single(panel.LinkedTasks);
        Assert.Equal(("Sketch the Spore Crawler", "2 of 2 sessions done"), (task.Title, task.SessionsText));

        Assert.Equal([true, false, false], scene.Tracker.Rows.Select(r => r.IsSelected));
    }

    [Fact]
    public void AnItemWithNoSessions_SaysSo_AndHasNoLinkedTasks()
    {
        var scene = OpenMobs();

        var panel = scene.Open("Mycelium Knight");

        Assert.Equal("No finished sessions yet.", panel.EvidenceText);
        Assert.False(panel.HasEvidence);
        Assert.Empty(panel.LinkedTasks);
        Assert.False(panel.HasLinkedTasks);
        Assert.Equal(string.Empty, panel.SpecText);
    }

    [Fact]
    public void ClickingAnotherItem_MovesThePanelAndTheSelection()
    {
        var scene = OpenMobs();
        scene.Open("Spore Crawler");

        var panel = scene.Open("Puffcap");

        Assert.Equal("Puffcap", panel.Title);
        Assert.Equal([false, false, true], scene.Tracker.Rows.Select(r => r.IsSelected));
    }

    // ---- the evidence copy ------------------------------------------------------------------

    [Theory]
    [InlineData(4, 330, "4 sessions · 5 h 30 · last Tue, Nov 24")]
    [InlineData(1, 45, "1 session · 45 min · last Tue, Nov 24")]
    [InlineData(2, 120, "2 sessions · 2 h · last Tue, Nov 24")]
    public void TheEvidenceLine_IsTheCopyTables(int sessions, int minutes, string expected)
        => Assert.Equal(
            expected,
            ItemPanelViewModel.EvidenceTextFor(new ItemEvidence(sessions, minutes, new DateOnly(2026, 11, 24), [])));

    [Fact]
    public void TheEvidenceLine_WithNoSessions_IsTheCopyTables()
        => Assert.Equal(
            "No finished sessions yet.", ItemPanelViewModel.EvidenceTextFor(new ItemEvidence(0, 0, null, [])));

    [Fact]
    public void TheEvidenceLine_NamesTheDayInEnglish_WhateverTheCulture()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal(
                "4 sessions · 5 h 30 · last Tue, Nov 24",
                ItemPanelViewModel.EvidenceTextFor(new ItemEvidence(4, 330, new DateOnly(2026, 11, 24), [])));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData(2, 3, "2 of 3 sessions done")]
    [InlineData(0, 1, "0 of 1 session done")]
    [InlineData(1, null, "1 session done")]
    [InlineData(4, null, "4 sessions done")]
    [InlineData(0, 0, "0 sessions done")]
    public void ALinkedTasksCount_SaysOfItsPlan_OnlyWhenItHasOne(int done, int? planned, string expected)
        => Assert.Equal(expected, ItemPanelViewModel.LinkedTaskTextFor(done, planned));

    // ---- title --------------------------------------------------------------------------------

    [Fact]
    public void CommittingTheTitle_RenamesTheItem_WithOneReloadAndOneAnnouncement()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");
        var counts = new Counts(scene);

        panel.Title = "Mycelium Knight (elite)";
        panel.CommitTitle();

        Assert.Equal("Mycelium Knight (elite)", scene.Stored(panel.ItemId).Title);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
        Assert.Same(panel, scene.Detail.ItemPanel);
        Assert.Contains(scene.Tracker.Rows, r => r.Title == "Mycelium Knight (elite)" && r.IsSelected);
    }

    [Fact]
    public void CommittingAnUnchangedTitle_WritesNothing()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");
        var counts = new Counts(scene);

        panel.Title = "Mycelium Knight ";
        panel.CommitTitle();

        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void CommittingABlankTitle_SaysWhy_AndPutsTheStoredTitleBack()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");

        panel.Title = "  ";
        panel.CommitTitle();

        Assert.Equal("An item needs a title.", scene.Shell.Failures.Message);
        Assert.Equal("Mycelium Knight", scene.Stored(panel.ItemId).Title);
        Assert.Equal("Mycelium Knight", panel.Title);
    }

    // ---- status -------------------------------------------------------------------------------

    [Theory]
    [InlineData(ItemStatus.Planned)]
    [InlineData(ItemStatus.Done)]
    [InlineData(ItemStatus.Dropped)]
    public void ClickingAStatus_SetsIt_WithOneReloadAndOneAnnouncement(ItemStatus status)
    {
        var scene = OpenMobs();
        var panel = scene.Open("Spore Crawler");
        var counts = new Counts(scene);

        panel.StatusOptions.Single(o => o.Status == status).SelectCommand.Execute(null);

        Assert.Equal(status, scene.Stored(panel.ItemId).Status);
        Assert.Equal(status, panel.Status);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
        Assert.Equal(
            [status],
            panel.StatusOptions.Where(o => o.IsSelected).Select(o => o.Status));
    }

    [Fact]
    public void ClickingTheStatusItAlreadyHas_WritesNothing()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Spore Crawler");
        var counts = new Counts(scene);

        panel.StatusOptions.Single(o => o.Status == ItemStatus.InProgress).SelectCommand.Execute(null);

        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Theory]
    [InlineData(ItemStatus.Done)]
    [InlineData(ItemStatus.Dropped)]
    public void DoneOrDropped_FromThePanel_NeverChangesALinkedTask(ItemStatus status)
    {
        var scene = OpenMobs();
        var panel = scene.Open("Spore Crawler");
        var linked = scene.Tasks.GetAll().Single(t => t.SectionItemId == panel.ItemId);

        panel.StatusOptions.Single(o => o.Status == status).SelectCommand.Execute(null);

        var after = scene.Tasks.GetById(linked.Id) ?? throw new InvalidOperationException("Task gone.");
        Assert.False(after.IsCompleted);
        Assert.Equal(panel.ItemId, after.SectionItemId);
        Assert.Equal(linked.ModifiedAt, after.ModifiedAt);
        Assert.False(Assert.Single(panel.LinkedTasks).IsCompleted);
    }

    [Fact]
    public void ADroppedItem_ShowsInThePanel_AndCanBeSetBack()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Spore Crawler");
        panel.StatusOptions.Single(o => o.Status == ItemStatus.Dropped).SelectCommand.Execute(null);
        scene.Tracker.ShowDropped = true;

        panel.StatusOptions.Single(o => o.Status == ItemStatus.Planned).SelectCommand.Execute(null);

        Assert.Equal(ItemStatus.Planned, scene.Stored(panel.ItemId).Status);
    }

    // ---- number -------------------------------------------------------------------------------

    [Fact]
    public void CommittingTheNumber_SetsIt_WithOneReloadAndOneAnnouncement()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");
        var counts = new Counts(scene);

        panel.NumberText = "250.5";
        panel.CommitNumber();

        Assert.Equal(250.5, scene.Stored(panel.ItemId).Number);
        Assert.Equal("250.5", panel.NumberText);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void CommittingAnEmptyNumber_ClearsIt()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");

        panel.NumberText = " ";
        panel.CommitNumber();

        Assert.Null(scene.Stored(panel.ItemId).Number);
        Assert.Equal(string.Empty, panel.NumberText);
    }

    [Fact]
    public void CommittingAnUnchangedNumber_WritesNothing()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");
        var counts = new Counts(scene);

        panel.NumberText = "220.0";
        panel.CommitNumber();

        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void CommittingSomethingThatIsNotANumber_SaysWhy_AndPutsTheStoredNumberBack()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");

        panel.NumberText = "lots";
        panel.CommitNumber();

        Assert.Equal("Enter a number.", scene.Shell.Failures.Message);
        Assert.Equal(220, scene.Stored(panel.ItemId).Number);
        Assert.Equal("220", panel.NumberText);
    }

    [Fact]
    public void CommittingNaN_ReachesTheDomainGuard_AndShowsItsMessage()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");

        panel.NumberText = "NaN";
        panel.CommitNumber();

        Assert.Equal("A number must be a finite value.", scene.Shell.Failures.Message);
        Assert.Equal(220, scene.Stored(panel.ItemId).Number);
    }

    // ---- number precision (final review I1) ----------------------------------------------------

    /// <summary>Mycelium Knight's number set to <paramref name="number"/>, then its panel opened.</summary>
    private static (Scene Scene, ItemPanelViewModel Panel) OpenKnightWithNumber(double number)
    {
        var scene = OpenMobs();
        scene.Sections.SetItemNumber(Knight(scene), number);
        scene.Detail.Refresh();
        return (scene, scene.Open("Mycelium Knight"));
    }

    [Theory]
    [InlineData(2.54321)]
    [InlineData(0.0004)]
    public void TheNumberField_ShowsTheStoredNumberInFull_AndTheCloseButtonLeavesItUnchanged(double number)
    {
        var (scene, panel) = OpenKnightWithNumber(number);
        var id = panel.ItemId;
        var counts = new Counts(scene);

        Assert.Equal(number, double.Parse(panel.NumberText, CultureInfo.InvariantCulture));
        panel.CloseCommand.Execute(null);

        Assert.Equal(number, scene.Stored(id).Number);
        Assert.Null(scene.Detail.ItemPanel);
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Theory]
    [InlineData(2.54321)]
    [InlineData(0.0004)]
    public void Escape_LeavesAStoredNumberUnchanged(double number)
    {
        var (scene, panel) = OpenKnightWithNumber(number);
        var id = panel.ItemId;

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Equal(number, scene.Stored(id).Number);
        Assert.Null(scene.Detail.ItemPanel);
    }

    [Fact]
    public void TabbingThroughTheNumberField_LeavesAStoredNumberUnchanged()
    {
        var (scene, panel) = OpenKnightWithNumber(2.54321);

        Assert.True(panel.CommitNumber());

        Assert.Equal(2.54321, scene.Stored(panel.ItemId).Number);
    }

    [Fact]
    public void EditingAPreciseNumber_StillSavesTheNewOne()
    {
        var (scene, panel) = OpenKnightWithNumber(2.54321);
        var id = panel.ItemId;
        panel.NumberText = "2.5";

        panel.CloseCommand.Execute(null);

        Assert.Equal(2.5, scene.Stored(id).Number);
    }

    // ---- spec ---------------------------------------------------------------------------------

    [Fact]
    public void CommittingTheSpec_SetsIt_WithOneReloadAndOneAnnouncement()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");
        var counts = new Counts(scene);

        panel.SpecText = "Slow tank. Shield bash for 30.";
        panel.CommitSpec();

        Assert.Equal("Slow tank. Shield bash for 30.", scene.Stored(panel.ItemId).Spec);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void CommittingAnEmptySpec_ClearsIt_AndAnUnchangedOneWritesNothing()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Spore Crawler");
        var counts = new Counts(scene);

        panel.SpecText = "Slow; bursts into spores when hit.";
        panel.CommitSpec();
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));

        panel.SpecText = "  ";
        panel.CommitSpec();
        Assert.Null(scene.Stored(panel.ItemId).Spec);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    // ---- closing ------------------------------------------------------------------------------

    [Fact]
    public void Close_ClosesThePanel_ClearsTheRowsSelection_AndWritesNothing()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Spore Crawler");
        var counts = new Counts(scene);

        panel.CloseCommand.Execute(null);

        Assert.Null(scene.Detail.ItemPanel);
        Assert.False(scene.Detail.IsItemPanelOpen);
        Assert.All(scene.Tracker.Rows, r => Assert.False(r.IsSelected));
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void Escape_KeepsWhatWasTyped_InTitleNumberAndSpec_ThenCloses()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");
        var id = panel.ItemId;
        panel.Title = "Mycelium Warden";
        panel.NumberText = "250";
        panel.SpecText = "Typed, then Escape.";

        scene.Shell.EscapePressedCommand.Execute(null);

        var stored = scene.Stored(id);
        Assert.Equal(("Mycelium Warden", 250, "Typed, then Escape."), (stored.Title, stored.Number, stored.Spec));
        Assert.Null(scene.Detail.ItemPanel);
    }

    [Fact]
    public void TheCloseButton_WithAPendingTitleEdit_SavesItThenCloses()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");
        var id = panel.ItemId;
        panel.Title = "Mycelium Warden";

        panel.CloseCommand.Execute(null);

        Assert.Equal("Mycelium Warden", scene.Stored(id).Title);
        Assert.Null(scene.Detail.ItemPanel);
    }

    [Fact]
    public void Escape_WithNothingPending_SavesNothing_ThenCloses()
    {
        var scene = OpenMobs();
        scene.Open("Spore Crawler");
        var counts = new Counts(scene);

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Null(scene.Detail.ItemPanel);
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void Escape_WithATitleAndASpecPending_SavesEachWithItsOwnReloadAndAnnouncement()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");
        var counts = new Counts(scene);
        panel.Title = "Mycelium Warden";
        panel.SpecText = "Slow tank.";

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Equal((2, 2), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void Escape_WhenACommitFails_KeepsThePanelOpen_WithTheNotice()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");
        panel.NumberText = "abc";

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Same(panel, scene.Detail.ItemPanel);
        Assert.Equal("Enter a number.", scene.Shell.Failures.Message);
        Assert.Equal(220, scene.Stored(panel.ItemId).Number);
    }

    [Fact]
    public void Escape_ClosesThePanel_AndTheProjectPageStays()
    {
        var scene = OpenMobs();
        scene.Open("Spore Crawler");

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Null(scene.Detail.ItemPanel);
        Assert.NotNull(scene.Detail.Tracker);
        Assert.True(scene.Shell.Projects.IsDetailVisible);
    }

    [Fact]
    public void ChoosingAnotherRailEntry_ClosesThePanel()
    {
        var scene = OpenMobs();
        scene.Open("Spore Crawler");

        scene.Select("Areas");
        Assert.Null(scene.Detail.ItemPanel);

        scene.Select("Mobs");
        scene.Open("Spore Crawler");
        scene.Select("Board");
        Assert.Null(scene.Detail.ItemPanel);
    }

    [Fact]
    public void EditingAnItemDeletedElsewhere_SaysSo_AndThePanelCloses()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Puffcap");
        scene.Sections.DeleteItem(panel.ItemId);

        panel.Title = "Puffball";
        panel.CommitTitle();

        Assert.Equal("That item no longer exists.", scene.Shell.Failures.Message);
        Assert.Null(scene.Detail.ItemPanel);
        Assert.DoesNotContain(scene.Tracker.Rows, r => r.Title == "Puffcap");
    }

    [Fact]
    public void AWriteElsewhere_ReloadsThePanel()
    {
        var scene = OpenMobs();
        var panel = scene.Open("Mycelium Knight");

        scene.Tracker.Rows.Single(r => r.Title == "Mycelium Knight").CycleStatusCommand.Execute(null);

        Assert.Equal(ItemStatus.InProgress, panel.Status);
        Assert.Same(panel, scene.Detail.ItemPanel);
    }

    // ---- ATTACHED and Attach card (Slice D) ----------------------------------------------------

    /// <summary>A File on Overgrome's Board, "Concept art", holding two notes.</summary>
    private static (BeBoosted.Domain.Projects.Resource Concept, BeBoosted.Domain.Projects.Resource Moveset) AddOvergromeCards(Scene scene)
    {
        var projects = TestShell.ProjectServiceOf(scene.Shell);
        var art = projects.CreateFile(scene.Seeded.Overgrome.Id, "Concept art", null);
        return (projects.AddNote(art.Id, "Knight concept v3", "Shield up."), projects.AddNote(art.Id, "Knight moveset", "Bash, parry."));
    }

    private static SectionItemId Knight(Scene scene) => scene.Tracker.Rows.Single(r => r.Title == "Mycelium Knight").Id;

    [Fact]
    public void AnItemWithNoCards_HasNoneAttached_AndAttachCardOffersOnlyThisProjectsBoardCards()
    {
        var scene = OpenMobs();
        AddOvergromeCards(scene);

        var panel = scene.Open("Mycelium Knight");

        Assert.Empty(panel.Attached);
        Assert.False(panel.HasAttached);
        Assert.True(panel.CanAttach);
        Assert.Equal(["Knight concept v3", "Knight moveset"], panel.AttachChoices.Select(c => c.Title).Order());
        Assert.All(panel.AttachChoices, c => Assert.Equal("NOTE", c.KindLabel));
        Assert.Equal("Attach Knight moveset", panel.AttachChoices.Single(c => c.Title == "Knight moveset").AttachName);
    }

    [Fact]
    public void AttachingACard_ShowsItAttached_CountsItInTheCardsColumn_AndOffersItNoMore_WithOneReloadAndOneAnnouncement()
    {
        var scene = OpenMobs();
        AddOvergromeCards(scene);
        var panel = scene.Open("Mycelium Knight");
        var counts = new Counts(scene);

        panel.AttachChoices.Single(c => c.Title == "Knight moveset").ChooseCommand.Execute(null);

        Assert.Equal(["Knight moveset"], scene.Panel.Attached.Select(c => c.Title));
        Assert.Equal(["NOTE"], scene.Panel.Attached.Select(c => c.KindLabel));
        Assert.True(scene.Panel.HasAttached);
        Assert.Equal(["Knight concept v3"], scene.Panel.AttachChoices.Select(c => c.Title));
        Assert.Equal("1", scene.Tracker.Rows.Single(r => r.Title == "Mycelium Knight").CardsText);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void OnceEveryCardIsAttached_AttachCardHasNothingToOffer()
    {
        var scene = OpenMobs();
        var (concept, _) = AddOvergromeCards(scene);
        scene.Sections.AttachCard(Knight(scene), concept.Id);
        var panel = scene.Open("Mycelium Knight");

        panel.AttachChoices.Single().ChooseCommand.Execute(null);

        Assert.Empty(scene.Panel.AttachChoices);
        Assert.False(scene.Panel.CanAttach);
        Assert.Equal(2, scene.Panel.Attached.Count);
    }

    [Fact]
    public void DetachingACard_TakesItOffTheItem_LeavesItOnTheBoard_AndOffersItAgain_WithOneReloadAndOneAnnouncement()
    {
        var scene = OpenMobs();
        var (concept, moveset) = AddOvergromeCards(scene);
        scene.Sections.AttachCard(Knight(scene), concept.Id);
        scene.Sections.AttachCard(Knight(scene), moveset.Id);
        var panel = scene.Open("Mycelium Knight");
        var counts = new Counts(scene);
        var attached = panel.Attached.Single(c => c.Title == "Knight concept v3");
        Assert.Equal(["Knight concept v3", "Knight moveset"], panel.Attached.Select(c => c.Title));
        Assert.Equal("Detach Knight concept v3", attached.DetachName);

        attached.ChooseCommand.Execute(null);

        Assert.Equal(["Knight moveset"], scene.Panel.Attached.Select(c => c.Title));
        Assert.Equal(["Knight concept v3"], scene.Panel.AttachChoices.Select(c => c.Title));
        Assert.Contains(
            TestShell.ProjectServiceOf(scene.Shell).GetResources(concept.FileId), r => r.Id == concept.Id);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void AttachingACardDeletedElsewhere_SaysSo_AndAttachesNothing()
    {
        var scene = OpenMobs();
        var (_, moveset) = AddOvergromeCards(scene);
        var panel = scene.Open("Mycelium Knight");
        TestShell.ProjectServiceOf(scene.Shell).DeleteResource(moveset.Id);

        panel.AttachChoices.Single(c => c.Title == "Knight moveset").ChooseCommand.Execute(null);

        Assert.Equal("That resource no longer exists.", scene.Shell.Failures.Message);
        Assert.Empty(scene.Sections.GetAttachedCards(Knight(scene)));
    }

    [Fact]
    public void RemovingAnAttachedCardFromTheBoard_LeavesNoDanglingCard_InThePanelOrTheCardsColumn()
    {
        var scene = OpenMobs();
        AddOvergromeCards(scene);
        var panel = scene.Open("Mycelium Knight");
        panel.AttachChoices.Single(c => c.Title == "Knight moveset").ChooseCommand.Execute(null);
        Assert.Equal("1", scene.Tracker.Rows.Single(r => r.Title == "Mycelium Knight").CardsText);

        scene.Detail.Board.Cards.Single(c => c.Title == "Knight moveset").RemoveCommand.Execute(null);
        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Empty(scene.Panel.Attached);
        Assert.DoesNotContain(scene.Panel.AttachChoices, c => c.Title == "Knight moveset");
        Assert.Equal("0", scene.Tracker.Rows.Single(r => r.Title == "Mycelium Knight").CardsText);
    }

    // ---- the Tracker's label (C3 carried) -------------------------------------------------------

    [Fact]
    public void TheNumberLabel_IsCapitalisedTheSameWayInEveryCulture()
    {
        var scene = OpenMobs();
        scene.Sections.SetSectionNumberLabel(scene.Tracker.SectionId, "hits");
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            scene.Detail.Refresh();
            var panel = scene.Open("Mycelium Knight");

            Assert.Equal("HITS", scene.Tracker.NumberHeader);
            Assert.Equal("HITS", panel.NumberLabel);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
