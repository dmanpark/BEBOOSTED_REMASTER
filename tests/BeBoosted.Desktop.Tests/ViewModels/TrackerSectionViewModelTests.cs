using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// The project page's sections (Slice C, Task C3): the rail lists the Board then the project's
/// Trackers; a Tracker shows its items with filter chips, Show dropped, an inline Add item and
/// drag to reorder; clicking the glyph cycles an item's status. + Section, Rename, Edit labels,
/// Delete and dragging in the rail manage the sections. Every write reloads once and announces once.
/// </summary>
public sealed class TrackerSectionViewModelTests
{
    private sealed record Scene(
        ShellViewModel Shell,
        SectionService Sections,
        SeededWorkspace Seeded,
        InMemoryTaskRepository Tasks,
        InMemoryResourceRepository Resources)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");

        public TrackerSectionViewModel Tracker => Detail.Tracker ?? throw new InvalidOperationException("No Tracker.");

        public ProjectRailEntryViewModel Entry(string title) => Detail.RailEntries.Single(e => e.Title == title);

        public void Select(string title) => Detail.SelectedRailEntry = Entry(title);
    }

    /// <summary>The <c>bb seed</c> sample set, opened on Overgrome (Trackers "Areas", and "Mobs" labelled HP).</summary>
    private static Scene Open(string project = "Overgrome")
    {
        var tasks = new InMemoryTaskRepository();
        var resources = new InMemoryResourceRepository();
        var shell = TestShell.Create(tasks: tasks, resources: resources);
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        var target = project == "Overgrome" ? seeded.Overgrome : seeded.PhysicsBridge;
        shell.Projects.OpenProject(target.Id);
        return new Scene(shell, TestShell.SectionServiceOf(shell), seeded, tasks, resources);
    }

    /// <summary>Counts the Tracker's reloads (one Reset of its rows each) and the shell's announcements.</summary>
    private sealed class Counts
    {
        public Counts(Scene scene)
        {
            scene.Tracker.Rows.CollectionChanged += (_, e) =>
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

    private static List<string> Titles(TrackerSectionViewModel tracker) => [.. tracker.Rows.Select(r => r.Title)];

    private static List<string> RailTitles(Scene scene) => [.. scene.Detail.RailEntries.Select(e => e.Title)];

    /// <summary>Every card in the sample set's Files.</summary>
    private static int Cards(Scene scene)
        => new[] { scene.Seeded.Reference, scene.Seeded.Photos, scene.Seeded.LabDrive, scene.Seeded.ClassNotes }
            .Sum(file => scene.Resources.GetForFile(file.Id).Count);

    private static SectionItem Stored(Scene scene, SectionItemId id)
        => scene.Sections.GetItems(scene.Tracker.SectionId).Single(i => i.Id == id);

    // ---- the rail -------------------------------------------------------------------------

    [Fact]
    public void TheRail_ListsTheBoardFirst_ThenTheTrackersInOrder_AndOpensOnTheBoard()
    {
        var scene = Open();

        Assert.Equal(["Board", "Areas", "Mobs"], RailTitles(scene));
        Assert.True(scene.Detail.RailEntries[0].IsBoard);
        Assert.All(scene.Detail.RailEntries.Skip(1), e => Assert.True(e.IsTracker));
        Assert.Same(scene.Detail.RailEntries[0], scene.Detail.SelectedRailEntry);
        Assert.True(scene.Detail.IsBoardSelected);
        Assert.Null(scene.Detail.Tracker);
    }

    [Fact]
    public void SelectingATracker_ShowsItsItems_UnderTheSectionsLabel_WithLastWorked_AndNoCards()
    {
        var scene = Open();

        scene.Select("Mobs");

        Assert.False(scene.Detail.IsBoardSelected);
        Assert.True(scene.Detail.IsTrackerSelected);
        var tracker = scene.Tracker;
        Assert.Equal("Mobs", tracker.Title);
        Assert.Equal("TRACKER", tracker.KindLabel);
        Assert.Equal("HP", tracker.NumberHeader);
        Assert.Equal(["Spore Crawler", "Mycelium Knight", "Puffcap"], Titles(tracker));

        var crawler = tracker.Rows[0];
        Assert.Equal(ItemStatus.InProgress, crawler.Status);
        Assert.Equal("40", crawler.NumberText);
        // Sketch the Spore Crawler's latest Done session was two days before the seed's today (Aug 11).
        Assert.Equal("AUG 9", crawler.LastWorkedText);
        Assert.Equal("0", crawler.CardsText);

        var knight = tracker.Rows[1];
        Assert.Equal(ItemStatus.Planned, knight.Status);
        Assert.Equal("220", knight.NumberText);
        Assert.Equal("NOT YET", knight.LastWorkedText);
        Assert.Equal(ItemStatus.Done, tracker.Rows[2].Status);
    }

    [Fact]
    public void TheCardsColumn_CountsEachItemsAttachedCards()
    {
        var scene = Open("Physics Bridge");
        var materials = scene.Sections.GetItems(scene.Seeded.Materials.Id);
        var balsa = materials.Single(i => i.Title == "Balsa strips");
        var glue = materials.Single(i => i.Title == "Wood glue");
        var reference = TestShell.ProjectServiceOf(scene.Shell).GetResources(scene.Seeded.Reference.Id);
        scene.Sections.AttachCard(balsa.Id, reference.Single(r => r.Title == "Balsa supplier").Id);
        scene.Sections.AttachCard(balsa.Id, reference.Single(r => r.Title == "Spec sheet v2").Id);
        scene.Sections.AttachCard(glue.Id, reference.Single(r => r.Title == "Glue cure times").Id);

        scene.Select("Materials");

        Assert.Equal(
            [("Balsa strips", "2"), ("Wood glue", "1"), ("Gusset plates", "0"), ("Pins", "0")],
            scene.Tracker.Rows.Select(r => (r.Title, r.CardsText)));
    }

    [Fact]
    public void ATrackerWithNoLabel_HeadsItsNumberColumnWithNothing()
    {
        var scene = Open();

        scene.Select("Areas");

        Assert.Equal(string.Empty, scene.Tracker.NumberHeader);
        Assert.All(scene.Tracker.Rows, r => Assert.Equal(string.Empty, r.NumberText));
    }

    [Fact]
    public void SelectingTheBoardAgain_ClearsTheTracker()
    {
        var scene = Open();
        scene.Select("Mobs");

        scene.Select("Board");

        Assert.True(scene.Detail.IsBoardSelected);
        Assert.Null(scene.Detail.Tracker);
    }

    // ---- filters --------------------------------------------------------------------------

    [Fact]
    public void TheChips_AreAllPlannedInProgressAndDone_AndEachShowsOnlyItsStatus()
    {
        var scene = Open();
        scene.Select("Mobs");
        var tracker = scene.Tracker;

        Assert.Equal(["All", "Planned", "In progress", "Done"], tracker.Chips.Select(c => c.Label));
        Assert.True(tracker.Chips[0].IsSelected);

        tracker.Chips[1].SelectCommand.Execute(null);
        Assert.Equal(["Mycelium Knight"], Titles(tracker));
        Assert.True(tracker.Chips[1].IsSelected);
        Assert.False(tracker.Chips[0].IsSelected);

        tracker.Chips[2].SelectCommand.Execute(null);
        Assert.Equal(["Spore Crawler"], Titles(tracker));

        tracker.Chips[3].SelectCommand.Execute(null);
        Assert.Equal(["Puffcap"], Titles(tracker));

        tracker.Chips[0].SelectCommand.Execute(null);
        Assert.Equal(["Spore Crawler", "Mycelium Knight", "Puffcap"], Titles(tracker));
    }

    [Fact]
    public void DroppedItems_HideUntilShowDropped_AndThenShowBesideTheChosenChip()
    {
        var scene = Open();
        scene.Select("Mobs");
        var knight = scene.Tracker.Rows.Single(r => r.Title == "Mycelium Knight");
        scene.Sections.SetItemStatus(knight.Id, ItemStatus.Dropped);
        scene.Detail.Refresh();
        var tracker = scene.Tracker;

        Assert.Equal(["Spore Crawler", "Puffcap"], Titles(tracker));

        tracker.ToggleDroppedCommand.Execute(null);
        Assert.True(tracker.ShowDropped);
        Assert.Equal(["Spore Crawler", "Mycelium Knight", "Puffcap"], Titles(tracker));
        Assert.True(tracker.Rows[1].IsDropped);

        tracker.Chips[3].SelectCommand.Execute(null);
        Assert.Equal(["Mycelium Knight", "Puffcap"], Titles(tracker));

        tracker.ToggleDroppedCommand.Execute(null);
        Assert.Equal(["Puffcap"], Titles(tracker));
    }

    [Fact]
    public void TheFilterAndShowDropped_SurviveTheReloadAfterAWrite()
    {
        var scene = Open();
        scene.Select("Mobs");
        var tracker = scene.Tracker;
        tracker.Chips[2].SelectCommand.Execute(null);

        tracker.Rows.Single().CycleStatusCommand.Execute(null);

        Assert.Same(tracker, scene.Detail.Tracker);
        Assert.Equal(TrackerFilter.InProgress, tracker.Filter);
        Assert.Empty(tracker.Rows);
    }

    // ---- add ------------------------------------------------------------------------------

    [Fact]
    public void AddItem_AppendsAPlannedItem_ClearsTheRow_WithOneReloadAndOneAnnouncement()
    {
        var scene = Open();
        scene.Select("Mobs");
        var counts = new Counts(scene);
        scene.Tracker.NewItemTitle = "Lantern Moth";

        Assert.True(scene.Tracker.TryAddItem());

        Assert.Equal(["Spore Crawler", "Mycelium Knight", "Puffcap", "Lantern Moth"], Titles(scene.Tracker));
        Assert.Equal(ItemStatus.Planned, scene.Tracker.Rows[3].Status);
        Assert.Equal(string.Empty, scene.Tracker.NewItemTitle);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void AddItem_WithABlankTitle_SaysWhy_AndKeepsTheText()
    {
        var scene = Open();
        scene.Select("Mobs");
        scene.Tracker.NewItemTitle = "   ";

        Assert.False(scene.Tracker.TryAddItem());

        Assert.Equal("An item needs a title.", scene.Shell.Failures.Message);
        Assert.Equal("   ", scene.Tracker.NewItemTitle);
        Assert.Equal(3, scene.Sections.GetItems(scene.Tracker.SectionId).Count);
    }

    // ---- status ---------------------------------------------------------------------------

    [Fact]
    public void ClickingTheGlyph_CyclesPlannedInProgressDone_AndBackToPlanned_EachWithOneReload()
    {
        var scene = Open();
        scene.Select("Mobs");
        var counts = new Counts(scene);
        var id = scene.Tracker.Rows.Single(r => r.Title == "Mycelium Knight").Id;

        scene.Tracker.FindRow(id)!.CycleStatusCommand.Execute(null);
        Assert.Equal(ItemStatus.InProgress, Stored(scene, id).Status);
        Assert.Equal(ItemStatus.InProgress, scene.Tracker.FindRow(id)!.Status);
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));

        scene.Tracker.FindRow(id)!.CycleStatusCommand.Execute(null);
        Assert.Equal(ItemStatus.Done, Stored(scene, id).Status);
        Assert.Equal((2, 2), (counts.Reloads, counts.Announcements));

        scene.Tracker.FindRow(id)!.CycleStatusCommand.Execute(null);
        Assert.Equal(ItemStatus.Planned, Stored(scene, id).Status);
        Assert.Equal((3, 3), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void ADroppedItemsGlyph_DoesNotCycle_AndWritesNothing()
    {
        var scene = Open();
        scene.Select("Mobs");
        var id = scene.Tracker.Rows.Single(r => r.Title == "Puffcap").Id;
        scene.Sections.SetItemStatus(id, ItemStatus.Dropped);
        scene.Detail.Refresh();
        scene.Tracker.ToggleDroppedCommand.Execute(null);
        var counts = new Counts(scene);
        var row = scene.Tracker.FindRow(id)!;

        Assert.False(row.CanCycle);
        row.CycleStatusCommand.Execute(null);

        Assert.Equal(ItemStatus.Dropped, Stored(scene, id).Status);
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void CyclingAnItemDeletedElsewhere_SaysSo_AndTheRowGoes()
    {
        var scene = Open();
        scene.Select("Mobs");
        var row = scene.Tracker.Rows.Single(r => r.Title == "Puffcap");
        scene.Sections.DeleteItem(row.Id);

        row.CycleStatusCommand.Execute(null);

        Assert.Equal("That item no longer exists.", scene.Shell.Failures.Message);
        Assert.Equal(["Spore Crawler", "Mycelium Knight"], Titles(scene.Tracker));
    }

    [Theory]
    [InlineData(ItemStatus.Planned, ItemStatus.InProgress)]
    [InlineData(ItemStatus.InProgress, ItemStatus.Done)]
    [InlineData(ItemStatus.Done, ItemStatus.Planned)]
    public void NextStatus_Cycles(ItemStatus from, ItemStatus to)
        => Assert.Equal(to, TrackerSectionViewModel.NextStatus(from));

    // ---- reorder --------------------------------------------------------------------------

    [Fact]
    public void DroppingAnItemOnAnother_TakesItsPlace_WithOneReloadAndOneAnnouncement()
    {
        var scene = Open();
        scene.Select("Mobs");
        var counts = new Counts(scene);
        var tracker = scene.Tracker;

        Assert.True(tracker.CanMoveItem(tracker.Rows[2], tracker.Rows[0]));
        Assert.True(tracker.MoveItem(tracker.Rows[2], tracker.Rows[0]));

        Assert.Equal(["Puffcap", "Spore Crawler", "Mycelium Knight"], Titles(tracker));
        Assert.Equal(
            ["Puffcap", "Spore Crawler", "Mycelium Knight"],
            scene.Sections.GetItems(tracker.SectionId).Select(i => i.Title));
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));

        // Downward: the item goes after the row it was dropped on.
        Assert.True(tracker.MoveItem(tracker.Rows[0], tracker.Rows[1]));
        Assert.Equal(["Spore Crawler", "Puffcap", "Mycelium Knight"], Titles(tracker));
    }

    [Fact]
    public void DroppingAnItemOnItself_WritesNothing()
    {
        var scene = Open();
        scene.Select("Mobs");
        var counts = new Counts(scene);
        var row = scene.Tracker.Rows[1];

        Assert.False(scene.Tracker.CanMoveItem(row, row));
        Assert.False(scene.Tracker.MoveItem(row, row));
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void Reordering_UnderAChip_KeepsTheHiddenItemsInTheirPlaces()
    {
        var scene = Open();
        scene.Select("Mobs");
        var tracker = scene.Tracker;
        scene.Sections.CreateItem(tracker.SectionId, "Lantern Moth");
        scene.Detail.Refresh();
        tracker.Chips[1].SelectCommand.Execute(null);
        Assert.Equal(["Mycelium Knight", "Lantern Moth"], Titles(tracker));

        Assert.True(tracker.MoveItem(tracker.Rows[1], tracker.Rows[0]));

        Assert.Equal(
            ["Spore Crawler", "Lantern Moth", "Mycelium Knight", "Puffcap"],
            scene.Sections.GetItems(tracker.SectionId).Select(i => i.Title));
        Assert.Equal(["Lantern Moth", "Mycelium Knight"], Titles(tracker));
    }

    // ---- the item panel's hook (C4) ---------------------------------------------------------

    [Fact]
    public void ClickingAnItemsName_RaisesItemSelected_AndWritesNothing()
    {
        var scene = Open();
        scene.Select("Mobs");
        var counts = new Counts(scene);
        SectionItemId? selected = null;
        scene.Tracker.ItemSelected += id => selected = id;
        var row = scene.Tracker.Rows[1];

        row.OpenCommand.Execute(null);

        Assert.Equal(row.Id, selected);
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    // ---- + Section --------------------------------------------------------------------------

    [Fact]
    public void NewSection_CreatesATrackerAtTheEndOfTheRail_SelectsIt_AndAnnouncesOnce()
    {
        var scene = Open();
        var announcements = 0;
        scene.Shell.Calendar.DataChanged += () => announcements++;
        scene.Detail.BeginNewSection();
        scene.Detail.NewSectionName = "Weapons";
        scene.Detail.NewSectionLabel = "Dmg";

        Assert.True(scene.Detail.TryCreateSection());

        Assert.Equal(["Board", "Areas", "Mobs", "Weapons"], RailTitles(scene));
        Assert.Same(scene.Entry("Weapons"), scene.Detail.SelectedRailEntry);
        Assert.Equal("Weapons", scene.Tracker.Title);
        Assert.Equal("DMG", scene.Tracker.NumberHeader);
        Assert.Empty(scene.Tracker.Rows);
        var stored = scene.Sections.GetSections(scene.Seeded.Overgrome.Id)[^1];
        Assert.Equal((SectionKind.Tracker, "Weapons", "Dmg"), (stored.Kind, stored.Title, stored.NumberLabel));
        Assert.Equal(1, announcements);
        Assert.Equal(string.Empty, scene.Detail.NewSectionName);
        Assert.Equal(string.Empty, scene.Detail.NewSectionLabel);
    }

    [Fact]
    public void NewSection_WithABlankName_SaysWhy_AndKeepsWhatWasTyped()
    {
        var scene = Open();
        scene.Detail.BeginNewSection();
        scene.Detail.NewSectionName = " ";
        scene.Detail.NewSectionLabel = "Dmg";

        Assert.False(scene.Detail.TryCreateSection());

        Assert.Equal("A section needs a name.", scene.Shell.Failures.Message);
        Assert.Equal(["Board", "Areas", "Mobs"], RailTitles(scene));
        Assert.Equal("Dmg", scene.Detail.NewSectionLabel);
    }

    [Fact]
    public void BeginNewSection_OpensClean()
    {
        var scene = Open();
        scene.Detail.NewSectionName = "half typed";
        scene.Detail.NewSectionLabel = "x";

        scene.Detail.BeginNewSection();

        Assert.Equal((string.Empty, string.Empty), (scene.Detail.NewSectionName, scene.Detail.NewSectionLabel));
    }

    // ---- Rename, Edit labels ------------------------------------------------------------------

    [Fact]
    public void Rename_RenamesTheSection_InTheRailAndTheHeader_KeepingTheSelection()
    {
        var scene = Open();
        scene.Select("Mobs");
        var entry = scene.Entry("Mobs");
        var announcements = 0;
        scene.Shell.Calendar.DataChanged += () => announcements++;

        entry.BeginRename();
        Assert.Equal("Mobs", entry.RenameTitle);
        entry.RenameTitle = "Creatures";
        Assert.True(entry.TryCommitRename());

        Assert.Equal(["Board", "Areas", "Creatures"], RailTitles(scene));
        Assert.Same(entry, scene.Detail.SelectedRailEntry);
        Assert.Equal("Creatures", scene.Tracker.Title);
        Assert.Equal(1, announcements);
    }

    [Fact]
    public void Rename_ToBlank_SaysWhy_AndChangesNothing()
    {
        var scene = Open();
        var entry = scene.Entry("Mobs");
        entry.BeginRename();
        entry.RenameTitle = "";

        Assert.False(entry.TryCommitRename());

        Assert.Equal("A section needs a name.", scene.Shell.Failures.Message);
        Assert.Equal("Mobs", scene.Entry("Mobs").Title);
    }

    [Fact]
    public void EditLabels_ChangesTheNumberColumnsHeading()
    {
        var scene = Open();
        scene.Select("Mobs");
        var entry = scene.Entry("Mobs");

        entry.BeginEditLabels();
        Assert.Equal("HP", entry.LabelText);
        entry.LabelText = "Health";
        Assert.True(entry.TryCommitLabels());

        Assert.Equal("HEALTH", scene.Tracker.NumberHeader);
        Assert.Equal("Health", scene.Sections.GetSections(scene.Seeded.Overgrome.Id).Single(s => s.Title == "Mobs").NumberLabel);

        entry.BeginEditLabels();
        entry.LabelText = " ";
        Assert.True(entry.TryCommitLabels());
        Assert.Equal(string.Empty, scene.Tracker.NumberHeader);
    }

    // ---- Delete -----------------------------------------------------------------------------

    [Theory]
    [InlineData(3, "Delete 'Mobs'? Its 3 items go with it. Tasks linked to them stay, unlinked. Board cards stay.")]
    [InlineData(1, "Delete 'Mobs'? Its 1 item goes with it. Tasks linked to it stay, unlinked. Board cards stay.")]
    [InlineData(0, "Delete 'Mobs'? It's empty, so nothing else goes with it.")]
    public void DeleteSectionText_IsTheOwnersWording_ForSeveralOneAndNoItems(int items, string expected)
        => Assert.Equal(expected, ProjectDetailViewModel.DeleteSectionText("Mobs", items));

    [Fact]
    public void Delete_OfASectionWithOneItem_AsksInTheSingular()
    {
        var scene = Open();
        var mobs = scene.Entry("Mobs");
        foreach (var item in scene.Sections.GetItems(mobs.SectionId!.Value).Skip(1))
        {
            scene.Sections.DeleteItem(item.Id);
        }

        mobs.RequestDeleteCommand.Execute(null);

        Assert.Equal(
            "Delete 'Mobs'? Its 1 item goes with it. Tasks linked to it stay, unlinked. Board cards stay.",
            scene.Detail.Confirmation?.Message);
        Assert.Equal("Delete section", scene.Detail.Confirmation?.ConfirmLabel);
    }

    [Fact]
    public void Delete_OfAnEmptySection_SaysNothingElseGoes()
    {
        var scene = Open();
        scene.Detail.BeginNewSection();
        scene.Detail.NewSectionName = "Weapons";
        Assert.True(scene.Detail.TryCreateSection());

        scene.Entry("Weapons").RequestDeleteCommand.Execute(null);

        Assert.Equal("Delete 'Weapons'? It's empty, so nothing else goes with it.", scene.Detail.Confirmation?.Message);
        Assert.Equal("Delete section", scene.Detail.Confirmation?.ConfirmLabel);
    }

    [Fact]
    public void Delete_AsksFirst_AndKeepChangesNothing()
    {
        var scene = Open();
        scene.Entry("Mobs").RequestDeleteCommand.Execute(null);

        Assert.Equal(
            "Delete 'Mobs'? Its 3 items go with it. Tasks linked to them stay, unlinked. Board cards stay.",
            scene.Detail.Confirmation?.Message);
        Assert.Equal("Delete section", scene.Detail.Confirmation?.ConfirmLabel);

        scene.Detail.KeepPromptCommand.Execute(null);

        Assert.Null(scene.Detail.Confirmation);
        Assert.Equal(["Board", "Areas", "Mobs"], RailTitles(scene));
    }

    [Fact]
    public void Delete_OnConfirm_DeletesTheSectionAndItsItems_UnlinksTasks_KeepsCards_AndFallsBackToTheBoard()
    {
        var scene = Open();
        scene.Select("Mobs");
        var mobs = scene.Tracker.SectionId;
        var linked = scene.Tasks.GetAll().Single(t => t.Title == "Sketch the Spore Crawler");
        Assert.NotNull(linked.SectionItemId);
        var cards = Cards(scene);
        var announcements = 0;
        scene.Shell.Calendar.DataChanged += () => announcements++;

        scene.Entry("Mobs").RequestDeleteCommand.Execute(null);
        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal(["Board", "Areas"], RailTitles(scene));
        Assert.True(scene.Detail.IsBoardSelected);
        Assert.Null(scene.Detail.Tracker);
        Assert.Empty(scene.Sections.GetItems(mobs));
        var task = scene.Tasks.GetById(linked.Id);
        Assert.NotNull(task);
        Assert.Null(task.SectionItemId);
        Assert.Equal(cards, Cards(scene));
        Assert.Equal(1, announcements);
    }

    [Fact]
    public void Delete_OfASectionDeletedElsewhere_SaysSo_AndTheRailDropsIt()
    {
        var scene = Open();
        var entry = scene.Entry("Mobs");
        entry.RequestDeleteCommand.Execute(null);
        scene.Sections.DeleteSection(entry.SectionId!.Value);

        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal("That section no longer exists.", scene.Shell.Failures.Message);
        Assert.Equal(["Board", "Areas"], RailTitles(scene));
    }

    // ---- deleting an item (F4) ---------------------------------------------------------------

    [Fact]
    public void DeletingAnItem_AsksInTheCopysWords_AndKeepChangesNothing()
    {
        var scene = Open();
        scene.Select("Mobs");
        var counts = new Counts(scene);

        scene.Tracker.Rows[1].RequestDeleteCommand.Execute(null);

        var prompt = scene.Detail.Confirmation;
        Assert.NotNull(prompt);
        Assert.Equal(
            "Delete 'Mycelium Knight'? Tasks linked to it stay, unlinked. Attached cards stay on the Board.",
            prompt.Message);
        Assert.Equal(("Delete", "Keep"), (prompt.ConfirmLabel, prompt.KeepLabel));

        scene.Detail.KeepPromptCommand.Execute(null);

        Assert.Null(scene.Detail.Confirmation);
        Assert.Equal(["Spore Crawler", "Mycelium Knight", "Puffcap"], Titles(scene.Tracker));
        Assert.Equal(3, scene.Sections.GetItems(scene.Tracker.SectionId).Count);
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void DeletingAnItem_OnConfirm_RemovesIt_KeepsItsTaskUnlinked_AndItsCards_ReloadingAndAnnouncingOnce()
    {
        var scene = Open();
        scene.Select("Mobs");
        var linked = scene.Tasks.GetAll().Single(t => t.Title == "Sketch the Spore Crawler");
        var crawler = scene.Tracker.Rows[0];
        Assert.Equal(crawler.Id, linked.SectionItemId);
        var cards = Cards(scene);
        var counts = new Counts(scene);

        crawler.RequestDeleteCommand.Execute(null);
        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal(["Mycelium Knight", "Puffcap"], Titles(scene.Tracker));
        Assert.Equal(["Mycelium Knight", "Puffcap"], scene.Sections.GetItems(scene.Tracker.SectionId).Select(i => i.Title));
        var task = scene.Tasks.GetById(linked.Id);
        Assert.NotNull(task);
        Assert.Null(task.SectionItemId);
        Assert.Equal(cards, Cards(scene));
        Assert.Equal((1, 1), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void DeletingTheItemWhosePanelIsOpen_ClosesThePanel()
    {
        var scene = Open();
        scene.Select("Mobs");
        var knight = scene.Tracker.Rows[1];
        knight.OpenCommand.Execute(null);
        Assert.NotNull(scene.Detail.ItemPanel);

        knight.RequestDeleteCommand.Execute(null);
        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Null(scene.Detail.ItemPanel);
        Assert.All(scene.Tracker.Rows, row => Assert.False(row.IsSelected));
    }

    [Fact]
    public void ShellEscape_OnAnItemsDeleteCard_WithItsPanelOpen_ClosesOnlyTheCard()
    {
        var scene = Open();
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        scene.Select("Mobs");
        var knight = scene.Tracker.Rows[1];
        knight.OpenCommand.Execute(null);
        var panel = scene.Detail.ItemPanel;
        Assert.NotNull(panel);
        var counts = new Counts(scene);
        knight.RequestDeleteCommand.Execute(null);
        Assert.NotNull(scene.Detail.Confirmation);

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Null(scene.Detail.Confirmation);
        Assert.Same(panel, scene.Detail.ItemPanel);
        Assert.True(scene.Detail.IsItemPanelOpen);
        Assert.Equal(["Spore Crawler", "Mycelium Knight", "Puffcap"], Titles(scene.Tracker));
        Assert.Equal(3, scene.Sections.GetItems(scene.Tracker.SectionId).Count);
        Assert.Equal((0, 0), (counts.Reloads, counts.Announcements));
    }

    [Fact]
    public void DeletingAnItemDeletedElsewhere_SaysSoInTheDomainsWords()
    {
        var scene = Open();
        scene.Select("Mobs");
        var knight = scene.Tracker.Rows[1];
        knight.RequestDeleteCommand.Execute(null);
        scene.Sections.DeleteItem(knight.Id);

        scene.Detail.ConfirmPromptCommand.Execute(null);

        Assert.Equal("That item no longer exists.", scene.Shell.Failures.Message);
        Assert.Equal(["Spore Crawler", "Puffcap"], Titles(scene.Tracker));
    }

    // ---- reorder in the rail ----------------------------------------------------------------

    [Fact]
    public void DroppingASectionOnAnother_TakesItsPlace_TheBoardStaysFirst_AndTheSelectionStays()
    {
        var scene = Open();
        scene.Select("Mobs");
        var mobs = scene.Entry("Mobs");
        var announcements = 0;
        scene.Shell.Calendar.DataChanged += () => announcements++;

        Assert.True(scene.Detail.CanMoveSection(mobs, scene.Entry("Areas")));
        Assert.True(scene.Detail.MoveSection(mobs, scene.Entry("Areas")));

        Assert.Equal(["Board", "Mobs", "Areas"], RailTitles(scene));
        Assert.Equal(["Mobs", "Areas"], scene.Sections.GetSections(scene.Seeded.Overgrome.Id).Select(s => s.Title));
        Assert.Same(mobs, scene.Detail.SelectedRailEntry);
        Assert.Equal(1, announcements);
    }

    [Fact]
    public void TheBoard_NeitherMovesNorTakesADrop_AndASectionOnItselfWritesNothing()
    {
        var scene = Open();
        var board = scene.Detail.RailEntries[0];
        var mobs = scene.Entry("Mobs");
        var announcements = 0;
        scene.Shell.Calendar.DataChanged += () => announcements++;

        Assert.False(scene.Detail.CanMoveSection(board, mobs));
        Assert.False(scene.Detail.CanMoveSection(mobs, board));
        Assert.False(scene.Detail.CanMoveSection(mobs, mobs));
        Assert.False(scene.Detail.MoveSection(mobs, board));
        Assert.False(scene.Detail.MoveSection(board, mobs));
        Assert.Equal(["Board", "Areas", "Mobs"], RailTitles(scene));
        Assert.Equal(0, announcements);
    }

    // ---- refresh ------------------------------------------------------------------------------

    [Fact]
    public void ASelectedSectionDeletedElsewhere_FallsBackToTheBoard_OnTheNextRefresh()
    {
        var scene = Open();
        scene.Select("Mobs");
        scene.Sections.DeleteSection(scene.Tracker.SectionId);

        scene.Detail.Refresh();

        Assert.Equal(["Board", "Areas"], RailTitles(scene));
        Assert.True(scene.Detail.IsBoardSelected);
        Assert.Null(scene.Detail.Tracker);
    }

    [Fact]
    public void OpeningAProject_AlwaysLandsOnTheBoard_EvenAfterATrackerWasShown()
    {
        var scene = Open();
        scene.Select("Mobs");
        scene.Shell.Projects.CloseDetail();

        scene.Shell.Projects.OpenProject(scene.Seeded.Overgrome.Id);

        Assert.True(scene.Detail.IsBoardSelected);
        Assert.Null(scene.Detail.Tracker);
    }
}
