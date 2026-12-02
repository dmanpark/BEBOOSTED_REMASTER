using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The project page shell (Slice A, Task A4), rendered: a 52px header with the accent bar,
/// a 220px section rail holding the Board, the center, and a 280px right column with this
/// project's tasks. Rename and Delete live in the header's overflow.
/// </summary>
public sealed class ProjectWorkspaceUiTests
{
    private const string Accent = "#C2803F";

    private sealed record Scene(
        MainWindow Window,
        ShellViewModel Shell,
        InMemoryTaskRepository Tasks,
        InMemoryProjectRepository Projects,
        ProjectId ProjectId,
        TaskId OpenTaskId);

    private static Scene Show()
    {
        var tasks = new InMemoryTaskRepository();
        var projects = new InMemoryProjectRepository();
        var physics = Project.Create("Physics Bridge", Accent, DateTimeOffset.Now);
        projects.Add(physics);
        var open = TaskItem.Create("Cut gussets", DateTimeOffset.Now, projectId: physics.Id);
        tasks.Add(open);

        var shell = TestShell.Create(tasks: tasks, projects: projects);
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(physics.Id);
        Render(window);
        return new Scene(window, shell, tasks, projects, physics.Id, open.Id);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A real press and release over the control's centre.</summary>
    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Render(window);
    }

    private static ProjectWorkspaceView Workspace(Window window)
        => Assert.Single(window.GetVisualDescendants().OfType<ProjectWorkspaceView>(), v => v.IsEffectivelyVisible);

    private static T Named<T>(Control root, string name)
        where T : Control
        => Assert.Single(root.GetVisualDescendants().OfType<T>(), c => c.Name == name);

    private static Button VisibleButton(Visual root, string automationName)
        => Assert.Single(
            root.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == automationName);

    [AvaloniaFact]
    public void OpeningAProject_ShowsTheHeaderAndThreeColumns()
    {
        var scene = Show();
        var workspace = Workspace(scene.Window);

        var header = Named<Border>(workspace, "ProjectHeader");
        var rail = Named<Border>(workspace, "SectionRail");
        var center = Named<Control>(workspace, "ProjectCenter");
        var right = Named<Border>(workspace, "ProjectRightColumn");

        Assert.Equal(52, header.Bounds.Height);
        Assert.Equal(220, rail.Bounds.Width);
        Assert.Equal(280, right.Bounds.Width);
        Assert.True(center.IsEffectivelyVisible);

        // Left to right, all three beneath the header.
        var railX = rail.TranslatePoint(default, workspace)!.Value.X;
        var centerX = center.TranslatePoint(default, workspace)!.Value.X;
        var rightX = right.TranslatePoint(default, workspace)!.Value.X;
        Assert.True(railX < centerX && centerX < rightX, $"rail {railX}, center {centerX}, right {rightX}");
        Assert.True(rail.TranslatePoint(default, workspace)!.Value.Y >= header.Bounds.Height);

        Assert.Equal(1440 - 52 - 220 - 280, center.Bounds.Width, precision: 0);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheRail_ShowsTheBoardSelected()
    {
        var scene = Show();
        var rail = Named<Border>(Workspace(scene.Window), "SectionRail");

        var item = Assert.Single(rail.GetVisualDescendants().OfType<ListBoxItem>(), i => i.IsEffectivelyVisible);
        Assert.True(item.IsSelected);
        Assert.Contains(item.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Board");
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheAccentBar_TakesTheProjectsColor()
    {
        var scene = Show();
        var header = Named<Border>(Workspace(scene.Window), "ProjectHeader");

        var bar = Named<Border>(header, "ProjectAccentBar");

        Assert.Equal(3, bar.Bounds.Width);
        var brush = Assert.IsAssignableFrom<ISolidColorBrush>(bar.Background);
        Assert.Equal(Color.Parse(Accent), brush.Color);
        Assert.Contains(
            header.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "Physics Bridge");
        Assert.Contains(
            header.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Ask BeBoosted about this project");
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheRightColumn_ListsThisProjectsOpenTasks()
    {
        var scene = Show();
        var right = Named<Border>(Workspace(scene.Window), "ProjectRightColumn");

        Assert.Contains(
            right.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "THIS PROJECT");
        Assert.Contains(
            right.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "Cut gussets");
        var check = VisibleButton(right, "Complete Cut gussets");
        Assert.Contains("projectCheck", check.Classes);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheRightColumn_WithNoTasks_ShowsTheCountAndNewTask_AndNoEmptySentence()
    {
        var projects = new InMemoryProjectRepository();
        var empty = Project.Create("Overgrome", Accent, DateTimeOffset.Now);
        projects.Add(empty);
        var shell = TestShell.Create(projects: projects);
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(empty.Id);
        Render(window);
        var right = Named<Border>(Workspace(window), "ProjectRightColumn");
        var text = right.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text)
            .ToList();

        Assert.Contains("0 open tasks", text);
        Assert.DoesNotContain("Nothing in this project yet.", text);
        Assert.True(VisibleButton(right, "New task in Overgrome").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void TheRightColumnsCheckbox_CompletesTheTask_ThroughTheExistingPath()
    {
        var scene = Show();
        var changes = 0;
        scene.Shell.Calendar.DataChanged += () => changes++;
        var right = Named<Border>(Workspace(scene.Window), "ProjectRightColumn");

        Click(scene.Window, VisibleButton(right, "Complete Cut gussets"));

        Assert.True(scene.Tasks.GetById(scene.OpenTaskId)!.IsCompleted);
        Assert.Equal(1, changes);
        right = Named<Border>(Workspace(scene.Window), "ProjectRightColumn");
        var ticked = VisibleButton(right, "Reopen Cut gussets");
        Assert.Contains("checked", ticked.Classes);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void Rename_WorksFromTheOverflow()
    {
        var scene = Show();
        var header = Named<Border>(Workspace(scene.Window), "ProjectHeader");
        Assert.DoesNotContain(
            header.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Rename this project");

        Click(scene.Window, VisibleButton(header, "Project actions"));
        Click(scene.Window, VisibleButton(scene.Window, "Rename this project"));
        var field = Assert.Single(
            scene.Window.GetVisualDescendants().OfType<TextBox>(),
            t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == "Project name");
        Assert.Equal("Physics Bridge", field.Text);
        field.Text = "Truss Bridge";
        Click(scene.Window, VisibleButton(scene.Window, "Save project name"));

        Assert.Equal("Truss Bridge", scene.Projects.GetById(scene.ProjectId)!.Name);
        Assert.Contains(
            Named<Border>(Workspace(scene.Window), "ProjectHeader").GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "Truss Bridge");
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void Delete_WorksFromTheOverflow()
    {
        var scene = Show();
        var header = Named<Border>(Workspace(scene.Window), "ProjectHeader");

        Click(scene.Window, VisibleButton(header, "Project actions"));
        Click(scene.Window, VisibleButton(scene.Window, "Delete project Physics Bridge"));
        Click(scene.Window, VisibleButton(scene.Window, "Confirm: Delete project"));

        Assert.Null(scene.Projects.GetById(scene.ProjectId));
        Assert.Null(scene.Shell.Projects.Detail);
        Assert.True(scene.Shell.Projects.IsListVisible);
        scene.Window.Close();
    }

    /// <summary>The center is the Board, and its Add (where New File… now lives) is on it.</summary>
    [AvaloniaFact]
    public void TheCenter_HostsTheBoard()
    {
        var scene = Show();
        var center = Named<Control>(Workspace(scene.Window), "ProjectCenter");

        Assert.IsType<BoardView>(center);
        Assert.Contains(
            center.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Add to this project");
        scene.Window.Close();
    }

    /// <summary>A Ctrl+click on the selected entry must not leave the rail with nothing selected.</summary>
    [AvaloniaFact]
    public void CtrlClickingTheSelectedRailEntry_KeepsItSelected()
    {
        var scene = Show();
        var rail = Named<Border>(Workspace(scene.Window), "SectionRail");
        var item = Assert.Single(rail.GetVisualDescendants().OfType<ListBoxItem>(), i => i.IsEffectivelyVisible);
        var centre = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), scene.Window)!.Value;

        scene.Window.MouseDown(centre, MouseButton.Left, RawInputModifiers.Control);
        scene.Window.MouseUp(centre, MouseButton.Left, RawInputModifiers.Control);
        Render(scene.Window);

        Assert.NotNull(scene.Shell.Projects.Detail!.SelectedRailEntry);
        Assert.True(item.IsSelected);
        scene.Window.Close();
    }

    /// <summary>A name longer than the header trims inside it, clear of the actions on the right.</summary>
    [AvaloniaFact]
    public void ALongProjectName_TrimsBeforeTheHeadersActions()
    {
        var scene = Show();
        var detail = scene.Shell.Projects.Detail!;
        detail.BeginRename();
        var longName = string.Concat(Enumerable.Repeat("Physics Bridge Load Testing ", 8)).Trim();
        detail.RenameName = longName;
        Assert.True(detail.TryCommitRename());
        Render(scene.Window);
        var header = Named<Border>(Workspace(scene.Window), "ProjectHeader");

        var title = Assert.Single(
            header.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == longName);
        var ask = Assert.Single(
            header.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Ask BeBoosted about this project");
        var titleRight = title.TranslatePoint(new Point(title.Bounds.Width, 0), header)!.Value.X;
        var askLeft = ask.TranslatePoint(default, header)!.Value.X;

        Assert.True(titleRight <= askLeft, $"title ends at {titleRight}, actions start at {askLeft}");
        Assert.True(title.TextLayout.TextLines.Any(line => line.HasCollapsed), "the title is not trimmed");
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheBreadcrumb_ReturnsToTheProjectsIndex()
    {
        var scene = Show();
        var header = Named<Border>(Workspace(scene.Window), "ProjectHeader");

        Click(scene.Window, VisibleButton(header, "Back to Projects"));

        Assert.Null(scene.Shell.Projects.Detail);
        scene.Window.Close();
    }
#if DEBUG
    // ---- the header's area chip, status button and target date (Slice B, Task B3) --------

    private sealed record SeededScene(
        MainWindow Window,
        ShellViewModel Shell,
        BeBoosted.Desktop.Seeding.SeededWorkspace Seeded,
        InMemoryProjectRepository Projects,
        InMemoryAreaRepository Areas)
    {
        public int Announcements { get; set; }

        public int IndexReloads { get; set; }

        public int DetailRefreshes { get; set; }

        public ProjectDetailViewModel Detail => Shell.Projects.Detail!;
    }

    /// <summary>The <c>bb seed</c> sample with one of its projects open.</summary>
    private static SeededScene ShowSeeded(Func<BeBoosted.Desktop.Seeding.SeededWorkspace, ProjectId> open)
    {
        var projects = new InMemoryProjectRepository();
        var areas = new InMemoryAreaRepository();
        var shell = TestShell.Create(projects: projects, areas: areas);
        var seeded = BeBoosted.Desktop.Seeding.WorkspaceSeed.Populate(TestShell.ProjectServiceOf(shell));
        shell.Projects.ReloadList();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(open(seeded));
        Render(window);

        var scene = new SeededScene(window, shell, seeded, projects, areas);
        shell.Calendar.DataChanged += () => scene.Announcements++;
        shell.Projects.Groups.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
            {
                scene.IndexReloads++;
            }
        };
        scene.Detail.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ProjectDetailViewModel.HasTasks))
            {
                scene.DetailRefreshes++;
            }
        };
        return scene;
    }

    private static Border Header(Window window) => Named<Border>(Workspace(window), "ProjectHeader");

    private static void AssertOneChange(SeededScene scene)
    {
        Assert.Equal(1, scene.Announcements);
        Assert.Equal(1, scene.IndexReloads);
        Assert.Equal(1, scene.DetailRefreshes);
    }

    [AvaloniaFact]
    public void TheHeader_ShowsTheAreaChip_TheQuietStatusButton_AndTheTargetDateInMono()
    {
        var scene = ShowSeeded(s => s.PhysicsBridge.Id);
        var header = Header(scene.Window);

        var chip = VisibleButton(header, "Area: School");
        Assert.Contains(chip.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "School");
        var status = VisibleButton(header, "Status: Active");
        Assert.Contains(status.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Active");
        Assert.DoesNotContain("primary", status.Classes);
        var date = Assert.Single(
            header.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "AUG 22");
        Assert.Equal("Target date", ToolTip.GetTip(VisibleButton(header, "Target date AUG 22")));
        Assert.Contains("Mono", date.FontFamily.Name, StringComparison.OrdinalIgnoreCase);

        // Beside the title, before the header's own actions.
        var title = Assert.Single(header.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Physics Bridge");
        var ask = VisibleButton(header, "Ask BeBoosted about this project");
        var titleX = title.TranslatePoint(default, header)!.Value.X;
        var chipX = chip.TranslatePoint(default, header)!.Value.X;
        var statusX = status.TranslatePoint(default, header)!.Value.X;
        var dateX = date.TranslatePoint(default, header)!.Value.X;
        var askX = ask.TranslatePoint(default, header)!.Value.X;
        Assert.True(titleX < chipX && chipX < statusX && statusX < dateX && dateX < askX,
            $"title {titleX}, chip {chipX}, status {statusX}, date {dateX}, ask {askX}");
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void AProjectWithNoAreaOrTargetDate_ShowsNoAreaAndAQuietTargetDateButton()
    {
        var scene = ShowSeeded(s => s.ScienceNotes.Id);
        var header = Header(scene.Window);

        Assert.Contains(VisibleButton(header, "Area: No area").GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "No area");
        var set = VisibleButton(header, "Set the target date");
        var label = Assert.Single(set.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Target date");
        Assert.Contains("Mono", label.FontFamily.Name, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("link", set.Classes);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheStatusButton_OffersActivePausedDone_AndSetsTheStatus_WithOneReloadAndOneAnnouncement()
    {
        var scene = ShowSeeded(s => s.PhysicsBridge.Id);

        Click(scene.Window, VisibleButton(Header(scene.Window), "Status: Active"));
        var options = scene.Window.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.DataContext is ProjectStatusOptionViewModel)
            .Select(b => ((ProjectStatusOptionViewModel)b.DataContext!).Label)
            .ToList();
        Assert.Equal(["Active", "Paused", "Done"], options);
        Click(scene.Window, VisibleButton(scene.Window, "Set status Paused"));

        Assert.Equal(ProjectStatus.Paused, scene.Projects.GetById(scene.Seeded.PhysicsBridge.Id)!.Status);
        AssertOneChange(scene);
        Assert.Contains(
            VisibleButton(Header(scene.Window), "Status: Paused").GetVisualDescendants().OfType<TextBlock>(),
            t => t.Text == "Paused");
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void MarkingAProjectDone_FromTheHeader_SendsItToTheDoneRowOnTheIndex()
    {
        var scene = ShowSeeded(s => s.PhysicsBridge.Id);

        scene.Detail.SetStatus(ProjectStatus.Done);

        AssertOneChange(scene);
        var index = scene.Shell.Projects;
        Assert.DoesNotContain(index.Groups.SelectMany(g => g.Cards), c => c.Name == "Physics Bridge");
        Assert.Equal("Done · 2", index.DoneRowText);
        Assert.Equal(
            ["Econ Unit 4 Review", "Physics Bridge"],
            index.DoneGroups.Single(g => g.Title == "School").Cards.Select(c => c.Name).Order(StringComparer.Ordinal));
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ChoosingTheSameStatus_ChangesNothing()
    {
        var scene = ShowSeeded(s => s.PhysicsBridge.Id);

        scene.Detail.SetStatus(ProjectStatus.Active);

        Assert.Equal(0, scene.Announcements);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheAreaChip_OffersTheAreasNoAreaAndNewArea_AndMovesTheProject_WithOneReloadAndOneAnnouncement()
    {
        var scene = ShowSeeded(s => s.PhysicsBridge.Id);

        Click(scene.Window, VisibleButton(Header(scene.Window), "Area: School"));
        var options = scene.Window.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.DataContext is AreaOptionViewModel)
            .Select(b => ((AreaOptionViewModel)b.DataContext!).Name)
            .ToList();
        Assert.Equal(["School", "Personal", "No area", "New area…"], options);
        Click(scene.Window, VisibleButton(scene.Window, "Move to area Personal"));

        Assert.Equal(scene.Seeded.Personal.Id, scene.Projects.GetById(scene.Seeded.PhysicsBridge.Id)!.AreaId);
        AssertOneChange(scene);
        Assert.True(VisibleButton(Header(scene.Window), "Area: Personal").IsEffectivelyVisible);
        Assert.Contains(
            scene.Shell.Projects.Groups.Single(g => g.Title == "Personal").Cards, c => c.Name == "Physics Bridge");
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ChoosingNoArea_FromTheChip_TakesTheProjectOutOfItsArea()
    {
        var scene = ShowSeeded(s => s.PhysicsBridge.Id);

        scene.Detail.MoveToArea(scene.Detail.AreaOptions.Single(o => o.Name == "No area"));

        Assert.Null(scene.Projects.GetById(scene.Seeded.PhysicsBridge.Id)!.AreaId);
        AssertOneChange(scene);
        Assert.Equal("No area", scene.Detail.AreaChipText);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void NewArea_FromTheChip_AsksForAName_CreatesTheArea_AndMovesTheProjectThere()
    {
        var scene = ShowSeeded(s => s.ScienceNotes.Id);

        Click(scene.Window, VisibleButton(Header(scene.Window), "Area: No area"));
        Click(scene.Window, VisibleButton(scene.Window, "Move to area New area…"));
        var field = Assert.Single(
            scene.Window.GetVisualDescendants().OfType<TextBox>(),
            t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == "New area name");
        field.Text = "Lab";
        Click(scene.Window, VisibleButton(scene.Window, "Create area"));

        var lab = Assert.Single(scene.Areas.GetAll(), a => a.Name == "Lab");
        Assert.Equal(lab.Id, scene.Projects.GetById(scene.Seeded.ScienceNotes.Id)!.AreaId);
        AssertOneChange(scene);
        Assert.Equal("Lab", scene.Detail.AreaChipText);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void NewArea_FromTheChip_WithNoName_IsRefused_WithTheDomainMessage()
    {
        var scene = ShowSeeded(s => s.ScienceNotes.Id);

        scene.Detail.NewAreaName = "  ";
        Assert.False(scene.Detail.TryCreateAreaHere());

        Assert.Equal("An area needs a name.", scene.Shell.Failures.Message);
        Assert.Equal(2, scene.Areas.GetAll().Count);
        Assert.Null(scene.Projects.GetById(scene.Seeded.ScienceNotes.Id)!.AreaId);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void MovingToAnAreaThatWasDeletedMeanwhile_IsRefused_WithTheDomainMessage()
    {
        var scene = ShowSeeded(s => s.ScienceNotes.Id);
        var personal = scene.Detail.AreaOptions.Single(o => o.Name == "Personal");
        TestShell.ProjectServiceOf(scene.Shell).DeleteArea(scene.Seeded.Personal.Id);

        scene.Detail.MoveToArea(personal);

        Assert.Equal("That area no longer exists.", scene.Shell.Failures.Message);
        Assert.Null(scene.Projects.GetById(scene.Seeded.ScienceNotes.Id)!.AreaId);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheTargetDatePickers_RemoveLink_ReadsRemove_AndClearsTheDate()
    {
        var scene = ShowSeeded(s => s.ScienceNotes.Id);
        scene.Detail.SetTargetDate(new DateOnly(2026, 9, 4));
        Render(scene.Window);

        Click(scene.Window, VisibleButton(Header(scene.Window), "Target date SEP 4"));
        var remove = Assert.Single(
            scene.Window.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == "Remove target date");
        Assert.Contains(remove.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Remove");
        Assert.DoesNotContain(remove.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Clear");

        Click(scene.Window, remove);
        Assert.Null(scene.Projects.GetById(scene.Seeded.ScienceNotes.Id)!.TargetDate);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheTargetDate_OpensTheAppsDatePicker_AndSetsAndClearsTheDate()
    {
        var scene = ShowSeeded(s => s.ScienceNotes.Id);

        Click(scene.Window, VisibleButton(Header(scene.Window), "Set the target date"));
        var picker = Assert.Single(scene.Window.GetVisualDescendants().OfType<DatePickerPresenter>(), p => p.IsEffectivelyVisible);
        Assert.Equal(new DateTime(2026, 8, 11), picker.Date.Date);

        // The picker's own accept button sets the date.
        picker.Date = new DateTimeOffset(new DateTime(2026, 9, 4));
        Render(scene.Window);
        Click(scene.Window, Assert.Single(picker.GetVisualDescendants().OfType<Button>(), b => b.Name == "PART_AcceptButton"));
        Assert.Equal(new DateOnly(2026, 9, 4), scene.Projects.GetById(scene.Seeded.ScienceNotes.Id)!.TargetDate);
        AssertOneChange(scene);
        var header = Header(scene.Window);
        Assert.Contains(VisibleButton(header, "Target date SEP 4").GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "SEP 4");
        Assert.Contains(
            scene.Shell.Projects.Groups.SelectMany(g => g.Cards), c => c.Name == "Science Notes" && c.TargetDateText == "TARGET SEP 4");

        scene.Detail.ClearTargetDateCommand.Execute(null);
        Render(scene.Window);
        Assert.Null(scene.Projects.GetById(scene.Seeded.ScienceNotes.Id)!.TargetDate);
        Assert.True(VisibleButton(Header(scene.Window), "Set the target date").IsEffectivelyVisible);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ATargetDateInAnotherYear_ShowsItsYear()
    {
        var scene = ShowSeeded(s => s.ScienceNotes.Id);

        scene.Detail.SetTargetDate(new DateOnly(2027, 1, 15));

        Assert.Equal("JAN 15, 2027", scene.Detail.TargetDateText);
        scene.Window.Close();
    }
    [AvaloniaFact]
    public void NewArea_FromTheChip_IsTitledAndLabelled_AndCancelGoesBackToTheList()
    {
        var scene = ShowSeeded(s => s.ScienceNotes.Id);

        Click(scene.Window, VisibleButton(Header(scene.Window), "Area: No area"));
        Click(scene.Window, VisibleButton(scene.Window, "Move to area New area…"));
        var texts = scene.Window.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("New area", texts);
        Assert.Contains("Area name", texts);
        Assert.True(VisibleButton(scene.Window, "Create area").IsEffectivelyVisible);

        Click(scene.Window, VisibleButton(scene.Window, "Cancel new area"));

        Assert.Contains(
            scene.Window.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Move to area Personal");
        Assert.Equal(2, scene.Areas.GetAll().Count);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void NewArea_FromTheChip_EnterCreates()
    {
        var scene = ShowSeeded(s => s.ScienceNotes.Id);

        Click(scene.Window, VisibleButton(Header(scene.Window), "Area: No area"));
        Click(scene.Window, VisibleButton(scene.Window, "Move to area New area…"));
        var field = Assert.Single(
            scene.Window.GetVisualDescendants().OfType<TextBox>(),
            t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == "New area name");
        field.Focus();
        field.Text = "Lab";
        scene.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Render(scene.Window);

        var lab = Assert.Single(scene.Areas.GetAll(), a => a.Name == "Lab");
        Assert.Equal(lab.Id, scene.Projects.GetById(scene.Seeded.ScienceNotes.Id)!.AreaId);
        scene.Window.Close();
    }
#endif
}
