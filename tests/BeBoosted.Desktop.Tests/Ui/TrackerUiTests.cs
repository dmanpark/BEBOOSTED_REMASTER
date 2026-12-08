using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Projects.Sections;
using BoardView = BeBoosted.Desktop.Views.BoardView;
using HorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using Path = Avalonia.Controls.Shapes.Path;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The rail's sections and the Tracker view (Slice C, Task C3), rendered at 1440 on the
/// <c>bb seed</c> sample set: the rail lists Board, then Overgrome's "Areas" and "Mobs" with the
/// Tracker glyph; the Tracker shows C1's table (no rings); its glyphs, chips, Show dropped, Add
/// item and drag work by real input; + Section, the rail's menu and the rail's drag manage sections.
/// </summary>
public sealed class TrackerUiTests
{
    private sealed record Scene(MainWindow Window, ShellViewModel Shell, SectionService Sections, SeededWorkspace Seeded)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");
    }

    private static Scene Show(int width = 1440, int height = 960)
    {
        var shell = TestShell.Create();
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(seeded.Overgrome.Id);
        Render(window);
        return new Scene(window, shell, TestShell.SectionServiceOf(shell), seeded);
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

    private static ProjectWorkspaceView Workspace(Window window)
        => Assert.Single(window.GetVisualDescendants().OfType<ProjectWorkspaceView>(), v => v.IsEffectivelyVisible);

    private static T Named<T>(Visual root, string name)
        where T : Control
        => Assert.Single(root.GetVisualDescendants().OfType<T>(), c => c.Name == name);

    private static Button VisibleButton(Visual root, string automationName)
        => Assert.Single(
            root.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == automationName);

    private static List<string> VisibleTexts(Visual root)
        => [.. root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text!)];

    private static Control RailEntry(Window window, string title)
        => Assert.Single(
            Workspace(window).GetVisualDescendants().OfType<Control>(),
            c => c.Name == "RailEntry" && c.DataContext is ProjectRailEntryViewModel { Title: var shown } && shown == title);

    private static List<string> RailTitles(Window window)
        => [.. Named<ListBox>(Workspace(window), "SectionRailList").GetVisualDescendants().OfType<ListBoxItem>()
            .Where(i => i.IsEffectivelyVisible)
            .OrderBy(i => i.TranslatePoint(default, window)!.Value.Y)
            .Select(i => ((ProjectRailEntryViewModel)i.DataContext!).Title)];

    private static TrackerSectionView Tracker(Window window) => Named<TrackerSectionView>(Workspace(window), "TrackerCenter");

    private static List<Control> Rows(Window window)
        => [.. Tracker(window).GetVisualDescendants().OfType<Control>()
            .Where(c => c.Name == "TrackerRow" && c.IsEffectivelyVisible)
            .OrderBy(c => c.TranslatePoint(default, window)!.Value.Y)];

    private static List<string> RowTitles(Window window)
        => [.. Rows(window).Select(r => ((TrackerRowViewModel)r.DataContext!).Title)];

    private static Control Row(Window window, string title)
        => Assert.Single(Rows(window), r => ((TrackerRowViewModel)r.DataContext!).Title == title);

    private static Scene ShowMobs()
    {
        var scene = Show();
        Click(scene.Window, RailEntry(scene.Window, "Mobs"));
        return scene;
    }

    // ---- the rail -------------------------------------------------------------------------

    [AvaloniaFact]
    public void TheRail_ShowsTheBoardThenTheTrackers_EachTrackerWithItsGlyph_AndPlusSectionAtTheFoot()
    {
        var scene = Show();
        var window = scene.Window;

        Assert.Equal(["Board", "Areas", "Mobs"], RailTitles(window));
        Assert.DoesNotContain(RailEntry(window, "Board").GetVisualDescendants().OfType<Path>(), p => p.IsEffectivelyVisible);
        Assert.Contains(RailEntry(window, "Mobs").GetVisualDescendants().OfType<Path>(), p => p.IsEffectivelyVisible);

        var rail = Named<Border>(Workspace(window), "SectionRail");
        var add = VisibleButton(rail, "Add a section");
        Assert.Contains("Section", VisibleTexts(add));
        var listBottom = Named<ListBox>(rail, "SectionRailList").TranslatePoint(default, window)!.Value.Y;
        Assert.True(add.TranslatePoint(default, window)!.Value.Y > listBottom);
        Assert.True(Named<BoardView>(Workspace(window), "ProjectCenter").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void ClickingATracker_ShowsC1sTable_InPlaceOfTheBoard()
    {
        var scene = ShowMobs();
        var window = scene.Window;
        var tracker = Tracker(window);

        Assert.True(tracker.IsEffectivelyVisible);
        Assert.False(Named<BoardView>(Workspace(window), "ProjectCenter").IsEffectivelyVisible);
        var texts = VisibleTexts(tracker);
        foreach (var expected in new[] { "Mobs", "TRACKER", "NAME", "HP", "LAST WORKED", "CARDS", "Show dropped" })
        {
            Assert.Contains(expected, texts);
        }

        Assert.Equal(["Spore Crawler", "Mycelium Knight", "Puffcap"], RowTitles(window));
        Assert.Equal(
            ["All", "Planned", "In progress", "Done"],
            tracker.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("trackerChip"))
                .Select(b => b.Content as string));
        var knight = VisibleTexts(Row(window, "Mycelium Knight"));
        Assert.Equal(["Mycelium Knight", "220", "NOT YET", "0"], knight);
        Assert.Contains("AUG 9", VisibleTexts(Row(window, "Spore Crawler")));
        window.Close();
    }

    [AvaloniaFact]
    public void TheTable_SetsNumbersDatesAndLabelsInMono_AndNothingUnder11px()
    {
        var scene = ShowMobs();
        var tracker = Tracker(scene.Window);
        var texts = tracker.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).ToList();

        Assert.All(texts, t => Assert.True(t.FontSize >= 11, $"\"{t.Text}\" is {t.FontSize}px"));
        foreach (var mono in new[] { "TRACKER", "NAME", "HP", "LAST WORKED", "CARDS", "220", "NOT YET", "AUG 9" })
        {
            var block = texts.First(t => t.Text == mono);
            Assert.Contains("IBM Plex Mono", block.FontFamily.ToString(), StringComparison.Ordinal);
        }

        // The number is right-aligned in its column.
        Assert.Equal(HorizontalAlignment.Right, texts.First(t => t.Text == "220").HorizontalAlignment);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheTracker_ShowsNoProgress_NoBarsRingsOrPercentages()
    {
        var scene = ShowMobs();
        var tracker = Tracker(scene.Window);

        Assert.Empty(tracker.GetVisualDescendants().OfType<ProgressBar>());
        Assert.DoesNotContain(VisibleTexts(tracker), t => t.Contains('%', StringComparison.Ordinal) || t.Contains(" of ", StringComparison.Ordinal));
        scene.Window.Close();
    }

    // ---- glyphs, chips, Show dropped, Add item ----------------------------------------------

    [AvaloniaFact]
    public void ClickingAnItemsGlyph_MovesItsStatusOn()
    {
        var scene = ShowMobs();
        var window = scene.Window;
        var glyph = Named<Button>(Row(window, "Mycelium Knight"), "StatusGlyph");
        Assert.Equal("Mycelium Knight: Planned", AutomationProperties.GetName(glyph));

        Click(window, glyph);

        var stored = scene.Sections.GetItems(scene.Seeded.Mobs.Id).Single(i => i.Title == "Mycelium Knight");
        Assert.Equal(ItemStatus.InProgress, stored.Status);
        Assert.Equal(
            "Mycelium Knight: In progress",
            AutomationProperties.GetName(Named<Button>(Row(window, "Mycelium Knight"), "StatusGlyph")));
        window.Close();
    }

    [AvaloniaFact]
    public void ClickingAChip_ShowsOnlyThatStatus()
    {
        var scene = ShowMobs();
        var window = scene.Window;

        Click(window, VisibleButton(Tracker(window), "Show Done"));

        Assert.Equal(["Puffcap"], RowTitles(window));
        window.Close();
    }

    [AvaloniaFact]
    public void ShowDropped_RevealsDroppedItems()
    {
        var scene = ShowMobs();
        var window = scene.Window;
        var puffcap = scene.Sections.GetItems(scene.Seeded.Mobs.Id).Single(i => i.Title == "Puffcap");
        scene.Sections.SetItemStatus(puffcap.Id, ItemStatus.Dropped);
        scene.Detail.Refresh();
        Render(window);
        Assert.Equal(["Spore Crawler", "Mycelium Knight"], RowTitles(window));

        Click(window, VisibleButton(Tracker(window), "Show dropped"));

        Assert.Equal(["Spore Crawler", "Mycelium Knight", "Puffcap"], RowTitles(window));
        Assert.False(Named<Button>(Row(window, "Puffcap"), "StatusGlyph").IsEffectivelyEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void TypingInAddItem_AndPressingEnter_AddsTheItemAtTheEnd()
    {
        var scene = ShowMobs();
        var window = scene.Window;
        var field = Named<TextBox>(Tracker(window), "AddItemField");
        Assert.Equal("Add item", field.PlaceholderText);
        Click(window, field);

        window.KeyTextInput("Lantern Moth");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, keySymbol: null);
        Render(window);

        Assert.Equal(["Spore Crawler", "Mycelium Knight", "Puffcap", "Lantern Moth"], RowTitles(window));
        Assert.True(string.IsNullOrEmpty(Named<TextBox>(Tracker(window), "AddItemField").Text));
        window.Close();
    }

    // ---- dragging -----------------------------------------------------------------------------

    /// <summary>
    /// A drag's platform half, as the Horizon's tests play it: the view's StartDrag seam hands this
    /// the payload, and the test plays the drag over the window through its raw drag events.
    /// </summary>
    private sealed class DragProbe
    {
        private TaskCompletionSource<DragDropEffects>? _loop;

        public DragProbe(Window window, Action<Func<PointerPressedEventArgs, IDataTransfer, DragDropEffects, Task<DragDropEffects>>> install)
        {
            install((_, payload, _) =>
            {
                Starts++;
                Payload = payload;
                _loop = new TaskCompletionSource<DragDropEffects>();
                return _loop.Task;
            });
            foreach (var routedEvent in new[] { DragDrop.DragEnterEvent, DragDrop.DragOverEvent, DragDrop.DropEvent })
            {
                window.AddHandler(routedEvent, (_, e) => Effect = e.DragEffects, RoutingStrategies.Bubble, handledEventsToo: true);
            }
        }

        public int Starts { get; private set; }

        public IDataTransfer? Payload { get; private set; }

        public DragDropEffects Effect { get; private set; }

        public DragDropEffects At(Window window, Point point, RawDragEventType type)
        {
            Effect = DragDropEffects.None;
            window.DragDrop(point, type, Assert.IsAssignableFrom<IDataTransfer>(Payload), DragDropEffects.Move, RawInputModifiers.None);
            Render(window);
            return Effect;
        }

        public void End(Window window, DragDropEffects effect)
        {
            Assert.NotNull(_loop);
            _loop.TrySetResult(effect);
            Render(window);
        }
    }

    /// <summary>Presses at a point in the control, then moves 10px down with the button held: one drag starts.</summary>
    private static Point StartDrag(Window window, DragProbe probe, Control control, double x)
    {
        var starts = probe.Starts;
        var press = control.TranslatePoint(new Point(x, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(press, MouseButton.Left);
        window.MouseMove(new Point(press.X, press.Y + 10), RawInputModifiers.LeftMouseButton);
        Render(window);
        Assert.Equal(starts + 1, probe.Starts);
        return press;
    }

    private static Point CentreOf(Window window, Control control)
        => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    [AvaloniaFact]
    public void DraggingARowOntoAnother_MovesItToThatPlace()
    {
        var scene = ShowMobs();
        var window = scene.Window;
        var probe = new DragProbe(window, start => Tracker(window).StartDrag = start);

        // Pressed in the row's own space, between the number and the date, away from its buttons.
        var puffcap = Row(window, "Puffcap");
        var press = StartDrag(window, probe, puffcap, puffcap.Bounds.Width - 200);
        var target = CentreOf(window, Row(window, "Spore Crawler"));
        Assert.Equal(DragDropEffects.Move, probe.At(window, target, RawDragEventType.DragEnter));
        Assert.Equal(DragDropEffects.Move, probe.At(window, target, RawDragEventType.Drop));
        probe.End(window, DragDropEffects.Move);
        window.MouseUp(press, MouseButton.Left);
        Render(window);

        Assert.Equal(["Puffcap", "Spore Crawler", "Mycelium Knight"], RowTitles(window));
        Assert.Equal(
            ["Puffcap", "Spore Crawler", "Mycelium Knight"],
            scene.Sections.GetItems(scene.Seeded.Mobs.Id).Select(i => i.Title));
        window.Close();
    }

    [AvaloniaFact]
    public void DraggingASectionInTheRail_ReordersIt_AndTheBoardTakesNoDrop()
    {
        var scene = Show();
        var window = scene.Window;
        var probe = new DragProbe(window, start => Workspace(window).StartRailDrag = start);

        var press = StartDrag(window, probe, RailEntry(window, "Mobs"), 20);
        Assert.Equal(DragDropEffects.None, probe.At(window, CentreOf(window, RailEntry(window, "Board")), RawDragEventType.DragEnter));
        Assert.Equal(DragDropEffects.Move, probe.At(window, CentreOf(window, RailEntry(window, "Areas")), RawDragEventType.DragOver));
        Assert.Equal(DragDropEffects.Move, probe.At(window, CentreOf(window, RailEntry(window, "Areas")), RawDragEventType.Drop));
        probe.End(window, DragDropEffects.Move);
        window.MouseUp(press, MouseButton.Left);
        Render(window);

        Assert.Equal(["Board", "Mobs", "Areas"], RailTitles(window));
        Assert.Equal(["Mobs", "Areas"], scene.Sections.GetSections(scene.Seeded.Overgrome.Id).Select(s => s.Title));
        window.Close();
    }

    [AvaloniaFact]
    public void TheBoardEntry_StartsNoDrag()
    {
        var scene = Show();
        var window = scene.Window;
        var probe = new DragProbe(window, start => Workspace(window).StartRailDrag = start);
        var board = RailEntry(window, "Board");
        var press = board.TranslatePoint(new Point(20, board.Bounds.Height / 2), window)!.Value;

        window.MouseDown(press, MouseButton.Left);
        window.MouseMove(new Point(press.X, press.Y + 10), RawInputModifiers.LeftMouseButton);
        window.MouseUp(new Point(press.X, press.Y + 10), MouseButton.Left);
        Render(window);

        Assert.Equal(0, probe.Starts);
        window.Close();
    }

    // ---- + Section ------------------------------------------------------------------------------

    [AvaloniaFact]
    public void PlusSection_OffersTrackerAndSequence_AndCreatesATrackerThatOpens()
    {
        var scene = Show();
        var window = scene.Window;
        Click(window, VisibleButton(Named<Border>(Workspace(window), "SectionRail"), "Add a section"));

        var popupTexts = PopupTexts(window);
        Assert.Contains("Tracker · Named items with a status", popupTexts);
        Assert.Contains("Sequence · Steps in order", popupTexts);
        Assert.Contains("Section name", popupTexts);
        Assert.Contains("Number label", popupTexts);

        PopupTextBox(window, "Section name").Text = "Weapons";
        PopupTextBox(window, "Number label").Text = "Dmg";
        Click(window, PopupButton(window, "Create section"));

        Assert.Equal(["Board", "Areas", "Mobs", "Weapons"], RailTitles(window));
        Assert.Contains("DMG", VisibleTexts(Tracker(window)));
        Assert.Contains("Weapons", VisibleTexts(Tracker(window)));
        Assert.Empty(PopupTexts(window));
        window.Close();
    }

    /// <summary>The open flyouts: the headless window shows them in its own overlay.</summary>
    private static IEnumerable<FlyoutPresenter> FlyoutPresenters(Window window)
        => window.GetVisualDescendants().OfType<FlyoutPresenter>().Where(p => p.IsEffectivelyVisible);

    private static List<string> PopupTexts(Window window)
        => [.. FlyoutPresenters(window).SelectMany(p => p.GetVisualDescendants().OfType<TextBlock>())
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!)];

    private static TextBox PopupTextBox(Window window, string name)
        => Assert.Single(
            FlyoutPresenters(window).SelectMany(p => p.GetVisualDescendants().OfType<TextBox>()),
            t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == name);

    private static Button PopupButton(Window window, string name)
        => Assert.Single(
            FlyoutPresenters(window).SelectMany(p => p.GetVisualDescendants().OfType<Button>()),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);

    // ---- the rail's menu --------------------------------------------------------------------------

    private static List<string> MenuHeaders(ContextMenu menu)
        => [.. menu.Items.OfType<MenuItem>().Where(m => m.IsVisible).Select(m => m.Header as string ?? string.Empty)];

    [AvaloniaFact]
    public void ASectionsMenu_OffersRenameEditLabelsAndDelete_AndTheBoardHasNone()
    {
        var scene = Show();
        var window = scene.Window;
        var mobs = RailEntry(window, "Mobs");
        var menu = Assert.IsType<ContextMenu>(mobs.ContextMenu);

        mobs.RaiseEvent(new ContextRequestedEventArgs());
        Render(window);
        Assert.True(menu.IsOpen);
        Assert.Equal(["Rename", "Edit labels", "Delete"], MenuHeaders(menu));
        menu.Close();
        Render(window);

        var board = RailEntry(window, "Board");
        var boardMenu = Assert.IsType<ContextMenu>(board.ContextMenu);
        board.RaiseEvent(new ContextRequestedEventArgs());
        Render(window);
        Assert.False(boardMenu.IsOpen);
        window.Close();
    }

    [AvaloniaFact]
    public void EditLabels_FromTheMenu_ChangesTheNumberHeading()
    {
        var scene = ShowMobs();
        var window = scene.Window;
        var mobs = RailEntry(window, "Mobs");
        var menu = Assert.IsType<ContextMenu>(mobs.ContextMenu);
        mobs.RaiseEvent(new ContextRequestedEventArgs());
        Render(window);
        var edit = Assert.Single(menu.Items.OfType<MenuItem>(), m => (m.Header as string) == "Edit labels");
        edit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
        Render(window);

        Assert.Contains("Edit labels", PopupTexts(window));
        var field = PopupTextBox(window, "Number label");
        Assert.Equal("HP", field.Text);
        field.Text = "Health";
        Click(window, PopupButton(window, "Save number label"));

        Assert.Contains("HEALTH", VisibleTexts(Tracker(window)));
        window.Close();
    }

    [AvaloniaFact]
    public void Delete_FromTheMenu_AsksInTheCopysWords_AndConfirmingRemovesTheSection()
    {
        var scene = ShowMobs();
        var window = scene.Window;
        var mobs = RailEntry(window, "Mobs");
        var menu = Assert.IsType<ContextMenu>(mobs.ContextMenu);
        mobs.RaiseEvent(new ContextRequestedEventArgs());
        Render(window);
        var delete = Assert.Single(menu.Items.OfType<MenuItem>(), m => (m.Header as string) == "Delete");
        delete.Command!.Execute(delete.CommandParameter);
        menu.Close();
        Render(window);

        var card = Named<Border>(Workspace(window), "ProjectConfirmationCard");
        Assert.True(card.IsEffectivelyVisible);
        Assert.Contains(
            "Delete 'Mobs'? Its 3 items go with it. Tasks linked to them stay, unlinked. Board cards stay.",
            VisibleTexts(card));
        Click(window, Named<Button>(card, "ProjectPromptConfirmButton"));

        Assert.Equal(["Board", "Areas"], RailTitles(window));
        Assert.True(Named<BoardView>(Workspace(window), "ProjectCenter").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void AnItemsMenu_OffersDelete_WhichAsksOnTheCard_AndConfirmingRemovesTheRow()
    {
        var scene = ShowMobs();
        var window = scene.Window;
        var row = Row(window, "Mycelium Knight");
        var menu = Assert.IsType<ContextMenu>(row.ContextMenu);
        row.RaiseEvent(new ContextRequestedEventArgs());
        Render(window);
        Assert.True(menu.IsOpen);
        Assert.Equal(["Delete"], MenuHeaders(menu));
        var delete = Assert.Single(menu.Items.OfType<MenuItem>());
        Assert.Equal("Delete item Mycelium Knight", AutomationProperties.GetName(delete));
        delete.Command!.Execute(delete.CommandParameter);
        menu.Close();
        Render(window);

        var card = Named<Border>(Workspace(window), "ProjectConfirmationCard");
        Assert.Contains(
            "Delete 'Mycelium Knight'? Tasks linked to it stay, unlinked. Attached cards stay on the Board.",
            VisibleTexts(card));
        Click(window, Named<Button>(card, "ProjectPromptConfirmButton"));

        Assert.Equal(["Spore Crawler", "Puffcap"], RowTitles(window));
        window.Close();
    }

    /// <summary>
    /// The card opens with focus on Keep, never on Delete: an Enter pressed (or held, its repeats
    /// arriving) as the card opens keeps the item.
    /// </summary>
    [AvaloniaFact]
    public void EnterPressedAsTheItemDeleteCardOpens_KeepsTheItem()
    {
        var scene = ShowMobs();
        var window = scene.Window;
        var row = Row(window, "Mycelium Knight");
        var menu = Assert.IsType<ContextMenu>(row.ContextMenu);
        row.RaiseEvent(new ContextRequestedEventArgs());
        Render(window);
        var delete = Assert.Single(menu.Items.OfType<MenuItem>());
        delete.Command!.Execute(delete.CommandParameter);
        menu.Close();
        Render(window);

        var card = Named<Border>(Workspace(window), "ProjectConfirmationCard");
        Assert.True(card.IsEffectivelyVisible);
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, keySymbol: null);
        Render(window);

        Assert.False(card.IsEffectivelyVisible);
        Assert.Equal(["Spore Crawler", "Mycelium Knight", "Puffcap"], RowTitles(window));
        window.Close();
    }

    // ---- the header at narrow widths (F4 fix round 1) -------------------------------------------

    private static Rect BoundsIn(Window window, Control control)
        => new(control.TranslatePoint(default, window)!.Value, control.Bounds.Size);

    [AvaloniaTheory]
    [InlineData(1100, 720)]
    [InlineData(1280, 800)]
    [InlineData(1440, 960)]
    public void TheHeader_KeepsTheTitleAndKindLabelClearOfTheFilterChips(int width, int height)
    {
        var scene = Show(width, height);
        var window = scene.Window;
        Click(window, RailEntry(window, "Mobs"));
        var tracker = Tracker(window);

        var title = BoundsIn(window, Named<TextBlock>(tracker, "TrackerTitle"));
        var label = BoundsIn(window, Named<TextBlock>(tracker, "TrackerKindLabel"));
        var chips = Named<Control>(tracker, "TrackerHeaderTools");
        var all = BoundsIn(window, VisibleButton(tracker, "Show All"));
        var showDropped = BoundsIn(window, Named<Button>(tracker, "ShowDroppedButton"));
        var centre = BoundsIn(window, tracker);

        Assert.False(label.Intersects(all), $"TRACKER {label} runs under All {all} at {width}");
        Assert.False(title.Intersects(all), $"the title {title} runs under All {all} at {width}");
        Assert.True(showDropped.Right <= centre.Right + 0.5, $"Show dropped {showDropped} leaves the centre {centre}");
        Assert.True(chips.IsEffectivelyVisible);
        window.Close();
    }

    /// <summary>
    /// The header re-decides beside or below whenever its width changes: chips beside the title at
    /// 1440, on their own row under it at 1100, and beside it again back at 1440.
    /// </summary>
    [AvaloniaFact]
    public void TheHeader_RedecidesBesideOrBelow_AsTheWindowNarrowsAndWidens()
    {
        var scene = Show(1440, 960);
        var window = scene.Window;
        Click(window, RailEntry(window, "Mobs"));

        AssertChipsBeside(window);

        window.Width = 1100;
        window.Height = 720;
        Render(window);
        var tracker = Tracker(window);
        var title = BoundsIn(window, Named<TextBlock>(tracker, "TrackerTitle"));
        var label = BoundsIn(window, Named<TextBlock>(tracker, "TrackerKindLabel"));
        var chips = BoundsIn(window, Named<Control>(tracker, "TrackerHeaderTools"));
        Assert.True(chips.Top >= Math.Max(title.Bottom, label.Bottom), $"the chips {chips} are not under the title {title} at 1100");
        Assert.False(chips.Intersects(title) || chips.Intersects(label), $"the chips {chips} overlap the title {title} at 1100");
        Assert.True(Math.Abs(chips.Left - title.Left) < 0.5, $"the chips {chips} do not start at the title's left edge {title}");

        window.Width = 1440;
        window.Height = 960;
        Render(window);

        AssertChipsBeside(window);
        window.Close();

        static void AssertChipsBeside(Window window)
        {
            var tracker = Tracker(window);
            var title = BoundsIn(window, Named<TextBlock>(tracker, "TrackerTitle"));
            var chips = BoundsIn(window, Named<Control>(tracker, "TrackerHeaderTools"));
            var header = BoundsIn(window, Assert.IsType<SectionHeaderPanel>(Named<Control>(tracker, "TrackerHeaderTools").Parent));
            Assert.True(chips.Top < title.Bottom && title.Top < chips.Bottom, $"the chips {chips} are not beside the title {title}");
            Assert.True(chips.Left > title.Right, $"the chips {chips} overlap the title {title}");
            Assert.True(Math.Abs(chips.Right - header.Right) < 0.5, $"the chips {chips} are not at the header's right end {header}");
        }
    }

    /// <summary>
    /// Arranged narrower than it was measured at (a parent that measures at one width and arranges
    /// at another), the header decides from the arranged width: the tools go under the title
    /// rather than right-aligned over it.
    /// </summary>
    [AvaloniaFact]
    public void TheHeaderPanel_ArrangedNarrowerThanMeasured_PutsTheToolsUnderTheTitle()
    {
        var title = new Border { Width = 300, Height = 30 };
        var tools = new Border { Width = 400, Height = 24 };
        var panel = new SectionHeaderPanel { Children = { title, tools } };

        panel.Measure(new Size(1000, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, 600, panel.DesiredSize.Height));

        Assert.Equal(new Rect(0, 0, 300, 30), title.Bounds);
        Assert.Equal(new Rect(0, 42, 400, 24), tools.Bounds);
    }
}
