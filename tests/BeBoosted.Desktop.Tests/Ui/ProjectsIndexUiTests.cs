#if DEBUG
using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The Projects index by area (Slice B, Task B3), over the <c>bb seed</c> sample: School
/// (Physics Bridge Active with a target date; Econ Unit 4 Review Done), Personal (Overgrome
/// Active; Stock Bot Paused), and Science Notes with no area. Groups follow area order with
/// "No area" last; Active comes before Paused; Done projects gather in one collapsed row.
/// </summary>
public sealed class ProjectsIndexUiTests
{
    private sealed record Scene(
        MainWindow Window,
        ShellViewModel Shell,
        ProjectService Service,
        SeededWorkspace Seeded,
        InMemoryProjectRepository Projects,
        InMemoryAreaRepository Areas)
    {
        public ProjectsViewModel Index => Shell.Projects;

        public int Announcements { get; set; }

        public int Reloads { get; set; }
    }

    private static Scene Show(Action<ProjectService, SeededWorkspace>? arrange = null)
    {
        var projects = new InMemoryProjectRepository();
        var areas = new InMemoryAreaRepository();
        var shell = TestShell.Create(projects: projects, areas: areas);
        var service = TestShell.ProjectServiceOf(shell);
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        arrange?.Invoke(service, seeded);
        shell.Projects.ReloadList();

        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        Render(window);

        var scene = new Scene(window, shell, service, seeded, projects, areas);
        shell.Calendar.DataChanged += () => scene.Announcements++;
        shell.Projects.Groups.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                scene.Reloads++;
            }
        };
        return scene;
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Render(window);
    }

    private static ProjectsView Index(Window window)
        => window.GetVisualDescendants().OfType<ProjectsView>().First();

    private static Button VisibleButton(Visual root, string automationName)
        => Assert.Single(
            root.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == automationName);

    /// <summary>A project card on screen, by the project's name.</summary>
    private static Button Card(Window window, string name)
        => Assert.Single(
            Index(window).GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && b.DataContext is ProjectCardViewModel card && card.Name == name);

    private static List<string?> VisibleTexts(Visual root)
        => root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text)
            .ToList();

    private static ProjectGroupViewModel Group(Scene scene, string title)
        => Assert.Single(scene.Index.Groups, g => g.Title == title);

    // ---- grouping and ordering ---------------------------------------------------------

    [AvaloniaFact]
    public void TheIndex_GroupsProjectsByArea_InAreaOrder_WithNoAreaLast()
    {
        var scene = Show();

        Assert.Equal(["School", "Personal", "No area"], scene.Index.Groups.Select(g => g.Title));
        Assert.Equal(["Physics Bridge"], Group(scene, "School").Cards.Select(c => c.Name));
        Assert.Equal(["Overgrome", "Stock Bot"], Group(scene, "Personal").Cards.Select(c => c.Name));
        Assert.Equal(["Science Notes"], Group(scene, "No area").Cards.Select(c => c.Name));

        // Mono uppercase headers with their counts, in that order on screen.
        var headers = Index(scene.Window).GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && t.Name == "GroupHeaderText")
            .ToList();
        Assert.Equal(["SCHOOL", "PERSONAL", "NO AREA"], headers.Select(t => t.Text));
        Assert.All(headers, t => Assert.Contains("Mono", t.FontFamily.Name, StringComparison.OrdinalIgnoreCase));
        var counts = Index(scene.Window).GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && t.Name == "GroupCountText")
            .Select(t => t.Text);
        Assert.Equal(["1", "2", "1"], counts);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void WithinAGroup_ActiveComesFirst_ThenPaused_DimmedAndTagged()
    {
        // Overgrome was created before Stock Bot; pausing it and resuming Stock Bot means only
        // the status can put Stock Bot first.
        var scene = Show((service, seeded) =>
        {
            service.SetProjectStatus(seeded.Overgrome.Id, ProjectStatus.Paused);
            service.SetProjectStatus(seeded.StockBot.Id, ProjectStatus.Active);
        });

        Assert.Equal(["Stock Bot", "Overgrome"], Group(scene, "Personal").Cards.Select(c => c.Name));

        var paused = Card(scene.Window, "Overgrome");
        var active = Card(scene.Window, "Stock Bot");
        Assert.True(paused.Opacity < 1, $"Paused card opacity {paused.Opacity}");
        Assert.Equal(1, active.Opacity);
        Assert.Contains("PAUSED", VisibleTexts(paused));
        Assert.DoesNotContain("PAUSED", VisibleTexts(active));
        var tag = Assert.Single(paused.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "PAUSED");
        Assert.Contains("Mono", tag.FontFamily.Name, StringComparison.OrdinalIgnoreCase);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void DoneProjects_LeaveTheirGroups_ForOneCollapsedRowWithTheirCount()
    {
        var scene = Show((service, seeded) => service.SetProjectStatus(seeded.StockBot.Id, ProjectStatus.Done));

        Assert.DoesNotContain(scene.Index.Groups.SelectMany(g => g.Cards), c => c.Name is "Econ Unit 4 Review" or "Stock Bot");
        Assert.Equal("Done · 2", scene.Index.DoneRowText);
        var row = VisibleButton(Index(scene.Window), "Done · 2");
        Assert.Contains("Done · 2", VisibleTexts(row));

        // Collapsed: neither Done project is on screen.
        Assert.DoesNotContain(
            Index(scene.Window).GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && b.DataContext is ProjectCardViewModel { Name: "Econ Unit 4 Review" or "Stock Bot" });
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ExpandingTheDoneRow_ShowsDoneProjectsDimmed_StillGroupedByArea()
    {
        var scene = Show((service, seeded) => service.SetProjectStatus(seeded.StockBot.Id, ProjectStatus.Done));

        Click(scene.Window, VisibleButton(Index(scene.Window), "Done · 2"));

        Assert.Equal(["School", "Personal"], scene.Index.DoneGroups.Select(g => g.Title));
        Assert.Equal(["Econ Unit 4 Review"], scene.Index.DoneGroups[0].Cards.Select(c => c.Name));
        Assert.Equal(["Stock Bot"], scene.Index.DoneGroups[1].Cards.Select(c => c.Name));
        var econ = Card(scene.Window, "Econ Unit 4 Review");
        Assert.True(econ.Opacity < 1, $"Done card opacity {econ.Opacity}");
        Assert.DoesNotContain("PAUSED", VisibleTexts(econ));

        // Collapses again on a second press.
        Click(scene.Window, VisibleButton(Index(scene.Window), "Done · 2"));
        Assert.DoesNotContain(
            Index(scene.Window).GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && b.DataContext is ProjectCardViewModel { Name: "Econ Unit 4 Review" });
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void WithNoDoneProjects_ThereIsNoDoneRow()
    {
        var scene = Show((service, seeded) => service.SetProjectStatus(seeded.EconReview.Id, ProjectStatus.Active));

        Assert.False(scene.Index.HasDone);
        Assert.DoesNotContain(
            Index(scene.Window).GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && (AutomationProperties.GetName(b) ?? string.Empty).StartsWith("Done ·", StringComparison.Ordinal));
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ACard_KeepsItsCounts_AndAddsTheTargetDateInMono_WhenSet()
    {
        var scene = Show();

        var bridge = Card(scene.Window, "Physics Bridge");
        Assert.Contains("3 open tasks · 3 Files", VisibleTexts(bridge));
        var date = Assert.Single(bridge.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "TARGET AUG 22");
        Assert.Contains("Mono", date.FontFamily.Name, StringComparison.OrdinalIgnoreCase);
        Assert.True(date.FontSize >= 11);

        Assert.DoesNotContain(
            Card(scene.Window, "Overgrome").GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Name == "CardTargetDate");
        Assert.Empty(Index(scene.Window).GetVisualDescendants().OfType<ProgressBar>());
        scene.Window.Close();
    }

    // ---- the area header's context menu -------------------------------------------------

    [AvaloniaFact]
    public void AnAreaHeadersContextMenu_OffersRenameMoveUpMoveDownAndDelete()
    {
        var scene = Show();
        var header = Assert.Single(
            Index(scene.Window).GetVisualDescendants().OfType<Border>(),
            b => b.IsEffectivelyVisible && b.Name == "AreaHeader" && b.DataContext is ProjectGroupViewModel { Title: "School" });

        var centre = header.TranslatePoint(new Point(10, header.Bounds.Height / 2), scene.Window)!.Value;
        scene.Window.MouseDown(centre, MouseButton.Right);
        scene.Window.MouseUp(centre, MouseButton.Right);
        Render(scene.Window);

        var items = scene.Window.GetVisualDescendants().OfType<MenuItem>()
            .Where(m => m.IsEffectivelyVisible)
            .Select(m => m.Header as string)
            .ToList();
        Assert.Equal(["Rename", "Move up", "Move down", "Delete"], items);

        // "No area" is not an area: its header has no menu.
        var none = Assert.Single(
            Index(scene.Window).GetVisualDescendants().OfType<Border>(),
            b => b.IsEffectivelyVisible && b.Name == "AreaHeader" && b.DataContext is ProjectGroupViewModel { Title: "No area" });
        Assert.Null(none.ContextFlyout);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void MovingAnAreaDown_ReordersTheGroups_WithOneReloadAndOneAnnouncement()
    {
        var scene = Show();

        Group(scene, "School").MoveDownCommand.Execute(null);

        Assert.Equal(["Personal", "School", "No area"], scene.Index.Groups.Select(g => g.Title));
        Assert.Equal(1, scene.Announcements);
        Assert.Equal(1, scene.Reloads);

        Group(scene, "School").MoveUpCommand.Execute(null);
        Assert.Equal(["School", "Personal", "No area"], scene.Index.Groups.Select(g => g.Title));
        Assert.Equal(2, scene.Announcements);
        Assert.Equal(2, scene.Reloads);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void RenamingAnArea_RelabelsItsHeader_WithOneReloadAndOneAnnouncement()
    {
        var scene = Show();
        var school = Group(scene, "School");

        school.BeginRenameCommand.Execute(null);
        Render(scene.Window);
        var field = Assert.Single(
            Index(scene.Window).GetVisualDescendants().OfType<TextBox>(),
            t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == "Area name");
        Assert.Equal("School", field.Text);
        field.Text = "Studies";
        Click(scene.Window, VisibleButton(Index(scene.Window), "Save area name"));

        Assert.Equal("Studies", scene.Areas.GetById(scene.Seeded.School.Id)!.Name);
        Assert.Equal(["Studies", "Personal", "No area"], scene.Index.Groups.Select(g => g.Title));
        Assert.Contains("STUDIES", VisibleTexts(Index(scene.Window)));
        Assert.Equal(1, scene.Announcements);
        Assert.Equal(1, scene.Reloads);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void RenamingAnArea_ToNothing_IsRefused_WithTheDomainMessage()
    {
        var scene = Show();
        var school = Group(scene, "School");

        school.BeginRenameCommand.Execute(null);
        school.RenameName = "   ";
        Assert.False(school.TryCommitRename());

        Assert.Equal("School", scene.Areas.GetById(scene.Seeded.School.Id)!.Name);
        Assert.Equal("An area needs a name.", scene.Shell.Failures.Message);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void DeletingAnArea_AsksFirst_ThenMovesItsProjectsToNoArea_AndDeletesNothingElse()
    {
        var scene = Show();

        Group(scene, "School").RequestDeleteCommand.Execute(null);
        Render(scene.Window);

        // Nothing yet: the confirmation is on screen and the area still exists.
        Assert.NotNull(scene.Areas.GetById(scene.Seeded.School.Id));
        // The count includes the Done project: it falls to No area too.
        Assert.Equal(
            "Delete 'School'? Its 2 projects move to No area. Nothing else is deleted.",
            scene.Index.Confirmation?.Message);
        Click(scene.Window, VisibleButton(Index(scene.Window), "Confirm: Delete area"));

        Assert.Null(scene.Areas.GetById(scene.Seeded.School.Id));
        Assert.Equal(5, scene.Projects.GetAll().Count);
        Assert.Null(scene.Projects.GetById(scene.Seeded.PhysicsBridge.Id)!.AreaId);
        Assert.Null(scene.Projects.GetById(scene.Seeded.EconReview.Id)!.AreaId);
        Assert.Equal(ProjectStatus.Done, scene.Projects.GetById(scene.Seeded.EconReview.Id)!.Status);
        Assert.Equal(["Personal", "No area"], scene.Index.Groups.Select(g => g.Title));
        Assert.Equal(["Physics Bridge", "Science Notes"], Group(scene, "No area").Cards.Select(c => c.Name));
        Assert.Equal(1, scene.Announcements);
        Assert.Equal(1, scene.Reloads);
        Assert.Null(scene.Index.Confirmation);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void KeepingAnArea_AtTheConfirmation_DeletesNothing()
    {
        var scene = Show();

        Group(scene, "School").RequestDeleteCommand.Execute(null);
        Render(scene.Window);
        Click(scene.Window, Assert.Single(
            Index(scene.Window).GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && b.Name == "IndexPromptKeepButton"));

        Assert.NotNull(scene.Areas.GetById(scene.Seeded.School.Id));
        Assert.Equal(0, scene.Announcements);
        scene.Window.Close();
    }

    // ---- New project's Area field -------------------------------------------------------

    [AvaloniaFact]
    public void NewProject_OffersNoAreaTheAreasAndNewArea()
    {
        var scene = Show();

        Assert.Equal(
            ["No area", "School", "Personal", "New area…"],
            scene.Index.NewProjectAreaOptions.Select(o => o.Name));
        Assert.Equal("No area", scene.Index.NewProjectArea?.Name);

        Click(scene.Window, VisibleButton(Index(scene.Window), "Create a new project"));
        Assert.Single(
            scene.Window.GetVisualDescendants().OfType<ComboBox>(),
            c => c.IsEffectivelyVisible && AutomationProperties.GetName(c) == "Area");
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void NewProject_InAnExistingArea_IsFiledThere()
    {
        var scene = Show();

        scene.Index.NewProjectName = "Chem Lab";
        scene.Index.NewProjectArea = scene.Index.NewProjectAreaOptions.Single(o => o.Name == "Personal");
        Assert.True(scene.Index.TryCreateProject());

        var created = Assert.Single(scene.Projects.GetAll(), p => p.Name == "Chem Lab");
        Assert.Equal(scene.Seeded.Personal.Id, created.AreaId);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void NewProject_WithANewArea_CreatesTheAreaAndFilesItThere()
    {
        var scene = Show();

        scene.Index.NewProjectName = "Chem Lab";
        scene.Index.NewProjectArea = scene.Index.NewProjectAreaOptions.Single(o => o.IsNewArea);
        scene.Index.NewProjectAreaName = "Labs";
        Assert.True(scene.Index.TryCreateProject());

        var labs = Assert.Single(scene.Areas.GetAll(), a => a.Name == "Labs");
        Assert.Equal(labs.Id, Assert.Single(scene.Projects.GetAll(), p => p.Name == "Chem Lab").AreaId);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void NewProject_WithANewAreaWithoutAName_IsRefused_WithTheDomainMessage_AndCreatesNothing()
    {
        var scene = Show();

        scene.Index.NewProjectName = "Chem Lab";
        scene.Index.NewProjectArea = scene.Index.NewProjectAreaOptions.Single(o => o.IsNewArea);
        scene.Index.NewProjectAreaName = " ";
        Assert.False(scene.Index.TryCreateProject());

        Assert.Equal("An area needs a name.", scene.Shell.Failures.Message);
        Assert.DoesNotContain(scene.Projects.GetAll(), p => p.Name == "Chem Lab");
        Assert.Equal(2, scene.Areas.GetAll().Count);
        Assert.Equal("Chem Lab", scene.Index.NewProjectName);
        scene.Window.Close();
    }
    // ---- B3 review round ------------------------------------------------------------------

    [AvaloniaFact]
    public void DeletingAnAreaWithOneProject_SaysSoInTheSingular()
    {
        var scene = Show((service, seeded) => service.MoveProjectToArea(seeded.StockBot.Id, null));

        Group(scene, "Personal").RequestDeleteCommand.Execute(null);

        Assert.Equal(
            "Delete 'Personal'? Its 1 project moves to No area. Nothing else is deleted.",
            scene.Index.Confirmation?.Message);
        Assert.Equal("Delete area", scene.Index.Confirmation?.ConfirmLabel);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void DeletingAnEmptyArea_SaysNothingElseGoesWithIt()
    {
        var scene = Show((service, _) => service.CreateArea("Labs"));

        Group(scene, "Labs").RequestDeleteCommand.Execute(null);

        Assert.Equal("Delete 'Labs'? It's empty, so nothing else goes with it.", scene.Index.Confirmation?.Message);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void CreatingAProject_AnnouncesOnce_AndReloadsTheIndexOnce()
    {
        var scene = Show();

        scene.Index.NewProjectName = "Chem Lab";
        Assert.True(scene.Index.TryCreateProject());

        Assert.Equal(1, scene.Announcements);
        Assert.Equal(1, scene.Reloads);
        scene.Window.Close();
    }

    [Fact]
    public void TheTargetDate_ReadsTheSameInAnyCulture()
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");

            Assert.Equal("DEC 12", ProjectsViewModel.FormatTargetDate(new DateOnly(2026, 12, 12), new DateOnly(2026, 8, 11)));
            Assert.Equal("JAN 15, 2027", ProjectsViewModel.FormatTargetDate(new DateOnly(2027, 1, 15), new DateOnly(2026, 8, 11)));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }

    /// <summary>A unit of work that refuses while <see cref="Fail"/> is set, else runs the real one.</summary>
    private sealed class SwitchableMutations(IProjectMutations inner) : IProjectMutations
    {
        public bool Fail { get; set; }

        public void Execute(
            Action<IProjectRepository, IProjectFileRepository, IResourceRepository, BeBoosted.Application.Tasks.ITaskRepository,
                IResourceGroupRepository, IAreaRepository, IProjectSectionRepository> mutation)
        {
            if (Fail)
            {
                throw new BeBoosted.Domain.DomainException("The database is busy.");
            }

            inner.Execute(mutation);
        }
    }

    private sealed record FailingScene(
        ShellViewModel Shell, SwitchableMutations Mutations, InMemoryProjectRepository Projects, InMemoryAreaRepository Areas);

    private static FailingScene ShowWithSwitchableWrites()
    {
        var tasks = new InMemoryTaskRepository();
        var projects = new InMemoryProjectRepository();
        var files = new InMemoryProjectFileRepository();
        var resources = new InMemoryResourceRepository();
        var groups = new InMemoryResourceGroupRepository();
        var areas = new InMemoryAreaRepository();
        var mutations = new SwitchableMutations(
            new InMemoryProjectMutations(projects, files, resources, tasks, groups, areas));
        var shell = TestShell.Create(
            tasks: tasks, projects: projects, files: files, resources: resources, groups: groups, areas: areas,
            projectMutations: mutations);
        return new FailingScene(shell, mutations, projects, areas);
    }

    [AvaloniaFact]
    public void NewProject_WithANewArea_WhenTheWriteFails_LeavesNoArea_AndARetryMakesOneOfEach()
    {
        var scene = ShowWithSwitchableWrites();
        var index = scene.Shell.Projects;
        index.NewProjectName = "Chem Lab";
        index.NewProjectArea = index.NewProjectAreaOptions.Single(o => o.IsNewArea);
        index.NewProjectAreaName = "Labs";

        scene.Mutations.Fail = true;
        Assert.False(index.TryCreateProject());
        Assert.Equal("The database is busy.", scene.Shell.Failures.Message);
        Assert.Empty(scene.Areas.GetAll());
        Assert.Empty(scene.Projects.GetAll());

        scene.Mutations.Fail = false;
        Assert.True(index.TryCreateProject());
        var labs = Assert.Single(scene.Areas.GetAll());
        Assert.Equal(labs.Id, Assert.Single(scene.Projects.GetAll()).AreaId);
    }

    [AvaloniaFact]
    public void NewProject_InAnArea_WhenTheWriteFails_SavesNoProject_AndARetryMakesOne()
    {
        var scene = ShowWithSwitchableWrites();
        var school = TestShell.ProjectServiceOf(scene.Shell).CreateArea("School");
        var index = scene.Shell.Projects;
        index.ReloadList();
        index.NewProjectName = "Chem Lab";
        index.NewProjectArea = index.NewProjectAreaOptions.Single(o => o.Name == "School");

        scene.Mutations.Fail = true;
        Assert.False(index.TryCreateProject());
        Assert.Empty(scene.Projects.GetAll());

        scene.Mutations.Fail = false;
        Assert.True(index.TryCreateProject());
        Assert.Equal(school.Id, Assert.Single(scene.Projects.GetAll()).AreaId);
    }

    [AvaloniaFact]
    public void NewArea_FromTheChip_WhenTheMoveFails_LeavesNoArea_AndARetryMakesOne()
    {
        var scene = ShowWithSwitchableWrites();
        var project = TestShell.ProjectServiceOf(scene.Shell).CreateProject("Chem Lab");
        scene.Shell.Projects.OpenProject(project.Id);
        var detail = scene.Shell.Projects.Detail!;
        detail.NewAreaName = "Labs";

        scene.Mutations.Fail = true;
        Assert.False(detail.TryCreateAreaHere());
        Assert.Empty(scene.Areas.GetAll());
        Assert.Null(scene.Projects.GetById(project.Id)!.AreaId);

        scene.Mutations.Fail = false;
        Assert.True(detail.TryCreateAreaHere());
        var labs = Assert.Single(scene.Areas.GetAll());
        Assert.Equal(labs.Id, scene.Projects.GetById(project.Id)!.AreaId);
    }
}
#endif
