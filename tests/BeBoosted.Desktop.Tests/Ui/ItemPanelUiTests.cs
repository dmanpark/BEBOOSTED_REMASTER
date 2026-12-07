using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The item panel (Slice C, Task C4), rendered at 1440 on the <c>bb seed</c> sample set: a click
/// on a Tracker item's name opens a 360px panel over the right column with C2's fields, its row
/// marked with a lime edge; fields save by real input; × and Escape close it.
/// </summary>
public sealed class ItemPanelUiTests
{
    private sealed record Scene(MainWindow Window, ShellViewModel Shell, SectionService Sections)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");
    }

    /// <summary>Overgrome's "Mobs" Tracker, with the Spore Crawler's panel open by a click on its name.</summary>
    private static Scene ShowSporeCrawler()
    {
        var shell = TestShell.Create();
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(seeded.Overgrome.Id);
        Render(window);
        shell.Projects.Detail!.SelectedRailEntry = shell.Projects.Detail.RailEntries.Single(e => e.Title == "Mobs");
        Render(window);
        Click(window, VisibleButton(Workspace(window), "Open Spore Crawler"));
        return new Scene(window, shell, TestShell.SectionServiceOf(shell));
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

    private static void Enter(Window window)
    {
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, keySymbol: null);
        Render(window);
    }

    private static ProjectWorkspaceView Workspace(Window window)
        => Assert.Single(window.GetVisualDescendants().OfType<ProjectWorkspaceView>(), v => v.IsEffectivelyVisible);

    private static T Named<T>(Visual root, string name)
        where T : Control
        => Assert.Single(root.GetVisualDescendants().OfType<T>(), c => c.Name == name);

    private static ItemPanelView Panel(Window window) => Named<ItemPanelView>(Workspace(window), "ItemPanelHost");

    private static Button VisibleButton(Visual root, string automationName)
        => Assert.Single(
            root.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == automationName);

    private static List<TextBlock> VisibleTextBlocks(Visual root)
        => [.. root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))];

    private static Control Row(Window window, string title)
        => Assert.Single(
            Workspace(window).GetVisualDescendants().OfType<Control>(),
            c => c.Name == "TrackerRow" && c.IsEffectivelyVisible && c.DataContext is TrackerRowViewModel { Title: var t } && t == title);

    private static void TypeInto(Window window, TextBox field, string text)
    {
        Click(window, field);
        field.SelectAll();
        window.KeyTextInput(text);
        Render(window);
    }

    [AvaloniaFact]
    public void ClickingAnItem_OpensA360pxPanel_OverTheRightColumn_WithC2sFields()
    {
        var scene = ShowSporeCrawler();
        var window = scene.Window;
        var panel = Panel(window);

        Assert.True(panel.IsEffectivelyVisible);
        Assert.Equal(360, panel.Bounds.Width);
        var column = Named<Border>(Workspace(window), "ProjectRightColumn");
        var panelLeft = panel.TranslatePoint(default, window)!.Value.X;
        var columnLeft = column.TranslatePoint(default, window)!.Value.X;
        Assert.True(panelLeft <= columnLeft, $"panel at {panelLeft}, column at {columnLeft}");
        Assert.Equal(
            column.TranslatePoint(new Point(column.Bounds.Width, 0), window)!.Value.X,
            panel.TranslatePoint(new Point(panel.Bounds.Width, 0), window)!.Value.X,
            precision: 1);

        Assert.Equal("Spore Crawler", Named<TextBox>(panel, "ItemTitleField").Text);
        Assert.Equal("40", Named<TextBox>(panel, "ItemNumberField").Text);
        Assert.Equal("Slow; bursts into spores when hit.", Named<TextBox>(panel, "ItemSpecField").Text);
        var texts = VisibleTextBlocks(panel).Select(t => t.Text).ToList();
        foreach (var expected in new[]
                 {
                     "Planned", "In progress", "Done", "Dropped", "HP", "SPEC", "SESSIONS",
                     "2 sessions · 2 h 30 · last Sun, Aug 9", "LINKED TASKS",
                     "Sketch the Spore Crawler", "2 of 2 sessions done", "ATTACHED",
                 })
        {
            Assert.Contains(expected, texts);
        }

        Assert.DoesNotContain("EVIDENCE", texts);

        // The status the owner set is the checked segment.
        var checkedSegment = Assert.Single(
            panel.GetVisualDescendants().OfType<RadioButton>(), r => r.IsChecked == true);
        Assert.Equal("In progress", checkedSegment.Content);

        // Its row carries the lime edge; the others don't.
        Assert.True(Named<Border>(Row(window, "Spore Crawler"), "SelectedEdge").IsEffectivelyVisible);
        Assert.False(Named<Border>(Row(window, "Mycelium Knight"), "SelectedEdge").IsEffectivelyVisible);
        window.Close();
    }

    private static double RightEdge(Visual v, Window window)
        => v.TranslatePoint(new Point(v.Bounds.Width, 0), window)!.Value.X;

    [AvaloniaTheory]
    [InlineData(1440, 960)]
    [InlineData(1280, 800)]
    public void WithThePanelOpen_TheTrackerKeepsShowDroppedAndCards_BesideIt(int width, int height)
    {
        var scene = ShowSporeCrawler();
        var window = scene.Window;
        window.Width = width;
        window.Height = height;
        Render(window);

        var panelLeft = Panel(window).TranslatePoint(default, window)!.Value.X;
        var showDropped = Named<Button>(Workspace(window), "ShowDroppedButton");
        var cards = Assert.Single(
            VisibleTextBlocks(Workspace(window)), t => t.Text == "CARDS");

        Assert.True(RightEdge(showDropped, window) <= panelLeft + 0.5, $"Show dropped ends {RightEdge(showDropped, window)}, panel at {panelLeft}");
        Assert.True(RightEdge(cards, window) <= panelLeft + 0.5, $"CARDS ends {RightEdge(cards, window)}, panel at {panelLeft}");
        Assert.True(RightEdge(Named<Control>(Workspace(window), "TrackerCenter"), window) <= panelLeft + 0.5);
        window.Close();
    }

    [AvaloniaFact]
    public void WithThePanelClosed_TheRightColumnIsBackAt280()
    {
        var scene = ShowSporeCrawler();
        var window = scene.Window;
        Click(window, VisibleButton(Panel(window), "Close Spore Crawler"));

        Assert.Equal(280, Named<Border>(Workspace(window), "ProjectRightColumn").Bounds.Width);
        Assert.Equal(
            window.Bounds.Width,
            RightEdge(Named<Border>(Workspace(window), "ProjectRightColumn"), window),
            precision: 1);
        window.Close();
    }

    [AvaloniaFact]
    public void ThePanel_SetsNumbersDatesAndLabelsInMono_AndNothingUnder11px()
    {
        var scene = ShowSporeCrawler();
        var panel = Panel(scene.Window);
        var texts = VisibleTextBlocks(panel);

        Assert.All(texts, t => Assert.True(t.FontSize >= 11, $"\"{t.Text}\" is {t.FontSize}px"));
        foreach (var mono in new[] { "HP", "SPEC", "SESSIONS", "LINKED TASKS", "ATTACHED", "2 of 2 sessions done" })
        {
            Assert.Contains("IBM Plex Mono", texts.First(t => t.Text == mono).FontFamily.ToString(), StringComparison.Ordinal);
        }

        Assert.Contains(
            "IBM Plex Mono",
            Named<TextBlock>(panel, "ItemEvidenceLine").FontFamily.ToString(),
            StringComparison.Ordinal);
        Assert.Contains(
            "IBM Plex Mono", Named<TextBox>(panel, "ItemNumberField").FontFamily.ToString(), StringComparison.Ordinal);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void AnItemWithNoSessions_SaysSo_AndAttachedIsEmpty()
    {
        var scene = ShowSporeCrawler();
        var window = scene.Window;
        Click(window, VisibleButton(Workspace(window), "Open Mycelium Knight"));

        var texts = VisibleTextBlocks(Panel(window)).Select(t => t.Text).ToList();

        Assert.Contains("No finished sessions yet.", texts);
        Assert.Contains("No linked tasks.", texts);
        Assert.Contains("No cards attached.", texts);
        Assert.Equal("Mycelium Knight", Named<TextBox>(Panel(window), "ItemTitleField").Text);
        window.Close();
    }

    [AvaloniaFact]
    public void ClickingAStatusSegment_SavesIt_AndTheRowsGlyphFollows()
    {
        var scene = ShowSporeCrawler();
        var window = scene.Window;

        Click(window, VisibleButton(Panel(window), "Status: Done"));

        var id = scene.Detail.ItemPanel!.ItemId;
        Assert.Equal(ItemStatus.Done, scene.Sections.GetItems(scene.Detail.Tracker!.SectionId).Single(i => i.Id == id).Status);
        Assert.Equal(
            "Done",
            Assert.Single(Panel(window).GetVisualDescendants().OfType<RadioButton>(), r => r.IsChecked == true).Content);
        Assert.Equal("Spore Crawler: Done", AutomationProperties.GetName(Named<Button>(Row(window, "Spore Crawler"), "StatusGlyph")));
        window.Close();
    }

    [AvaloniaFact]
    public void TypingATitle_AndPressingEnter_RenamesTheItem_InThePanelAndTheRow()
    {
        var scene = ShowSporeCrawler();
        var window = scene.Window;

        TypeInto(window, Named<TextBox>(Panel(window), "ItemTitleField"), "Spore Crawler (giant)");
        Enter(window);

        Assert.Equal("Spore Crawler (giant)", Named<TextBox>(Panel(window), "ItemTitleField").Text);
        Assert.True(Named<Border>(Row(window, "Spore Crawler (giant)"), "SelectedEdge").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void ANumberTyped_SavesWhenTheFieldLosesFocus()
    {
        var scene = ShowSporeCrawler();
        var window = scene.Window;

        TypeInto(window, Named<TextBox>(Panel(window), "ItemNumberField"), "45");
        Click(window, Named<TextBox>(Panel(window), "ItemSpecField"));

        var id = scene.Detail.ItemPanel!.ItemId;
        Assert.Equal(45, scene.Sections.GetItems(scene.Detail.Tracker!.SectionId).Single(i => i.Id == id).Number);
        Assert.Contains("45", VisibleTextBlocks(Row(window, "Spore Crawler")).Select(t => t.Text));
        window.Close();
    }

    [AvaloniaFact]
    public void TheCloseButton_ClosesThePanel_AndTheRightColumnShowsAgain()
    {
        var scene = ShowSporeCrawler();
        var window = scene.Window;

        Click(window, VisibleButton(Panel(window), "Close Spore Crawler"));

        Assert.False(Panel(window).IsEffectivelyVisible);
        Assert.Null(scene.Detail.ItemPanel);
        Assert.False(Named<Border>(Row(window, "Spore Crawler"), "SelectedEdge").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Escape_InTheSpecField_ClosesThePanel_AndKeepsWhatWasTyped()
    {
        var scene = ShowSporeCrawler();
        var window = scene.Window;
        var id = scene.Detail.ItemPanel!.ItemId;
        var sectionId = scene.Detail.Tracker!.SectionId;

        TypeInto(window, Named<TextBox>(Panel(window), "ItemSpecField"), "Slow; spores on hit; drops a cap.");
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Render(window);

        Assert.Null(scene.Detail.ItemPanel);
        Assert.False(Panel(window).IsEffectivelyVisible);
        Assert.Equal(
            "Slow; spores on hit; drops a cap.",
            scene.Sections.GetItems(sectionId).Single(i => i.Id == id).Spec);
        window.Close();
    }

    // ---- the rail's Tracker glyph (C3 carried) ---------------------------------------------------

    [AvaloniaFact]
    public void TheRailsTrackerGlyph_CentresItsCircleOnTheLowerRowsFirstStroke()
    {
        var scene = ShowSporeCrawler();
        var geometry = Assert.IsAssignableFrom<Geometry>(
            Workspace(scene.Window).FindResource("RailIconTracker"));

        // The lower row's first stroke spans x 2.5 to 6.5; the circle sits over it, centred at 4.5.
        Assert.True(geometry.FillContains(new Point(4.5, 4.5)));
        Assert.True(geometry.FillContains(new Point(3, 4.5)));
        Assert.True(geometry.FillContains(new Point(6, 4.5)));
        Assert.False(geometry.FillContains(new Point(7.5, 4.5)));
        scene.Window.Close();
    }
    // ---- ATTACHED and Attach card (Slice D) ------------------------------------------------------

    [AvaloniaFact]
    public void AttachCard_PicksFromThisProjectsBoard_AndTheCardShowsAsATile_WithItsDetachButton()
    {
        var scene = ShowSporeCrawler();
        var window = scene.Window;
        var projects = TestShell.ProjectServiceOf(scene.Shell);
        var art = projects.CreateFile(scene.Detail.Project.Id, "Concept art", null);
        projects.AddNote(art.Id, "Knight moveset", "Bash, parry.");
        Click(window, VisibleButton(Workspace(window), "Open Mycelium Knight"));
        var panel = Panel(window);
        Assert.Contains("No cards attached.", VisibleTextBlocks(panel).Select(t => t.Text));

        var attach = VisibleButton(panel, "Attach card");
        Assert.True(attach.IsEffectivelyEnabled);
        Click(window, attach);
        var flyout = Assert.IsType<Flyout>(attach.Flyout);
        Assert.True(flyout.IsOpen);
        var choice = Assert.Single(
            Assert.IsAssignableFrom<Control>(flyout.Content).GetVisualDescendants().OfType<Button>(),
            b => AutomationProperties.GetName(b) == "Attach Knight moveset");
        Assert.IsAssignableFrom<Avalonia.Automation.Provider.IInvokeProvider>(
            Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(choice)).Invoke();
        Render(window);

        Assert.False(flyout.IsOpen);
        Assert.Equal(["Knight moveset"], scene.Detail.ItemPanel!.Attached.Select(c => c.Title));
        panel = Panel(window);
        var tiles = Named<ItemsControl>(panel, "ItemAttachedCards");
        Assert.True(tiles.IsEffectivelyVisible);
        var texts = VisibleTextBlocks(tiles);
        Assert.Equal(["NOTE", "Knight moveset"], texts.Select(t => t.Text));
        Assert.Contains("IBM Plex Mono", texts[0].FontFamily.ToString(), StringComparison.Ordinal);
        Assert.Contains("Newsreader", texts[1].FontFamily.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("No cards attached.", VisibleTextBlocks(panel).Select(t => t.Text));
        Assert.False(VisibleButton(panel, "Attach card").IsEffectivelyEnabled);
        Assert.Equal("1", TrackerCards(window, "Mycelium Knight"));

        Click(window, VisibleButton(panel, "Detach Knight moveset"));

        Assert.Contains("No cards attached.", VisibleTextBlocks(Panel(window)).Select(t => t.Text));
        Assert.Equal("0", TrackerCards(window, "Mycelium Knight"));
        window.Close();
    }

    [AvaloniaFact]
    public void AProjectWithNoCards_LeavesAttachCardDisabled()
    {
        var scene = ShowSporeCrawler();

        Assert.False(VisibleButton(Panel(scene.Window), "Attach card").IsEffectivelyEnabled);
        scene.Window.Close();
    }

    /// <summary>What a Tracker row's CARDS cell shows.</summary>
    private static string? TrackerCards(Window window, string title)
        => VisibleTextBlocks(Row(window, title)).Last().Text;
}
