using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The Board rendered (Slice A, Task A5): its stretching grid, the seeded Physics Bridge at
/// 1440×960, and a card's round trip through the File that keeps the Board where it was.
/// </summary>
public sealed class BoardUiTests
{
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

    private static BoardView Board(Window window)
        => Assert.Single(window.GetVisualDescendants().OfType<BoardView>(), v => v.IsEffectivelyVisible);

    private static T Named<T>(Control root, string name)
        where T : Control
        => Assert.Single(root.GetVisualDescendants().OfType<T>(), c => c.Name == name);

    /// <summary>The card buttons inside one of the Board's two regions, as laid out.</summary>
    private static List<Button> CardsIn(ItemsControl region)
        => region.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.Classes.Contains("boardCard"))
            .ToList();

    private static string TitleOf(Button card) => ((BoardCardViewModel)card.DataContext!).Title;

    // ---- StretchGridPanel ----------------------------------------------------------------

    /// <summary>Lays out <paramref name="count"/> children at <paramref name="width"/>, the panel's outer width.</summary>
    private static StretchGridPanel LaidOut(double width, int count = 9)
    {
        var panel = new StretchGridPanel();
        for (var i = 0; i < count; i++)
        {
            panel.Children.Add(new Border());
        }

        panel.Measure(new Size(width, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
        return panel;
    }

    [AvaloniaTheory]
    [InlineData(888, 4, 198)]
    [InlineData(728, 3, 216)]
    [InlineData(400, 1, 352)]
    public void TheGrid_FitsAsManyColumnsAsItCan_AndStretchesThem(double width, int columns, double cardWidth)
    {
        var panel = LaidOut(width);
        var bounds = panel.Children.Select(c => c.Bounds).ToList();

        Assert.Equal(columns, bounds.Select(b => b.X).Distinct().Count());
        Assert.All(bounds, b => Assert.Equal(cardWidth, b.Width, precision: 1));
        Assert.All(bounds, b => Assert.Equal(176, b.Height));

        // 24px on each side, 16px between columns and between rows.
        Assert.Equal(24, bounds.Min(b => b.X), precision: 1);
        Assert.Equal(width - 24, bounds.Max(b => b.Right), precision: 1);
        var rows = bounds.Select(b => b.Y).Distinct().Order().ToList();
        Assert.Equal(0, rows[0]);
        Assert.Equal(176 + 16, rows[1]);
        Assert.Equal((rows.Count * 176) + ((rows.Count - 1) * 16), panel.DesiredSize.Height);
    }

    [AvaloniaFact]
    public void TheGrid_WithNoChildren_TakesNoHeight()
    {
        var panel = LaidOut(888, count: 0);

        Assert.Equal(0, panel.DesiredSize.Height);
    }

    // ---- the seeded Board ----------------------------------------------------------------
#if DEBUG

    [AvaloniaFact]
    public void TheSeededPhysicsBridge_ShowsTwoPinnedCards_AndTheRestInTheGrid()
    {
        var shell = TestShell.Create();
        var seeded = BeBoosted.Desktop.Seeding.WorkspaceSeed.Populate(TestShell.ProjectServiceOf(shell));
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(seeded.PhysicsBridge.Id);
        Render(window);
        var board = Board(window);

        var pinnedRegion = Named<ItemsControl>(board, "PinnedCards");
        var gridRegion = Named<ItemsControl>(board, "BoardCards");
        Assert.Contains(
            board.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "PINNED");

        // As a set: the seed pins twice in a row, and the order between two equal clocks is not
        // what this test is about.
        var pinned = CardsIn(pinnedRegion);
        Assert.Equal(
            ["Final truss design", "Spec sheet v2"],
            pinned.Select(TitleOf).Order(StringComparer.Ordinal));
        var grid = CardsIn(gridRegion);
        Assert.Equal(
            ["Balsa supplier", "Glue cure times", "Grading rubric", "Gusset template", "Joint test",
                "Lab report outline", "Truss calculator"],
            grid.Select(TitleOf).Order(StringComparer.Ordinal));

        // The 888px center: four columns of about 198px, every card 176px tall.
        Assert.Equal(4, grid.Select(c => Math.Round(c.TranslatePoint(default, board)!.Value.X)).Distinct().Count());
        Assert.All(pinned.Concat(grid), c => Assert.Equal(198, c.Bounds.Width, precision: 0));
        Assert.All(pinned.Concat(grid), c => Assert.Equal(176, c.Bounds.Height, precision: 0));

        // The chips: All, then each File; the linked one keeps its badge.
        Assert.Contains(
            board.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "DRIVE");
        Assert.Contains(
            board.GetVisualDescendants().OfType<TextBox>(),
            t => t.IsEffectivelyVisible && t.PlaceholderText == "Search this project");
        window.Close();
    }
#endif

    // ---- open and back -------------------------------------------------------------------

    [AvaloniaFact]
    public void ACardOpensItsFile_AndBack_KeepsTheBoardsScrollChipAndQuery()
    {
        var shell = TestShell.Create();
        var service = TestShell.ProjectServiceOf(shell);
        shell.Projects.BoardSearchDelay = _ => Task.CompletedTask;
        var project = service.CreateProject("Physics Bridge");
        var reference = service.CreateFile(project.Id, "Reference", null);
        service.CreateFile(project.Id, "Photos", null);
        for (var i = 1; i <= 24; i++)
        {
            service.AddNote(reference.Id, $"Truss note {i}", $"Load case {i}.");
        }

        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(project.Id);
        Render(window);
        var board = Board(window);
        var vm = shell.Projects.Detail!.Board;
        vm.Chips.Single(c => c.Title == "Reference").SelectCommand.Execute(null);
        vm.SearchText = "truss";
        Render(window);
        var scroll = Named<ScrollViewer>(board, "BoardScroll");
        scroll.Offset = new Vector(0, 400);
        Render(window);
        Assert.Equal(400, scroll.Offset.Y);

        var card = CardsIn(Named<ItemsControl>(board, "BoardCards"))
            .First(c => c.TranslatePoint(default, scroll)!.Value.Y is >= 0 and < 400);
        var title = TitleOf(card);
        Click(window, card);

        Assert.True(shell.Projects.IsFileVisible);
        Assert.Equal(title, shell.Projects.FileDetail?.Selected?.Title);

        shell.Projects.CloseFileCommand.Execute(null);
        Render(window);

        Assert.Same(board, Board(window));
        Assert.Equal(400, Named<ScrollViewer>(board, "BoardScroll").Offset.Y);
        Assert.Equal("truss", vm.SearchText);
        Assert.True(vm.Chips.Single(c => c.Title == "Reference").IsSelected);
        Assert.Contains(
            board.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "24 CARDS MATCH");
        window.Close();
    }

    [AvaloniaFact]
    public void AFileWithNoCards_StaysReachable_FromItsChip()
    {
        var shell = TestShell.Create();
        var service = TestShell.ProjectServiceOf(shell);
        var project = service.CreateProject("Physics Bridge");
        service.CreateFile(project.Id, "Lab notes", null);
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(project.Id);
        Render(window);
        var board = Board(window);

        Assert.Contains(
            board.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "Nothing here yet. Add a document, link, note, or image.");
        var chip = Assert.Single(
            board.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Show cards in Lab notes");
        var menu = Assert.IsType<ContextMenu>(chip.ContextMenu);
        menu.Open(chip);
        Render(window);
        var open = Assert.Single(
            menu.Items.OfType<MenuItem>(),
            m => (m.Header as string) == "Open File");
        open.Command!.Execute(open.CommandParameter);

        Assert.Equal("Lab notes", shell.Projects.FileDetail?.Title);
        window.Close();
    }

    // ---- A6: menus, Add and the hover pin --------------------------------------------------

    private sealed record MenuScene(ShellViewModel Shell, Window Window, BoardView Board);

    /// <summary>Reference (a note, a link), Photos (empty) and a Drive-linked Lab Drive with one synced card.</summary>
    private static MenuScene ShowMenuScene()
    {
        var resources = new InMemoryResourceRepository();
        var shell = TestShell.Create(resources: resources);
        var service = TestShell.ProjectServiceOf(shell);
        var project = service.CreateProject("Physics Bridge");
        var reference = service.CreateFile(project.Id, "Reference", null);
        service.CreateFile(project.Id, "Photos", null);
        service.AddNote(reference.Id, "Truss notes", "Warren truss.");
        service.AddLink(reference.Id, "Truss calculator", "https://calc.example/truss");
        var drive = service.CreateLinkedFile(project.Id, "Lab Drive", "drive-folder");
        resources.Add(Resource.CreateFromDrive(
            drive.Id, "Load test results", "https://drive.example/d/load",
            new DriveItem("drive-item", "application/pdf", null, "Lab Drive"), null,
            new DateTimeOffset(TestShell.DesignDate.ToDateTime(new TimeOnly(9, 0)))));

        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(project.Id);
        Render(window);
        return new MenuScene(shell, window, Board(window));
    }

    private static Button CardNamed(BoardView board, string title)
        => Assert.Single(
            CardsIn(Named<ItemsControl>(board, "BoardCards")).Concat(CardsIn(Named<ItemsControl>(board, "PinnedCards"))),
            c => TitleOf(c) == title);

    private static Button ButtonNamed(BoardView board, string name)
        => Assert.Single(
            board.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);

    /// <summary>Opens a control's context menu and returns its visible items' headers.</summary>
    private static List<string> OpenMenu(Window window, Control owner)
    {
        var menu = Assert.IsType<ContextMenu>(owner.ContextMenu);
        menu.Open(owner);
        Render(window);
        var headers = menu.Items.OfType<MenuItem>()
            .Where(m => m.IsVisible)
            .Select(m => m.Header as string ?? string.Empty)
            .ToList();
        menu.Close();
        Render(window);
        return headers;
    }

    [AvaloniaFact]
    public void ACardsMenu_OffersOpenSource_OnALinkedCardOnly()
    {
        var scene = ShowMenuScene();

        Assert.Equal(
            ["Rename", "Pin", "Move to…", "Remove"],
            OpenMenu(scene.Window, CardNamed(scene.Board, "Truss notes")));
        Assert.Equal(
            ["Rename", "Pin", "Open source"],
            OpenMenu(scene.Window, CardNamed(scene.Board, "Load test results")));
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void AFileChipsMenu_OffersOpenFileRenameMoveFileToAndDelete()
    {
        var scene = ShowMenuScene();

        Assert.Equal(
            ["Open File", "Rename", "Move File to…", "Delete"],
            OpenMenu(scene.Window, ButtonNamed(scene.Board, "Show cards in Reference")));
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void RenameFromALinkedCardsMenu_OpensTheFlyout_WithTheSyncHint()
    {
        var scene = ShowMenuScene();
        var card = CardNamed(scene.Board, "Load test results");
        var menu = Assert.IsType<ContextMenu>(card.ContextMenu);
        menu.Open(card);
        Render(scene.Window);

        Assert.Single(menu.Items.OfType<MenuItem>(), m => (m.Header as string) == "Rename")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Render(scene.Window);

        var flyout = Assert.IsType<Flyout>(Avalonia.Controls.Primitives.FlyoutBase.GetAttachedFlyout(card));
        Assert.True(flyout.IsOpen);
        var content = Assert.IsAssignableFrom<Control>(flyout.Content);
        Assert.Contains(
            content.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible
                && t.Text == "Sync won't change this name. Clear it to use the name from Drive.");
        Assert.Contains(
            content.GetVisualDescendants().OfType<TextBox>(),
            t => t.Text == "Load test results");
        flyout.Hide();
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void Add_OnAll_AsksWhichFile_WithTheLinkedFileDisabled()
    {
        var scene = ShowMenuScene();
        var add = ButtonNamed(scene.Board, "Add to this project");
        Assert.True(add.IsEffectivelyEnabled);

        Click(scene.Window, add);

        var flyout = Assert.IsType<Flyout>(add.Flyout);
        Assert.True(flyout.IsOpen);
        var content = Assert.IsAssignableFrom<Control>(flyout.Content);
        Dispatcher.UIThread.RunJobs();
        TopLevel.GetTopLevel(content)?.CaptureRenderedFrame();
        var text = content.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text)
            .ToList();
        Assert.Contains("Add to which File?", text);
        Assert.Contains("Synced from Drive. Add files there.", text);
        Assert.Contains("New File…", text);
        var radios = content.GetVisualDescendants().OfType<RadioButton>()
            .ToDictionary(r => AutomationProperties.GetName(r) ?? string.Empty);
        Assert.True(radios["Add to Reference"].IsChecked);
        Assert.False(radios["Add to Lab Drive"].IsEnabled);
        Assert.Equal(
            ["Add a document", "Add a link", "Add a note", "Add an image"],
            content.GetVisualDescendants().OfType<Button>()
                .Where(b => b.IsEffectivelyVisible && b.Classes.Contains("addAction"))
                .Select(b => AutomationProperties.GetName(b)));
        flyout.Hide();
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void Add_IsDisabled_WhileALinkedFilesChipIsSelected()
    {
        var scene = ShowMenuScene();

        Click(scene.Window, ButtonNamed(scene.Board, "Show cards in Lab Drive"));

        Assert.False(ButtonNamed(scene.Board, "Add to this project").IsEffectivelyEnabled);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheChips_TakeTheHorizonChipsShape_NotAPill()
    {
        var scene = ShowMenuScene();
        var chip = ButtonNamed(scene.Board, "Show cards in Reference");

        Assert.Equal(28, chip.Bounds.Height);
        Assert.True(scene.Board.TryFindResource("RadiusButton", out var radius));
        Assert.Equal(radius, chip.CornerRadius);
        Assert.Equal(new Thickness(10, 0), chip.Padding);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ThePin_ShowsWhenPinned_AndOnHover()
    {
        var scene = ShowMenuScene();
        scene.Shell.Projects.Detail!.Board.Cards.Single(c => c.Title == "Truss notes").TogglePinCommand.Execute(null);
        Render(scene.Window);
        static Button PinOf(Button card)
            => Assert.Single(card.GetVisualDescendants().OfType<Button>(), b => b.Classes.Contains("cardPin"));
        var pinned = CardNamed(scene.Board, "Truss notes");
        var plain = CardNamed(scene.Board, "Truss calculator");
        Assert.Equal(1, PinOf(pinned).Opacity);
        Assert.Equal(0, PinOf(plain).Opacity);

        var centre = plain.TranslatePoint(new Point(plain.Bounds.Width / 2, plain.Bounds.Height / 2), scene.Window)!.Value;
        scene.Window.MouseMove(centre);
        Render(scene.Window);

        Assert.True(PinOf(plain).Opacity > 0);
        Assert.Equal("Pin Truss calculator", AutomationProperties.GetName(PinOf(plain)));
        Click(scene.Window, PinOf(plain));
        Assert.Contains(scene.Shell.Projects.Detail.Board.Pinned, c => c.Title == "Truss calculator");
        scene.Window.Close();
    }

    // ---- A7: the toolbar at narrow widths ------------------------------------------------

    /// <summary>The gap between the search field and what sits to its right.</summary>
    private const double ToolbarGutter = 14;

    private const string SearchPlaceholder = "Search this project";

    private sealed record ToolbarLayout(
        BoardView Board, Rect Search, Rect Add, List<Rect> Chips, Window Window, TextBlock Placeholder)
    {
        /// <summary>The center column the toolbar sits in, in the Board's coordinates.</summary>
        public Rect Center => new(0, 0, Board.Bounds.Width, Board.Bounds.Height);

        public bool ChipsOnFirstRow => Chips.All(c => c.Top < Search.Bottom && c.Bottom > Search.Top);

        public bool ChipsBelowFirstRow => Chips.All(c => c.Top >= Math.Max(Search.Bottom, Add.Bottom));

        /// <summary>The placeholder's whole text on one line, in the placeholder's own font.</summary>
        public double PlaceholderTextWidth
        {
            get
            {
                var probe = new TextBlock
                {
                    Text = Placeholder.Text,
                    FontFamily = Placeholder.FontFamily,
                    FontSize = Placeholder.FontSize,
                    FontWeight = Placeholder.FontWeight,
                    FontStyle = Placeholder.FontStyle,
                    FontStretch = Placeholder.FontStretch,
                    LetterSpacing = Placeholder.LetterSpacing,
                };
                probe.Measure(Size.Infinity);
                return probe.DesiredSize.Width;
            }
        }
    }

    /// <summary>
    /// The Board of a project with the seed's three Files (Reference, Photos, the Drive-linked
    /// Lab Drive) and any <paramref name="extraFiles"/>, in a window <paramref name="width"/> wide.
    /// </summary>
    private static ToolbarLayout ShowToolbar(double width, params string[] extraFiles)
    {
        var shell = TestShell.Create();
        var service = TestShell.ProjectServiceOf(shell);
        var project = service.CreateProject("Physics Bridge");
        service.CreateFile(project.Id, "Reference", null);
        service.CreateFile(project.Id, "Photos", null);
        service.CreateLinkedFile(project.Id, "Lab Drive", "drive-folder");
        foreach (var title in extraFiles)
        {
            service.CreateFile(project.Id, title, null);
        }

        var window = new MainWindow { DataContext = shell, Width = width, Height = 800 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(project.Id);
        var layout = Relayout(window, width);
        Assert.Equal(4 + extraFiles.Length, layout.Chips.Count);
        return layout;
    }

    /// <summary>Resizes the window, lays it out, and reads the toolbar back.</summary>
    private static ToolbarLayout Relayout(Window window, double width)
    {
        window.Width = width;
        Render(window);
        Render(window);
        var board = Board(window);

        Rect InBoard(Control control)
            => new(control.TranslatePoint(default, board)!.Value, control.Bounds.Size);

        var search = InBoard(Named<Control>(board, "BoardSearchBox"));
        var add = InBoard(Named<Button>(board, "BoardAddButton"));
        var chips = board.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.Classes.Contains("boardChip"))
            .Select(InBoard)
            .ToList();
        var placeholder = Assert.Single(
            Named<TextBox>(board, "BoardSearch").GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == SearchPlaceholder);
        return new ToolbarLayout(board, search, add, chips, window, placeholder);
    }

    private static void AssertEveryChipFullyVisible(ToolbarLayout layout)
    {
        Assert.All(layout.Chips, chip => Assert.True(
            layout.Center.Contains(chip),
            $"The chip at {chip} runs outside the center column {layout.Center}."));
        // No sideways scrolling: the only scroll viewer left is the one inside the search box's template.
        Assert.DoesNotContain(
            Named<Control>(layout.Board, "BoardToolbar").GetVisualDescendants().OfType<ScrollViewer>(),
            v => v.FindAncestorOfType<TextBox>() is null);
    }

    private static void AssertAddOnTheFirstRowAtTheRight(ToolbarLayout layout)
    {
        Assert.Equal(layout.Search.Center.Y, layout.Add.Center.Y, precision: 0);
        Assert.True(
            Math.Abs(layout.Center.Width - 24 - layout.Add.Right) < 0.5,
            $"Add ends at {layout.Add.Right} in a {layout.Center.Width}px center column (window {layout.Window.Width}).");
    }

    /// <summary>
    /// The placeholder's whole text fits inside the field: from where the template lays the
    /// placeholder out to the field's inner right edge (inside its right padding, where the
    /// clear button sits, and its border) there is room for every glyph.
    /// </summary>
    private static void AssertPlaceholderWhole(ToolbarLayout layout)
    {
        var box = Named<TextBox>(layout.Board, "BoardSearch");
        Assert.True(layout.Placeholder.IsEffectivelyVisible, "The placeholder is not showing.");
        var left = layout.Placeholder.TranslatePoint(default, box)!.Value.X;
        var room = box.Bounds.Width - box.Padding.Right - box.BorderThickness.Right - left;
        Assert.True(
            room >= layout.PlaceholderTextWidth - 0.5,
            $"The placeholder has {room}px inside a {box.Bounds.Width}px field for {layout.PlaceholderTextWidth}px of text.");
    }

    [AvaloniaFact]
    public void TheToolbar_WhereEverythingFits_IsOneRow_WithTheFullSearchField()
    {
        var layout = ShowToolbar(1440);

        Assert.Equal(240, layout.Search.Width, precision: 0);
        Assert.True(layout.ChipsOnFirstRow, "The chips left the search field's row.");
        AssertEveryChipFullyVisible(layout);
        AssertAddOnTheFirstRowAtTheRight(layout);
        AssertPlaceholderWhole(layout);
        layout.Window.Close();
    }

    /// <summary>
    /// Narrows the window a few pixels at a time to the last width that still keeps the chips on
    /// the search field's row: there the field has given way as far as it goes, and the whole
    /// placeholder still shows.
    /// </summary>
    [AvaloniaFact]
    public void TheToolbar_AtItsNarrowestOneRowWidth_ShrinksTheSearchField_NoFurtherThanItsPlaceholder()
    {
        var layout = ShowToolbar(1440);
        var window = layout.Window;
        double? narrowest = null;
        for (var width = 1440.0; width >= 1100; width -= 2)
        {
            if (!Relayout(window, width).ChipsOnFirstRow)
            {
                break;
            }

            narrowest = width;
        }

        Assert.NotNull(narrowest);
        // Back to that width: the controls are live, and the loop left them one step narrower.
        layout = Relayout(window, narrowest.Value);
        Assert.True(layout.ChipsOnFirstRow, "The chips left the search field's row.");
        Assert.InRange(layout.Search.Width, 0, 239);
        AssertPlaceholderWhole(layout);

        // And it gave way as far as it could: no wider than the placeholder's text, the field's
        // padding and border, and the 2px this loop steps by.
        var box = Named<TextBox>(layout.Board, "BoardSearch");
        var needed = layout.PlaceholderTextWidth + box.Padding.Left + box.Padding.Right
            + box.BorderThickness.Left + box.BorderThickness.Right;
        Assert.True(
            layout.Search.Width < Math.Ceiling(needed) + 2,
            $"The field stopped at {layout.Search.Width}px; its placeholder needs {needed}px.");
        AssertEveryChipFullyVisible(layout);
        AssertAddOnTheFirstRowAtTheRight(layout);
        window.Close();
    }

    /// <summary>
    /// The seed's three Files (All, Reference, Photos, Lab Drive with its badge) share the search
    /// field's row at 1280×800, with nothing between the last chip and Add but the gutter.
    /// </summary>
    [AvaloniaFact]
    public void TheToolbar_At1280_KeepsTheSeedsThreeFilesOnOneRow_WithAddAGutterFromTheLastChip()
    {
        var layout = ShowToolbar(1280);

        Assert.True(layout.ChipsOnFirstRow, "The chips left the search field's row.");
        Assert.Equal(ToolbarGutter, layout.Add.Left - layout.Chips.Max(c => c.Right), precision: 0);
        AssertPlaceholderWhole(layout);
        AssertEveryChipFullyVisible(layout);
        AssertAddOnTheFirstRowAtTheRight(layout);
        layout.Window.Close();
    }

    [AvaloniaTheory]
    [InlineData(1100)]
    [InlineData(1280, "Field notes", "Budget")]
    public void TheToolbar_WhenTheChipsCannotFit_WrapsThemUnderIt_AndTheSearchFieldFillsRowOneUpToAdd(
        double width, params string[] extraFiles)
    {
        var layout = ShowToolbar(width, extraFiles);

        Assert.True(layout.ChipsBelowFirstRow, "The chips did not move under the toolbar's first row.");
        Assert.Equal(24, layout.Search.Left, precision: 0);
        Assert.Equal(ToolbarGutter, layout.Add.Left - layout.Search.Right, precision: 0);
        AssertPlaceholderWhole(layout);
        AssertEveryChipFullyVisible(layout);
        AssertAddOnTheFirstRowAtTheRight(layout);
        layout.Window.Close();
    }

    // ---- B6: selecting cards, and the search field's one minimum ---------------------------

    private static void ClickWith(Window window, Control control, RawInputModifiers modifiers)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left, modifiers);
        window.MouseUp(centre, MouseButton.Left, modifiers);
        Render(window);
    }

    private static bool LooksSelected(BoardView board, Button card)
    {
        Assert.True(board.TryFindResource("BrushHighlighterLime", out var lime));
        var outline = Assert.Single(card.GetVisualDescendants().OfType<Border>(), b => b.Classes.Contains("cardOutline"));
        var check = Assert.Single(card.GetVisualDescendants().OfType<Control>(), c => c.Classes.Contains("cardCheck"));
        Assert.Equal(lime, outline.BorderBrush);
        var outlined = outline.IsEffectivelyVisible;
        Assert.Equal(outlined, check.IsEffectivelyVisible);
        return outlined;
    }

    private static bool ShowsText(BoardView board, string text)
        => board.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);

    [AvaloniaFact]
    public void CtrlClickSelects_ShiftClickExtends_EscapeClears_AndTheBarStandsInForAdd()
    {
        var scene = ShowMenuScene();
        var board = scene.Board;
        var order = CardsIn(Named<ItemsControl>(board, "BoardCards")).Select(TitleOf).ToList();
        Assert.Equal(3, order.Count);
        Assert.True(ButtonNamed(board, "Add to this project").IsEffectivelyVisible);

        ClickWith(scene.Window, CardNamed(board, order[0]), RawInputModifiers.Control);

        Assert.False(scene.Shell.Projects.IsFileVisible);
        Assert.True(LooksSelected(board, CardNamed(board, order[0])));
        Assert.False(LooksSelected(board, CardNamed(board, order[1])));
        Assert.True(ShowsText(board, "1 selected"));
        Assert.DoesNotContain(
            board.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Add to this project");
        Assert.True(ButtonNamed(board, "Move the selected cards").IsEffectivelyVisible);
        Assert.True(ButtonNamed(board, "Clear the selection").IsEffectivelyVisible);

        // Shift+click from the anchor to the third card in the grid's order takes all three.
        ClickWith(scene.Window, CardNamed(board, order[2]), RawInputModifiers.Shift);

        Assert.False(scene.Shell.Projects.IsFileVisible);
        Assert.True(ShowsText(board, "3 selected"));
        Assert.All(CardsIn(Named<ItemsControl>(board, "BoardCards")), c => Assert.True(LooksSelected(board, c)));

        // Ctrl+click again takes one out.
        ClickWith(scene.Window, CardNamed(board, "Truss notes"), RawInputModifiers.Control);
        Assert.True(ShowsText(board, "2 selected"));
        Assert.False(LooksSelected(board, CardNamed(board, "Truss notes")));

        scene.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Render(scene.Window);

        Assert.False(scene.Shell.Projects.Detail!.Board.HasSelection);
        Assert.All(CardsIn(Named<ItemsControl>(board, "BoardCards")), c => Assert.False(LooksSelected(board, c)));
        Assert.True(ButtonNamed(board, "Add to this project").IsEffectivelyVisible);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheSelectionBarsMoveTo_OpensTheCascade_WithThisProjectsFiles_AndAnotherProject()
    {
        var scene = ShowMenuScene();
        var board = scene.Board;
        ClickWith(scene.Window, CardNamed(board, "Truss notes"), RawInputModifiers.Control);
        var move = ButtonNamed(board, "Move the selected cards");

        Click(scene.Window, move);

        var flyout = Assert.IsType<MenuFlyout>(move.Flyout);
        Assert.True(flyout.IsOpen);
        var items = Assert.IsAssignableFrom<System.Collections.IEnumerable>(flyout.ItemsSource).OfType<BoardMoveTargetViewModel>().ToList();
        Assert.Equal(["THIS PROJECT", "Photos", string.Empty, "Another project…"], items.Select(i => i.IsSeparator ? string.Empty : i.Title));
        flyout.Hide();
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void MoveFileTo_OpensTheProjectPicker_WithAreaHeadings_AndPausedTagged()
    {
        var scene = ShowMenuScene();
        var service = TestShell.ProjectServiceOf(scene.Shell);
        var personal = service.CreateArea("Personal");
        var kite = service.CreateProject("Kite Build", personal.Id);
        service.SetProjectStatus(kite.Id, ProjectStatus.Paused);
        service.CreateProject("Choir Tour", personal.Id);
        var chip = ButtonNamed(scene.Board, "Show cards in Photos");
        var menu = Assert.IsType<ContextMenu>(chip.ContextMenu);

        // Asked for as the owner asks (a context request), so the menu reads its picker as it opens.
        chip.RaiseEvent(new ContextRequestedEventArgs());
        Render(scene.Window);
        Assert.True(menu.IsOpen);
        var move = Assert.Single(menu.Items.OfType<MenuItem>(), m => (m.Header as string) == "Move File to…");
        Assert.True(move.IsEffectivelyEnabled);

        move.IsSubMenuOpen = true;
        Render(scene.Window);

        var entries = Enumerable.Range(0, move.ItemCount)
            .Select(i => Assert.IsType<MenuItem>(move.ContainerFromIndex(i)))
            .ToList();
        var texts = entries.Select(e => string.Join(
            " ",
            e.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
                .OrderBy(t => t.TranslatePoint(default, e)!.Value.X)
                .Select(t => t.Text)))
            .ToList();
        Assert.Equal(["PERSONAL", "Choir Tour", "Kite Build PAUSED"], texts);
        Assert.False(entries[0].IsEffectivelyEnabled);
        Assert.True(entries[1].IsEffectivelyEnabled);
        menu.Close();
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ACardsMenu_AskedForByTheOwner_ReadsItsMoveTargets_AndOffersMoveTo()
    {
        var scene = ShowMenuScene();
        var card = CardNamed(scene.Board, "Truss notes");
        var menu = Assert.IsType<ContextMenu>(card.ContextMenu);

        card.RaiseEvent(new ContextRequestedEventArgs());
        Render(scene.Window);

        Assert.True(menu.IsOpen);
        var move = Assert.Single(menu.Items.OfType<MenuItem>(), m => (m.Header as string) == "Move to…");
        Assert.True(move.IsEffectivelyEnabled);
        Assert.Equal(
            ["THIS PROJECT", "Photos", string.Empty, "Another project…"],
            ((BoardCardViewModel)card.DataContext!).MoveTargets.Select(t => t.IsSeparator ? string.Empty : t.Title));
        menu.Close();
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void NewFileInAMoveMenu_AsksForTheFilesName_ByTheSelectionBar()
    {
        var scene = ShowMenuScene();
        TestShell.ProjectServiceOf(scene.Shell).CreateProject("Garden Plan");
        var board = scene.Shell.Projects.Detail!.Board;
        ClickWith(scene.Window, CardNamed(scene.Board, "Truss notes"), RawInputModifiers.Control);
        board.PrepareSelectionMenu();
        var garden = Assert.Single(
            Assert.Single(board.SelectionMoveTargets, t => t.Title == "Another project…").Children,
            t => t.Title == "Garden Plan");

        Assert.Single(garden.Children, t => t.Title == "New File…").MoveCommand.Execute(null);
        Render(scene.Window);

        var flyout = Assert.IsType<Flyout>(
            Avalonia.Controls.Primitives.FlyoutBase.GetAttachedFlyout(Named<Panel>(scene.Board, "BoardToolbarEnd")));
        Assert.True(flyout.IsOpen);
        var content = Assert.IsAssignableFrom<Control>(flyout.Content);
        Assert.Contains(content.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "New File");
        flyout.Hide();
        Render(scene.Window);
        Assert.False(board.IsNamingMoveFile);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void Frame06sHeader_OffersMoveFileTo_BesideRenameAndDelete_WithTheProjectPicker()
    {
        var scene = ShowMenuScene();
        TestShell.ProjectServiceOf(scene.Shell).CreateProject("Garden Plan");
        scene.Shell.Projects.Detail!.Board.Chips.Single(c => c.Title == "Photos").OpenFileCommand.Execute(null);
        Render(scene.Window);
        var projects = Assert.Single(scene.Window.GetVisualDescendants().OfType<ProjectsView>(), v => v.IsEffectivelyVisible);
        var move = Assert.Single(
            projects.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Move File Photos to another project");
        var actions = Assert.IsAssignableFrom<Panel>(move.Parent);
        var names = actions.Children.OfType<Button>().Where(b => b.IsVisible).Select(b => b.Content as string).ToList();
        Assert.Equal(["Move File to…", "Rename", "Delete"], names.Skip(names.Count - 3));

        Click(scene.Window, move);

        var flyout = Assert.IsType<MenuFlyout>(move.Flyout);
        Assert.True(flyout.IsOpen);
        Assert.Equal(
            ["NO AREA", "Garden Plan"],
            Assert.IsAssignableFrom<System.Collections.IEnumerable>(flyout.ItemsSource)
                .OfType<BoardMoveTargetViewModel>().Select(t => t.Title));
        flyout.Hide();
        scene.Window.Close();
    }

    /// <summary>The search field, the chips and Add as laid out now, whatever the field holds.</summary>
    private static (Rect Search, List<Rect> Chips, double Minimum) ToolbarNow(Window window)
    {
        Render(window);
        Render(window);
        var board = Board(window);

        Rect InBoard(Control control)
            => new(control.TranslatePoint(default, board)!.Value, control.Bounds.Size);

        var chips = board.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.Classes.Contains("boardChip"))
            .Select(InBoard)
            .ToList();
        return (InBoard(Named<Control>(board, "BoardSearchBox")), chips,
            Named<BoardToolbarPanel>(board, "BoardToolbar").MinSearchWidth);
    }

    /// <summary>
    /// The owner's ruling: the field's minimum is one constant, the measured 174px, and typing
    /// does not change it. At the narrowest width that keeps the chips on the field's row,
    /// typing leaves the rows and the field's width exactly as they were.
    /// </summary>
    [AvaloniaFact]
    public void TheSearchFieldsMinimum_IsOneConstant_SoTypingAtTheThresholdRearrangesNothing()
    {
        var layout = ShowToolbar(1440);
        var window = layout.Window;
        double? narrowest = null;
        for (var width = 1440.0; width >= 1100; width -= 1)
        {
            if (!Relayout(window, width).ChipsOnFirstRow)
            {
                break;
            }

            narrowest = width;
        }

        Assert.NotNull(narrowest);
        layout = Relayout(window, narrowest.Value);
        var before = ToolbarNow(window);
        Assert.Equal(174, before.Minimum);

        Named<TextBox>(layout.Board, "BoardSearch").Text = "truss load";
        var typed = ToolbarNow(window);

        Assert.Equal(174, typed.Minimum);
        Assert.Equal(before.Search, typed.Search);
        Assert.Equal(before.Chips, typed.Chips);
        window.Close();
    }
}
