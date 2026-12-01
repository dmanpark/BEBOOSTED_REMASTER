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

    /// <summary>
    /// Until the Board arrives (A5) the center holds the File shelf, and a File must stay
    /// reachable: its card opens the File.
    /// </summary>
    [AvaloniaFact]
    public void TheCenter_KeepsTheFileShelfUntilTheBoardArrives()
    {
        var scene = Show();
        var detail = scene.Shell.Projects.Detail!;
        detail.NewFileTitle = "Lab notes";
        Assert.True(detail.TryCreateFile());
        scene.Shell.Projects.CloseFileCommand.Execute(null);
        Render(scene.Window);
        var center = Named<Control>(Workspace(scene.Window), "ProjectCenter");

        Assert.Contains(
            center.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Create a new File");
        Click(scene.Window, VisibleButton(center, "Open File Lab notes"));

        Assert.Equal("Lab notes", scene.Shell.Projects.FileDetail?.Title);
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
}
