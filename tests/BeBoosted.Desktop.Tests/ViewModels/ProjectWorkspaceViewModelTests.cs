using Avalonia.Media;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// <see cref="ProjectDetailViewModel"/> in its workspace role (Slice A, Task A4): the page is a
/// header, a section rail, a center and a right column. Before sections exist the rail holds
/// only the Board, and opening a project always lands on it.
/// </summary>
public sealed class ProjectWorkspaceViewModelTests
{
    private static (ShellViewModel Shell, ProjectDetailViewModel Detail) OpenProject(string accent = "#5B8DEF")
    {
        var projects = new InMemoryProjectRepository();
        var schoolwork = Project.Create("Schoolwork", accent, DateTimeOffset.Now);
        projects.Add(schoolwork);
        var shell = TestShell.Create(projects: projects);
        shell.Projects.OpenProject(schoolwork.Id);
        return (shell, shell.Projects.Detail ?? throw new InvalidOperationException("no detail opened"));
    }

    [Fact]
    public void TheRailHoldsOnlyTheBoard()
    {
        var (_, detail) = OpenProject();

        var entry = Assert.Single(detail.RailEntries);
        Assert.Equal("Board", entry.Title);
    }

    [Fact]
    public void OpeningAProject_LandsOnTheBoard()
    {
        var (_, detail) = OpenProject();

        Assert.NotNull(detail.SelectedRailEntry);
        Assert.Same(detail.RailEntries[0], detail.SelectedRailEntry);
    }

    [Fact]
    public void ReopeningAProject_LandsOnTheBoardAgain()
    {
        var (shell, first) = OpenProject();
        var id = first.Project.Id;

        shell.Projects.CloseDetailCommand.Execute(null);
        shell.Projects.OpenProject(id);

        var detail = shell.Projects.Detail;
        Assert.NotNull(detail);
        Assert.Equal("Board", detail.SelectedRailEntry?.Title);
    }

    [Fact]
    public void TheAccentBrush_TakesTheProjectsColor()
    {
        var (_, detail) = OpenProject("#C2803F");

        var brush = Assert.IsAssignableFrom<ISolidColorBrush>(detail.AccentBrush);
        Assert.Equal(Color.Parse("#C2803F"), brush.Color);
    }

    [Fact]
    public void Back_ReturnsToTheProjectsIndex()
    {
        var (shell, detail) = OpenProject();

        detail.BackCommand.Execute(null);

        Assert.Null(shell.Projects.Detail);
        Assert.True(shell.Projects.IsListVisible);
    }

    // ---- The completion offer in the right column (Slice C, Task C6) ----

    private sealed record OfferScene(
        ShellViewModel Shell, SectionService Sections, SeededWorkspace Seeded, InMemoryTaskRepository Tasks)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");

        public ProjectTaskRowViewModel Row(string title) => Detail.Tasks.Single(r => r.Title == title);

        public SectionItem Item(string title) => Sections.GetItems(Seeded.Mobs.Id).Single(i => i.Title == title);

        public void Complete(string title) => Row(title).ToggleDoneCommand.Execute(null);
    }

    /// <summary>
    /// The <c>bb seed</c> sample set, on Overgrome's page: "Sketch the Spore Crawler" is the one open
    /// task linked to "Spore Crawler" (In progress); "Draft the opening cutscene" links to nothing.
    /// </summary>
    private static OfferScene OpenOvergrome()
    {
        var tasks = new InMemoryTaskRepository();
        var shell = TestShell.Create(tasks: tasks);
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(seeded.Overgrome.Id);
        return new OfferScene(shell, TestShell.SectionServiceOf(shell), seeded, tasks);
    }

    [Fact]
    public void CompletingTheLastLinkedRow_OffersUnderIt_AndChangesNothingYet()
    {
        var scene = OpenOvergrome();

        scene.Complete("Sketch the Spore Crawler");

        var row = scene.Row("Sketch the Spore Crawler");
        Assert.True(row.IsCompletedRow);
        Assert.True(row.HasOffer);
        Assert.Equal("Mark \"Spore Crawler\" done", row.OfferText);
        Assert.Equal(ItemStatus.InProgress, scene.Item("Spore Crawler").Status);
        Assert.False(scene.Shell.Calendar.IsUndoToastVisible);
        Assert.All(scene.Detail.Tasks.Where(r => r != row), other => Assert.False(other.HasOffer));
    }

    [Fact]
    public void ARowWithNoItem_CompletesSilently()
    {
        var scene = OpenOvergrome();

        scene.Complete("Draft the opening cutscene");

        Assert.True(scene.Row("Draft the opening cutscene").IsCompletedRow);
        Assert.DoesNotContain(scene.Detail.Tasks, r => r.HasOffer);
    }

    [Fact]
    public void AnotherOpenLinkedTask_MeansNoOffer()
    {
        var scene = OpenOvergrome();
        var animate = TestShell.CalendarServiceOf(scene.Shell).CreateTask(new TaskDetailsRequest(
            "Animate the Spore Crawler", scene.Seeded.Overgrome.Id, null, null, scene.Item("Spore Crawler").Id));
        scene.Detail.Refresh();

        scene.Complete("Sketch the Spore Crawler");

        Assert.True(scene.Row("Sketch the Spore Crawler").IsCompletedRow);
        Assert.False(scene.Tasks.GetById(animate.Id)!.IsCompleted);
        Assert.DoesNotContain(scene.Detail.Tasks, r => r.HasOffer);
    }

    [Fact]
    public void TakingTheOffer_MarksTheItemDone_OnceWithOneAnnouncement()
    {
        var scene = OpenOvergrome();
        scene.Complete("Sketch the Spore Crawler");
        var offered = scene.Row("Sketch the Spore Crawler");
        var announcements = 0;
        scene.Shell.Calendar.DataChanged += () => announcements++;

        offered.TakeOfferCommand.Execute(null);

        Assert.Equal(ItemStatus.Done, scene.Item("Spore Crawler").Status);
        Assert.Equal(1, announcements);
        Assert.DoesNotContain(scene.Detail.Tasks, r => r.HasOffer);
        Assert.True(scene.Tasks.GetById(scene.Row("Sketch the Spore Crawler").TaskId)!.IsCompleted);

        // The offer is spent: the old row's button writes nothing more.
        offered.TakeOfferCommand.Execute(null);
        Assert.Equal(1, announcements);
    }

    [Fact]
    public void TakingTheOffer_ForAnItemDeletedMeanwhile_WritesNothing_AndSaysNothing()
    {
        var scene = OpenOvergrome();
        scene.Complete("Sketch the Spore Crawler");
        var offered = scene.Row("Sketch the Spore Crawler");
        scene.Sections.DeleteItem(scene.Item("Spore Crawler").Id);

        offered.TakeOfferCommand.Execute(null);

        Assert.Null(scene.Shell.Failures.Message);
        Assert.DoesNotContain(scene.Detail.Tasks, r => r.HasOffer);
    }

    /// <summary>Fix round 1: taking checks the offer again; an item Dropped elsewhere stays Dropped.</summary>
    [Fact]
    public void TakingTheOffer_AfterTheItemWasDroppedElsewhere_WritesNothing_AndSaysNothing()
    {
        var scene = OpenOvergrome();
        scene.Complete("Sketch the Spore Crawler");
        var offered = scene.Row("Sketch the Spore Crawler");
        scene.Sections.SetItemStatus(scene.Item("Spore Crawler").Id, ItemStatus.Dropped);
        var announcements = 0;
        scene.Shell.Calendar.DataChanged += () => announcements++;

        offered.TakeOfferCommand.Execute(null);

        Assert.Equal(ItemStatus.Dropped, scene.Item("Spore Crawler").Status);
        Assert.Null(scene.Shell.Failures.Message);
        Assert.Equal(0, announcements);
        Assert.DoesNotContain(scene.Detail.Tasks, r => r.HasOffer);
    }

    /// <summary>
    /// Fix round 1: one inline offer at a time. A completion saved in the editor opened from the
    /// page offers under its own row and clears the older row's button.
    /// </summary>
    [Fact]
    public void ANewerOffer_ClearsTheOlderRowsButton()
    {
        var scene = OpenOvergrome();
        TestShell.CalendarServiceOf(scene.Shell).CreateTask(new TaskDetailsRequest(
            "Model the Mycelium Knight", scene.Seeded.Overgrome.Id, null, null, scene.Item("Mycelium Knight").Id));
        scene.Detail.Refresh();
        scene.Complete("Sketch the Spore Crawler");
        Assert.True(scene.Row("Sketch the Spore Crawler").HasOffer);

        scene.Row("Model the Mycelium Knight").EditCommand.Execute(null);
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        editor.IsCompleted = true;
        editor.SaveCommand.Execute(null);

        var offered = Assert.Single(scene.Detail.Tasks, r => r.HasOffer);
        Assert.Equal("Model the Mycelium Knight", offered.Title);
        Assert.Equal("Mark \"Mycelium Knight\" done", offered.OfferText);
    }

    /// <summary>Fix round 1: leaving the Calendar dismisses an offer toast; coming back does not bring it back.</summary>
    [Fact]
    public void LeavingTheCalendar_DismissesTheOfferToast_AndReturningDoesNotRearmIt()
    {
        var scene = OpenOvergrome();
        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);
        scene.Shell.Calendar.ViewKind = CalendarViewKind.Today;
        scene.Shell.Calendar.Reload();
        scene.Shell.Calendar.Daily.UnscheduledRows.Single(r => r.Title == "Sketch the Spore Crawler")
            .ToggleDoneCommand.Execute(null);
        Assert.True(scene.Shell.Calendar.IsUndoToastVisible);
        Assert.NotNull(scene.Shell.Calendar.ToastActionText);

        scene.Shell.NavigateCommand.Execute(AppSection.Projects);

        Assert.False(scene.Shell.Calendar.IsUndoToastVisible);
        Assert.Null(scene.Shell.Calendar.ToastActionText);

        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);

        Assert.False(scene.Shell.Calendar.IsUndoToastVisible);
        Assert.Null(scene.Shell.Calendar.ToastActionText);
        Assert.Equal(ItemStatus.InProgress, scene.Item("Spore Crawler").Status);
    }

    /// <summary>Review M3: the Calendar's toast is never set while another screen shows.</summary>
    [Fact]
    public void TheCalendarsToast_IsNeverSet_WhileAnotherScreenShows()
    {
        var scene = OpenOvergrome();
        var sketch = scene.Tasks.GetAll().Single(t => t.Title == "Sketch the Spore Crawler");
        TestShell.CalendarServiceOf(scene.Shell).CompleteTask(sketch.Id);
        Assert.True(scene.Shell.IsProjectsActive);

        scene.Shell.Calendar.OfferCompletion(sketch.Id);

        Assert.False(scene.Shell.Calendar.IsUndoToastVisible);
        Assert.Null(scene.Shell.Calendar.ToastActionText);
    }

    [Fact]
    public void AnotherRowChanging_WithdrawsTheOffer_AndChangesNothing()
    {
        var scene = OpenOvergrome();
        scene.Complete("Sketch the Spore Crawler");
        Assert.True(scene.Row("Sketch the Spore Crawler").HasOffer);

        scene.Complete("Draft the opening cutscene");

        Assert.DoesNotContain(scene.Detail.Tasks, r => r.HasOffer);
        Assert.Equal(ItemStatus.InProgress, scene.Item("Spore Crawler").Status);
    }

    [Fact]
    public void LeavingThePage_WithdrawsTheOffer_AndChangesNothing()
    {
        var scene = OpenOvergrome();
        scene.Complete("Sketch the Spore Crawler");
        Assert.True(scene.Row("Sketch the Spore Crawler").HasOffer);

        scene.Detail.BackCommand.Execute(null);
        scene.Shell.Projects.OpenProject(scene.Seeded.Overgrome.Id);

        Assert.DoesNotContain(scene.Detail.Tasks, r => r.HasOffer);
        Assert.Equal(ItemStatus.InProgress, scene.Item("Spore Crawler").Status);
    }

    /// <summary>A change elsewhere refreshes the page; the offer stays while it still applies.</summary>
    [Fact]
    public void ARefreshFromElsewhere_KeepsTheOffer_UntilItNoLongerApplies()
    {
        var scene = OpenOvergrome();
        scene.Complete("Sketch the Spore Crawler");

        scene.Shell.Calendar.NotifyTasksMutated();
        Assert.True(scene.Row("Sketch the Spore Crawler").HasOffer);

        // The owner set the item done in its panel: there is nothing left to offer.
        scene.Sections.SetItemStatus(scene.Item("Spore Crawler").Id, ItemStatus.Done);
        scene.Shell.Calendar.NotifyTasksMutated();
        Assert.DoesNotContain(scene.Detail.Tasks, r => r.HasOffer);
    }

    /// <summary>Unticking the completed row reverses it; it is never an offer path.</summary>
    [Fact]
    public void UntickingTheRow_WithdrawsTheOffer_AndOffersNothing()
    {
        var scene = OpenOvergrome();
        scene.Complete("Sketch the Spore Crawler");

        scene.Complete("Sketch the Spore Crawler");

        Assert.False(scene.Row("Sketch the Spore Crawler").IsCompletedRow);
        Assert.DoesNotContain(scene.Detail.Tasks, r => r.HasOffer);
        Assert.Equal(ItemStatus.InProgress, scene.Item("Spore Crawler").Status);
    }

    /// <summary>
    /// The owner's ruling: the offer goes where the completion happened. The task editor opened
    /// from a project row is the project page's, so its Completed box offers under the row, and
    /// the Calendar's toast, which is not on screen, is never set.
    /// </summary>
    [Fact]
    public void TheEditorOpenedFromTheProjectPage_OffersUnderTheRow_AndSetsNoToast()
    {
        var scene = OpenOvergrome();
        scene.Row("Sketch the Spore Crawler").EditCommand.Execute(null);
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        editor.IsCompleted = true;

        editor.SaveCommand.Execute(null);

        var row = scene.Row("Sketch the Spore Crawler");
        Assert.True(row.IsCompletedRow);
        Assert.Equal("Mark \"Spore Crawler\" done", row.OfferText);
        Assert.False(scene.Shell.Calendar.IsUndoToastVisible);
        Assert.Null(scene.Shell.Calendar.ToastActionText);
        Assert.Equal(ItemStatus.InProgress, scene.Item("Spore Crawler").Status);
    }

    /// <summary>
    /// The task editor opened from the Inbox offers nothing anywhere: no toast, though the
    /// Calendar is on screen under the Inbox, and no button on the project page.
    /// </summary>
    [Fact]
    public void TheEditorOpenedFromTheInbox_OffersNothingAnywhere()
    {
        var scene = OpenOvergrome();
        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);
        scene.Shell.Inbox.Reload();
        scene.Shell.Inbox.Tasks.Single(r => r.Title == "Sketch the Spore Crawler").EditCommand.Execute(null);
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        editor.IsCompleted = true;

        editor.SaveCommand.Execute(null);

        Assert.True(scene.Tasks.GetAll().Single(t => t.Title == "Sketch the Spore Crawler").IsCompleted);
        Assert.False(scene.Shell.Calendar.IsUndoToastVisible);
        Assert.Null(scene.Shell.Calendar.ToastActionText);
        Assert.DoesNotContain(scene.Detail.Tasks, r => r.HasOffer);
        Assert.Equal(ItemStatus.InProgress, scene.Item("Spore Crawler").Status);
    }

    /// <summary>Gives "Sketch the Spore Crawler" a deadline so the Horizon lists it; returns its Horizon row.</summary>
    private static HorizonDeadlineViewModel ShowSketchOnTheHorizon(OfferScene scene)
    {
        var sketch = scene.Tasks.GetAll().Single(t => t.Title == "Sketch the Spore Crawler");
        TestShell.CalendarServiceOf(scene.Shell).UpdateTaskDetails(sketch.Id, new TaskDetailsRequest(
            sketch.Title, sketch.ProjectId, TestShell.DesignDate.AddDays(2), sketch.EstimatedDuration, sketch.SectionItemId));
        scene.Shell.Horizon.Reload();
        return scene.Shell.Horizon.FindDeadline(sketch.Id) ?? throw new InvalidOperationException("Not on the Horizon.");
    }

    /// <summary>
    /// The owner's ruling (2026-12-07): the Horizon drawer is on the Calendar screen, so a
    /// completion in the editor opened from it is a Calendar completion and offers on the toast.
    /// </summary>
    [Fact]
    public void TheEditorOpenedFromTheHorizon_OffersOnTheCalendarToast()
    {
        var scene = OpenOvergrome();
        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);
        ShowSketchOnTheHorizon(scene).OpenCommand.Execute(null);
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        editor.IsCompleted = true;

        editor.SaveCommand.Execute(null);

        Assert.True(scene.Tasks.GetAll().Single(t => t.Title == "Sketch the Spore Crawler").IsCompleted);
        Assert.True(scene.Shell.Calendar.IsUndoToastVisible);
        Assert.Equal("Mark \"Spore Crawler\" done", scene.Shell.Calendar.ToastActionText);
        Assert.DoesNotContain(scene.Detail.Tasks, r => r.HasOffer);
        Assert.Equal(ItemStatus.InProgress, scene.Item("Spore Crawler").Status);
    }

    /// <summary>The toast never appears while another screen shows, whatever opened the editor.</summary>
    [Fact]
    public void TheEditorOpenedFromTheHorizon_SetsNoToast_WhileAnotherScreenShows()
    {
        var scene = OpenOvergrome();
        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);
        var deadline = ShowSketchOnTheHorizon(scene);
        deadline.OpenCommand.Execute(null);
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        editor.IsCompleted = true;
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);

        editor.SaveCommand.Execute(null);

        Assert.False(scene.Shell.Calendar.IsUndoToastVisible);
        Assert.Null(scene.Shell.Calendar.ToastActionText);
    }
}
