using Avalonia.Media;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain.Projects;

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
}
