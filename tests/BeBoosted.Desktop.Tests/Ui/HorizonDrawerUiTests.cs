using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;
using Microsoft.Data.Sqlite;
using Shape = Avalonia.Controls.Shapes.Shape;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The Horizon drawer as the window renders it (Task G2): the chip in the Calendar header,
/// the shortcut, eight week rows with one line per deadline, the lime current week, the
/// empty states, the editor, Escape, the shared scrim, focus and accessible names. Today is
/// Wednesday 4 November 2026, ISO week 45 (Mon 2 – Sun 8 November); the clock reads 14:10.
/// Setup goes through view-model entry points; every action under test is a real click or
/// key press, and every assertion reads what the window shows.
/// </summary>
public sealed class HorizonDrawerUiTests
{
    private static readonly DateOnly Today = new(2026, 11, 4);
    private static readonly DateOnly ThisMonday = new(2026, 11, 2);

    private static readonly Color Lime = Color.Parse("#C8F24A");
    private static readonly Color Graphite = Color.Parse("#20231F");
    private static readonly Color PencilGray = Color.Parse("#73776E");
    private static readonly Color Graphite55 = Color.Parse("#8C20231F");

    /// <summary>The data the window is built over; seeded before the shell exists.</summary>
    private sealed class Seed
    {
        public FakeClock Clock { get; } = new(Today);

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryProjectRepository Projects { get; } = new();

        public Project AddProject(string name)
        {
            var project = Project.Create(name, "#7B8FA6", Clock.Now);
            Projects.Add(project);
            return project;
        }

        public TaskItem Deadline(string title, DateOnly deadline, Project? project = null, int? minutes = null)
        {
            var task = TaskItem.Create(
                title, Clock.Now,
                estimatedDuration: minutes is { } m ? TimeSpan.FromMinutes(m) : null,
                deadline: deadline,
                projectId: project?.Id);
            Tasks.Add(task);
            return task;
        }

        public void Session(TaskItem task, DateOnly date, int startHour, int minutes)
        {
            var start = new TimeOnly(startHour, 0);
            Blocks.Add(CalendarBlock.CreateTaskSession(task.Id, date, start, start.AddMinutes(minutes), Clock.Now));
        }
    }

    /// <summary>
    /// The window over seeded data, in en-US. Disposing closes the window, pass or fail, and
    /// restores the culture. The scene owns both from the moment it takes them, so a setup
    /// that throws partway gives back the culture and closes any window it had opened.
    /// </summary>
    private sealed class Scene : IDisposable
    {
        private readonly CultureInfo _previousCulture;
        private readonly MainWindow? _window;

        /// <param name="notes">The session-note store over the seeded blocks; the doubles' own when left out.</param>
        public Scene(
            Action<Seed>? seed = null,
            CalendarViewKind view = CalendarViewKind.Week,
            int width = 1440,
            int height = 960,
            Func<Seed, ISessionNoteRepository>? notes = null)
        {
            _previousCulture = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                Data = new Seed();
                seed?.Invoke(Data);
                Shell = TestShell.Create(
                    tasks: Data.Tasks, blocks: Data.Blocks, projects: Data.Projects, clock: Data.Clock,
                    notes: notes?.Invoke(Data));
                Shell.Calendar.ViewKind = view;
                _window = new MainWindow { DataContext = Shell, Width = width, Height = height };
                _window.Show();
                Render(_window);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public Seed Data { get; }

        public ShellViewModel Shell { get; }

        public MainWindow Window => _window ?? throw new InvalidOperationException("The scene has no window.");

        public void Dispose()
        {
            _window?.Close();
            CultureInfo.CurrentCulture = _previousCulture;
        }
    }

    /// <summary>
    /// The mockup's data: a deadline covered in part in the current week, deadlines in later
    /// weeks and empty weeks, plus a pair on adjacent weekdays (WK 47) and a pair on the same
    /// day (WK 50). Six deadlines.
    /// </summary>
    private static void MockupData(Seed s)
    {
        var thesis = s.AddProject("Thesis");
        var deca = s.AddProject("DECA");
        var schoolwork = s.AddProject("Schoolwork");

        // 5 h of work due Friday, 3 h of it scheduled: underfunded inside 14 days.
        var draft = s.Deadline("Draft §2.1", new DateOnly(2026, 11, 6), thesis, minutes: 300);
        s.Session(draft, Today, 16, 90);
        s.Session(draft, Today.AddDays(1), 9, 90);

        s.Deadline("DECA regionals deck", new DateOnly(2026, 11, 10), deca);
        s.Deadline("Problem set 7", new DateOnly(2026, 11, 18), schoolwork);
        s.Deadline("Lab report 3", new DateOnly(2026, 11, 19), schoolwork);
        s.Deadline("Scholarship essay", new DateOnly(2026, 12, 8));
        s.Deadline("Recommendation letters", new DateOnly(2026, 12, 8));
    }

    /// <summary>Three deadlines in every week, so the drawer has to scroll at 1100×720.</summary>
    private static void Crowded(Seed s)
    {
        for (var week = 0; week < 8; week++)
        {
            for (var day = 0; day < 3; day++)
            {
                s.Deadline($"Week {week + 1} task {day + 1}", ThisMonday.AddDays((week * 7) + 2 + (day * 2)), minutes: 60);
            }
        }
    }

    // ---- rendering and lookup ----------------------------------------------------------

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
    }

    private static IEnumerable<T> Visible<T>(Visual root) where T : Visual
        => root.GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);

    private static T In<T>(Visual root, string name) where T : Control
        => Visible<T>(root).Single(control => control.Name == name);

    private static ToggleButton Chip(Window window) => In<ToggleButton>(window, "HorizonChip");

    private static string? ChipText(ToggleButton chip) => Visible<TextBlock>(chip).Single().Text;

    private static Border Drawer(Window window)
        => window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "HorizonDrawer");

    private static Border InboxDrawer(Window window)
        => window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "InboxDrawer");

    private static bool DrawerShows(Window window) => Drawer(window).IsEffectivelyVisible;

    private static List<Control> WeekRows(Window window)
        => [.. Visible<Control>(window).Where(control => control.Name == "WeekRow")];

    private static Control WeekRow(Window window, int isoWeek)
        => WeekRows(window).Single(row => row.DataContext is HorizonWeekViewModel week && week.IsoWeek == isoWeek);

    private static List<Control> Lines(Visual root)
        => [.. Visible<Control>(root).Where(control => control.Name == "DeadlineLine")];

    private static Control Line(Window window, string title)
        => Lines(window).Single(line => line.DataContext is HorizonDeadlineViewModel deadline && deadline.Title == title);

    private static Button Title(Window window, string title) => In<Button>(Line(window, title), "DeadlineTitle");

    private static Rect BoundsIn(Visual visual, Visual host)
        => new(visual.TranslatePoint(default, host)!.Value, visual.Bounds.Size);

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    private static string PeerName(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    private static IInputElement? Focused(Window window) => window.FocusManager?.GetFocusedElement();

    private static Control SectionHost(Window window) => In<ContentControl>(window, "SectionHost");

    private static bool InEditor(IInputElement? focused)
        => focused is Visual visual && visual.FindAncestorOfType<WholeTaskEditorView>(includeSelf: true) is not null;

    /// <summary>The sort's left card: the overlay's first choice, and a control inside it.</summary>
    private static Button SortCard(Window window) => In<Button>(Visible<PrioritySortView>(window).Single(), "LeftCardButton");

    private static double SmallTextSize(Window window)
        => Assert.IsType<double>(window.FindResource("TextSizeSmall"));

    // ---- input ---------------------------------------------------------------------------

    /// <summary>A real press and release over the control's centre.</summary>
    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.NotNull(centre);
        window.MouseDown(centre.Value, MouseButton.Left);
        window.MouseUp(centre.Value, MouseButton.Left);
        Render(window);
    }

    private static void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var physical = key switch
        {
            Key.Escape => PhysicalKey.Escape,
            Key.H => PhysicalKey.H,
            _ => PhysicalKey.None,
        };
        window.KeyPress(key, modifiers, physical, keySymbol: null);
        Render(window);
    }

    /// <summary>Opens the Horizon the way a person does: a click on the header chip.</summary>
    private static void Open(Scene scene)
    {
        Click(scene.Window, Chip(scene.Window));
        Assert.True(DrawerShows(scene.Window), "the chip opened the drawer");
    }

    // ---- the chip ------------------------------------------------------------------------

    [AvaloniaFact]
    public void TheChip_ShowsItsTextOnTodayAndOnWeek_OpensTheDrawerOnAClick_AndClosesItOnTheNext()
    {
        using var scene = new Scene(MockupData, CalendarViewKind.Today);
        var window = scene.Window;

        var chip = Chip(window);
        Assert.Equal("Wk 45 · 6 deadlines", ChipText(chip));
        Assert.Contains("IBM Plex Mono", Visible<TextBlock>(chip).Single().FontFamily.ToString(), StringComparison.Ordinal);
        Assert.False(DrawerShows(window));
        Assert.False(chip.IsChecked);

        // In the header's right-hand group, before New task.
        var newTask = In<Button>(window, "NewTaskButton");
        Assert.Same(newTask.GetVisualParent(), chip.GetVisualParent());
        Assert.True(BoundsIn(chip, window).Right <= BoundsIn(newTask, window).Left, "the chip sits before New task");

        Click(window, chip);
        Assert.True(scene.Shell.IsHorizonOpen);
        Assert.True(DrawerShows(window));
        Assert.True(Chip(window).IsChecked);

        Click(window, Chip(window));
        Assert.False(scene.Shell.IsHorizonOpen);
        Assert.False(DrawerShows(window));
        Assert.False(Chip(window).IsChecked);

        // The same chip on the Week.
        Click(window, Visible<RadioButton>(window).Single(r => PeerName(r) == "Week view"));
        Assert.Equal(CalendarViewKind.Week, scene.Shell.Calendar.ViewKind);
        Assert.Equal("Wk 45 · 6 deadlines", ChipText(Chip(window)));
        Click(window, Chip(window));
        Assert.True(DrawerShows(window));
        Assert.True(Chip(window).IsChecked);
    }

    [AvaloniaFact]
    public void TheChip_FollowsTheVisibleWeek_AndTheCount()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;

        Click(window, Visible<Button>(window).Single(b => PeerName(b) == "Next"));

        // WK 46 onwards: the Draft §2.1 deadline in WK 45 has dropped out.
        Assert.Equal("Wk 46 · 5 deadlines", ChipText(Chip(window)));
        Assert.Equal("Open the Horizon, 5 deadlines", PeerName(Chip(window)));
    }

    [AvaloniaFact]
    public void CtrlShiftH_TogglesTheDrawer_AsDoesTheMetaForm_AndTheChipFollows()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;

        Press(window, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.True(DrawerShows(window));
        Assert.True(Chip(window).IsChecked);

        Press(window, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.False(DrawerShows(window));
        Assert.False(Chip(window).IsChecked);

        Press(window, Key.H, RawInputModifiers.Meta | RawInputModifiers.Shift);
        Assert.True(DrawerShows(window));
        Press(window, Key.H, RawInputModifiers.Meta | RawInputModifiers.Shift);
        Assert.False(DrawerShows(window));
    }

    [AvaloniaFact]
    public void CtrlShiftH_FromTheComposer_TogglesTheDrawer_AndTypesNothing()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        var composer = In<TextBox>(window, "ComposerInput");
        Click(window, composer);
        Assert.Same(composer, Focused(window));

        Press(window, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.True(DrawerShows(window));
        Assert.True(string.IsNullOrEmpty(composer.Text), $"the composer reads '{composer.Text}'");

        Click(window, composer);
        Assert.Same(composer, Focused(window));
        Press(window, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.False(DrawerShows(window));
        Assert.True(string.IsNullOrEmpty(composer.Text), $"the composer reads '{composer.Text}'");
    }

    [AvaloniaFact]
    public void CtrlShiftH_FromTheInboxCaptureBox_TogglesTheDrawer_AndTypesNothing()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Click(window, In<ToggleButton>(window, "InboxRailToggle"));
        var capture = In<TextBox>(window, "CaptureBox");
        Assert.Same(capture, Focused(window));

        Press(window, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.True(DrawerShows(window));
        Assert.True(InboxDrawer(window).IsEffectivelyVisible, "the Inbox stays open beside it");
        Assert.True(string.IsNullOrEmpty(capture.Text), $"the capture box reads '{capture.Text}'");

        Click(window, capture);
        Assert.Same(capture, Focused(window));
        Press(window, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.False(DrawerShows(window));
        Assert.True(string.IsNullOrEmpty(capture.Text), $"the capture box reads '{capture.Text}'");
    }

    // ---- the editor and the sorts cover the Horizon --------------------------------------

    [AvaloniaFact]
    public void CtrlShiftH_InsideTheEditor_LeavesTheHorizonClosed_AndFocusAndTheEditorWhereTheyWere()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Click(window, In<Button>(window, "NewTaskButton"));
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.True(InEditor(Focused(window)), "the editor took focus");

        Press(window, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);

        Assert.False(scene.Shell.IsHorizonOpen);
        Assert.False(DrawerShows(window));
        Assert.True(InEditor(Focused(window)), $"focus left the editor for {Focused(window)}");
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
    }

    [AvaloniaFact]
    public void CtrlShiftH_InsideAnEditorOpenedFromTheHorizon_LeavesTheHorizonOpen_AndFocusAndTheEditorWhereTheyWere()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        Click(window, Title(window, "Lab report 3"));
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.True(InEditor(Focused(window)), "the editor took focus");

        Press(window, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);

        Assert.True(scene.Shell.IsHorizonOpen);
        Assert.True(DrawerShows(window));
        Assert.True(InEditor(Focused(window)), $"focus left the editor for {Focused(window)}");
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
    }

    [AvaloniaFact]
    public void CtrlShiftH_UnderTheTaskSort_LeavesTheHorizonClosed_AndFocusAndTheSortWhereTheyWere()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        scene.Shell.StartPrioritySortCommand.Execute(null);
        Render(window);
        var sort = Assert.IsType<PrioritySortViewModel>(scene.Shell.ActiveSort);
        var card = SortCard(window);
        Assert.True(card.Focus());
        Render(window);

        Press(window, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);

        Assert.False(scene.Shell.IsHorizonOpen);
        Assert.False(DrawerShows(window));
        Assert.Same(card, Focused(window));
        Assert.Same(sort, scene.Shell.ActiveSort);
        Assert.False(Chip(window).IsEffectivelyEnabled, "the chip under the sort is disabled");

        Press(window, Key.Escape);
        Assert.Null(scene.Shell.ActiveSort);
        Assert.True(Chip(window).IsEffectivelyEnabled, "the chip is enabled once the sort closes");
    }

    [AvaloniaFact]
    public void CtrlShiftH_UnderTheProjectSort_LeavesTheHorizonClosed_AndFocusAndTheSortWhereTheyWere()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        scene.Shell.StartProjectSortCommand.Execute(null);
        Render(window);
        var sort = Assert.IsType<ProjectSortViewModel>(scene.Shell.ActiveProjectSort);
        var card = SortCard(window);
        Assert.True(card.Focus());
        Render(window);

        Press(window, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);

        Assert.False(scene.Shell.IsHorizonOpen);
        Assert.False(DrawerShows(window));
        Assert.Same(card, Focused(window));
        Assert.Same(sort, scene.Shell.ActiveProjectSort);
        Assert.False(Chip(window).IsEffectivelyEnabled, "the chip under the sort is disabled");

        Press(window, Key.Escape);
        Assert.Null(scene.Shell.ActiveProjectSort);
        Assert.True(Chip(window).IsEffectivelyEnabled, "the chip is enabled once the sort closes");
    }

    [AvaloniaFact]
    public void TheChip_IsDisabledWhileTheEditorIsOpen_AndTheChipAndTheShortcutWorkAgainOnceItCloses()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Assert.True(Chip(window).IsEffectivelyEnabled);

        Click(window, In<Button>(window, "NewTaskButton"));
        Assert.NotNull(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.False(Chip(window).IsEffectivelyEnabled, "the chip under the editor is disabled");

        Press(window, Key.Escape);
        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.True(Chip(window).IsEffectivelyEnabled, "the chip is enabled once the editor closes");

        Press(window, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.True(DrawerShows(window));
        Assert.True(Chip(window).IsChecked);
    }

    // ---- the drawer and its header ------------------------------------------------------

    [AvaloniaFact]
    public void TheHeader_ReadsHorizon_RepeatsTheChipTextAsAPlainLabel_AndItsCloseButtonCloses()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var drawer = Drawer(window);

        Assert.Contains(Visible<TextBlock>(drawer), t => t.Text == "Horizon");
        var label = In<Border>(drawer, "HorizonHeaderChip");
        var labelText = Visible<TextBlock>(label).Single();
        Assert.Equal("Wk 45 · 6 deadlines", labelText.Text);
        Assert.Contains("IBM Plex Mono", labelText.FontFamily.ToString(), StringComparison.Ordinal);
        Assert.Empty(label.GetVisualAncestors().OfType<Button>());
        Assert.True(label.BorderThickness.Left > 0, "a bordered label");

        Click(window, In<Button>(drawer, "HorizonCloseButton"));
        Assert.False(scene.Shell.IsHorizonOpen);
        Assert.False(DrawerShows(window));
        // Opened by the chip's own click, closed by another control: the chip follows.
        Assert.False(Chip(window).IsChecked);
    }

    [AvaloniaFact]
    public void TheDrawer_SitsTopRight_440Wide_AtTheInboxsHeight_AndEndsAboveTheComposer()
    {
        using var scene = new Scene(Crowded, CalendarViewKind.Week, 1100, 720);
        var window = scene.Window;
        scene.Shell.IsInboxOpen = true;
        Render(window);
        Open(scene);

        var horizon = BoundsIn(Drawer(window), window);
        var inbox = BoundsIn(InboxDrawer(window), window);
        Assert.Equal(440, horizon.Width, 0.5);
        Assert.Equal(inbox.Top, horizon.Top, 0.5);
        // The Inbox's left margin from the rail's edge, mirrored on the right-hand side. The
        // rail ends where the section begins.
        Assert.Equal(1100, window.Bounds.Width, 0.5);
        var railEdge = BoundsIn(SectionHost(window), window).Left;
        Assert.Equal(inbox.Left - railEdge, window.Bounds.Width - horizon.Right, 0.5);
        // The drawer ends where the surface does, above the composer, which stays usable.
        var composer = BoundsIn(In<Border>(window, "ComposerStrip"), window);
        Assert.True(horizon.Bottom <= composer.Top, $"the drawer ends at {horizon.Bottom}, the composer starts at {composer.Top}");

        // Both drawers at the minimum size: side by side, apart. This records today's layout,
        // not a requirement: the spec would accept an overlap, as long as Escape closes the
        // Horizon first. Relax it if a change the spec allows makes them meet.
        Assert.False(horizon.Intersects(inbox), $"Horizon {horizon} and Inbox {inbox} overlap");

        // The content scrolls vertically inside the drawer and never sideways.
        var scroller = In<ScrollViewer>(Drawer(window), "HorizonScroll");
        Assert.Equal(ScrollBarVisibility.Disabled, scroller.HorizontalScrollBarVisibility);
        Assert.True(scroller.Extent.Height > scroller.Viewport.Height, "the eight weeks scroll");
        Assert.True(scroller.Extent.Width <= scroller.Viewport.Width + 0.5, "nothing runs past the drawer sideways");
    }

    // ---- week rows ------------------------------------------------------------------------

    [AvaloniaFact]
    public void EightWeekRows_CarryTheirMonoLabels()
    {
        using var scene = new Scene(MockupData);
        Open(scene);

        var rows = WeekRows(scene.Window);
        Assert.Equal(
            [
                "WK 45 · Nov 2–8", "WK 46 · Nov 9–15", "WK 47 · Nov 16–22", "WK 48 · Nov 23–29",
                "WK 49 · Nov 30–Dec 6", "WK 50 · Dec 7–13", "WK 51 · Dec 14–20", "WK 52 · Dec 21–27",
            ],
            rows.Select(row => In<TextBlock>(row, "WeekLabelText").Text));
        Assert.All(rows, row => Assert.Contains(
            "IBM Plex Mono", In<TextBlock>(row, "WeekLabelText").FontFamily.ToString(), StringComparison.Ordinal));

        // Each label is one line: the longest, WK 49's, is as tall as WK 45's.
        var heights = rows.Select(row => In<TextBlock>(row, "WeekLabelText").Bounds.Height).ToList();
        Assert.All(heights, height => Assert.Equal(heights[0], height, 0.5));

        // In order down the drawer.
        var tops = rows.Select(row => BoundsIn(row, scene.Window).Top).ToList();
        Assert.Equal(tops.Order(), tops);
    }

    [AvaloniaFact]
    public void EachDeadlineIsItsOwnLine_TitleChipRowAndCoverageShareItsLeftEdge_AndTheTickSitsAtItsWeekday()
    {
        using var scene = new Scene(s =>
        {
            var thesis = s.AddProject("Thesis");
            s.Deadline("Seminar reading", new DateOnly(2026, 11, 9), thesis);            // a Monday
            s.Deadline("Lab write-up", new DateOnly(2026, 11, 13), thesis, minutes: 120); // a Friday, with coverage
        });
        var window = scene.Window;
        Open(scene);

        var lines = Lines(window);
        Assert.Equal(2, lines.Count);
        Assert.All(lines, line =>
        {
            var left = BoundsIn(line, window).Left;
            foreach (var part in new Control[]
            {
                In<Button>(line, "DeadlineTitle"),
                In<TextBlock>(line, "DeadlineTitleText"),
                In<Control>(line, "TitleRow"),
                In<Control>(line, "TickRule"),
            })
            {
                Assert.InRange(BoundsIn(part, window).Left, left - 1, left + 1);
            }

            // The project chip is on the title's row.
            var row = In<Control>(line, "TitleRow");
            Assert.Contains(row, In<Border>(line, "ProjectChip").GetVisualAncestors());
        });

        var covered = Line(window, "Lab write-up");
        var rule = Visible<CoverageRuleView>(covered).Single();
        Assert.InRange(BoundsIn(rule, window).Left, BoundsIn(covered, window).Left - 1, BoundsIn(covered, window).Left + 1);
        Assert.InRange(
            BoundsIn(In<Control>(rule, "RuleHost"), window).Left,
            BoundsIn(covered, window).Left - 1,
            BoundsIn(covered, window).Left + 1);

        // The tick's centre is at (weekday + 0.5) / 7 of the line's rule: Monday and Friday.
        foreach (var (title, weekday) in new[] { ("Seminar reading", 0), ("Lab write-up", 4) })
        {
            var line = Line(window, title);
            var tickRule = In<Control>(line, "TickRule");
            var tick = In<Control>(line, "Tick");

            // Seven whole-pixel weekday columns. At any other width the grid hands the leftover
            // pixels to some columns and not others, and the tick drifts by more than a pixel.
            Assert.Equal(0, tickRule.Bounds.Width % 7);

            var centre = tick.TranslatePoint(new Point(tick.Bounds.Width / 2, 0), tickRule)!.Value.X;
            Assert.InRange(centre, ((weekday + 0.5) / 7 * tickRule.Bounds.Width) - 1, ((weekday + 0.5) / 7 * tickRule.Bounds.Width) + 1);
        }
    }

    [AvaloniaFact]
    public void TwoDeadlinesOnAdjacentWeekdays_AndTwoOnTheSameDay_AreTwoLinesThatDoNotOverlap()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);

        foreach (var (first, second, week) in new[]
        {
            ("Problem set 7", "Lab report 3", 47),
            ("Recommendation letters", "Scholarship essay", 50),
        })
        {
            var row = WeekRow(window, week);
            Assert.Equal(2, Lines(row).Count);
            var a = BoundsIn(Line(window, first), window);
            var b = BoundsIn(Line(window, second), window);
            Assert.False(a.Intersects(b), $"{first} {a} and {second} {b} overlap");
            Assert.False(
                BoundsIn(Title(window, first), window).Intersects(BoundsIn(Title(window, second), window)),
                "the two titles overlap");
            Assert.True(a.Bottom <= b.Top, $"{first} is the upper line");
        }
    }

    [AvaloniaFact]
    public void AWeeksLabel_SpansItsLines()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);

        foreach (var week in new[] { 45, 47 })
        {
            var row = WeekRow(window, week);
            var label = BoundsIn(In<Control>(row, "WeekLabel"), window);
            var lines = Lines(row).Select(line => BoundsIn(line, window)).ToList();
            Assert.True(label.Top <= lines.Min(l => l.Top) + 0.5, $"WK {week}: label top {label.Top}, first line {lines.Min(l => l.Top)}");
            Assert.True(label.Bottom >= lines.Max(l => l.Bottom) - 0.5, $"WK {week}: label bottom {label.Bottom}, last line {lines.Max(l => l.Bottom)}");
            Assert.True(label.Right <= lines.Min(l => l.Left), "the label is the left-hand column");

            // The visible label sits inside that span.
            var chip = BoundsIn(In<Border>(row, "WeekLabelChip"), window);
            Assert.True(chip.Top >= label.Top - 0.5 && chip.Bottom <= label.Bottom + 0.5);
        }
    }

    [AvaloniaFact]
    public void TheCurrentWeeksLabel_IsOnTheLimeChip_AndNoOtherWeeksIs()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);

        var current = In<Border>(WeekRow(window, 45), "WeekLabelChip");
        Assert.Equal(Lime, ColorOf(current.Background));
        var currentText = In<TextBlock>(WeekRow(window, 45), "WeekLabelText");
        Assert.Equal(Graphite, ColorOf(currentText.Foreground));
        Assert.Equal(FontWeight.SemiBold, currentText.FontWeight);
        Assert.Equal(SmallTextSize(window), currentText.FontSize);

        foreach (var week in new[] { 46, 47, 48, 52 })
        {
            var chip = In<Border>(WeekRow(window, week), "WeekLabelChip");
            Assert.True(chip.Background is null || ColorOf(chip.Background) != Lime, $"WK {week} is not lime");

            // The other weeks read in the primary ink at the small size, as the mockup draws them.
            var text = In<TextBlock>(WeekRow(window, week), "WeekLabelText");
            Assert.Equal(Graphite, ColorOf(text.Foreground));
            Assert.Equal(SmallTextSize(window), text.FontSize);
            Assert.Contains("IBM Plex Mono", text.FontFamily.ToString(), StringComparison.Ordinal);
        }
    }

    [AvaloniaFact]
    public void AWeekWithNoDeadlines_IsOneRuleWithADashAtItsRightEnd()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);

        foreach (var week in new[] { 48, 49, 51, 52 })
        {
            var row = WeekRow(window, week);
            Assert.Empty(Lines(row));
            var dash = In<TextBlock>(row, "EmptyWeekDash");
            Assert.Equal("—", dash.Text);
            Assert.Contains("IBM Plex Mono", dash.FontFamily.ToString(), StringComparison.Ordinal);
            Assert.Equal(PencilGray, ColorOf(dash.Foreground));
            var rule = BoundsIn(In<Control>(row, "EmptyWeekRule"), window);
            Assert.InRange(BoundsIn(dash, window).Right, rule.Right - 1, rule.Right + 1);

            // Decoration: the label beside it already names the week, so it is not read out.
            Assert.Equal(AccessibilityView.Raw, AutomationProperties.GetAccessibilityView(dash));
            var peer = ControlAutomationPeer.CreatePeerForElement(dash);
            Assert.False(peer.IsContentElement() || peer.IsControlElement(), $"WK {week}'s dash is in the automation tree");
        }

        Assert.DoesNotContain(Visible<TextBlock>(WeekRow(window, 47)), t => t.Name == "EmptyWeekDash");
    }

    [AvaloniaFact]
    public void AnEmptyHorizon_SaysSo_AndShowsNoWeekRows()
    {
        using var scene = new Scene(s => s.Deadline("Beyond the eight weeks", new DateOnly(2027, 1, 4)));
        var window = scene.Window;
        Assert.Equal("Wk 45 · no deadlines", ChipText(Chip(window)));
        Open(scene);

        Assert.Contains(Visible<TextBlock>(Drawer(window)), t => t.Text == "No deadlines in the next eight weeks.");
        Assert.Empty(WeekRows(window));
    }

    [AvaloniaFact]
    public void Coverage_ARuleWhenThereIsOne_ItsLabelWhenUnderfundedWithin14Days_AndNoRuleWhenOverdue()
    {
        using var scene = new Scene(s =>
        {
            MockupData(s);
            // Covered in full, three weeks out: a plain rule, no label.
            var poster = s.Deadline("Poster draft", new DateOnly(2026, 11, 20), minutes: 60);
            s.Session(poster, new DateOnly(2026, 11, 16), 10, 60);
            // Due Monday of this week, already past: in week 1, with no rule.
            s.Deadline("Annotated bibliography", ThisMonday, minutes: 60);
        });
        var window = scene.Window;
        Open(scene);

        var draft = Visible<CoverageRuleView>(Line(window, "Draft §2.1")).Single();
        Assert.True(In<Control>(draft, "RuleHost").IsEffectivelyVisible);
        Assert.Equal("3 h of 5 h before Fri", In<TextBlock>(draft, "CoverageLabel").Text);

        var poster = Visible<CoverageRuleView>(Line(window, "Poster draft")).Single();
        Assert.True(In<Control>(poster, "RuleHost").IsEffectivelyVisible);
        Assert.DoesNotContain(Visible<TextBlock>(poster), t => t.Name == "CoverageLabel");

        Assert.Empty(Visible<CoverageRuleView>(Line(window, "Annotated bibliography")));
        // No estimate, no coverage: no rule either.
        Assert.Empty(Visible<CoverageRuleView>(Line(window, "DECA regionals deck")));
    }

    [AvaloniaFact]
    public void ANinetyCharacterTitle_WrapsInsideItsLine_AndStaysInsideTheDrawer()
    {
        const string longTitle =
            "Revise the literature review for chapter two and reconcile every citation with the archive";
        Assert.Equal(90, longTitle.Length);
        using var scene = new Scene(s =>
        {
            s.Deadline(longTitle, new DateOnly(2026, 11, 12), s.AddProject("Thesis"));
            s.Deadline("Short", new DateOnly(2026, 11, 12));
        });
        var window = scene.Window;
        Open(scene);

        var text = In<TextBlock>(Line(window, longTitle), "DeadlineTitleText");
        var shortText = In<TextBlock>(Line(window, "Short"), "DeadlineTitleText");
        Assert.True(text.Bounds.Height > shortText.Bounds.Height * 1.5, "the long title wraps onto more lines");

        var drawer = BoundsIn(Drawer(window), window);
        foreach (var part in new Control[] { text, Line(window, longTitle), In<Border>(Line(window, longTitle), "ProjectChip") })
        {
            var bounds = BoundsIn(part, window);
            Assert.True(bounds.Left >= drawer.Left && bounds.Right <= drawer.Right, $"{part.Name} {bounds} inside {drawer}");
        }

        var scroller = In<ScrollViewer>(Drawer(window), "HorizonScroll");
        Assert.True(scroller.Extent.Width <= scroller.Viewport.Width + 0.5, "no sideways scroll");
    }

    [AvaloniaFact]
    public void AProjectChipThatWrapsUnderItsTitle_StartsItsRow_WithoutTheSeparator()
    {
        const string longTitle =
            "Revise the literature review for chapter two and reconcile every citation with the archive";
        using var scene = new Scene(s =>
        {
            var thesis = s.AddProject("Thesis");
            s.Deadline(longTitle, new DateOnly(2026, 11, 12), thesis);
            s.Deadline("Short", new DateOnly(2026, 11, 12), thesis);
        });
        var window = scene.Window;
        Open(scene);

        static IEnumerable<TextBlock> DrawnSeparators(Control line)
            => Visible<TextBlock>(line).Where(t => t.Text == " · " && t.Bounds.Width > 0 && t.Bounds.Height > 0);

        // Beside a short title: the title, " · ", then the chip, on the title's row.
        var shortLine = Line(window, "Short");
        var shortTitle = BoundsIn(In<Button>(shortLine, "DeadlineTitle"), window);
        var separator = BoundsIn(Assert.Single(DrawnSeparators(shortLine)), window);
        var shortChip = BoundsIn(In<Border>(shortLine, "ProjectChip"), window);
        Assert.True(separator.Left >= shortTitle.Right - 0.5, "the separator follows the title");
        Assert.True(shortChip.Left >= separator.Right - 0.5, "the chip follows the separator");
        Assert.True(shortChip.Top < shortTitle.Bottom, "the chip shares the title's row");

        // Under a wrapped title, the chip goes to the next row and starts it, at the line's left
        // edge; the separator goes with it and is not drawn, so no row starts with a dot.
        var longLine = Line(window, longTitle);
        var longTitleBounds = BoundsIn(In<Button>(longLine, "DeadlineTitle"), window);
        var longChip = BoundsIn(In<Border>(longLine, "ProjectChip"), window);
        Assert.True(longChip.Top >= longTitleBounds.Bottom - 0.5, "the chip is on the row under the title");
        Assert.InRange(longChip.Left, BoundsIn(longLine, window).Left - 1, BoundsIn(longLine, window).Left + 1);
        Assert.Empty(DrawnSeparators(longLine));
    }

    // ---- the editor, Escape and the scrim ------------------------------------------------

    [AvaloniaFact]
    public void ClickingATitle_OpensTheEditorForThatTask_WithTheHorizonStillOpenUnderneath()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var task = scene.Data.Tasks.GetAll().Single(t => t.Title == "Lab report 3");

        Click(window, Title(window, "Lab report 3"));

        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.Equal(task.Id, editor.TaskId);
        Assert.Equal("Lab report 3", editor.Title);
        Assert.True(scene.Shell.IsHorizonOpen);
        Assert.True(DrawerShows(window));
    }

    [AvaloniaFact]
    public void ClosingTheEditor_ReturnsFocusToTheTitle()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var title = Title(window, "Lab report 3");
        Click(window, title);
        Assert.NotNull(scene.Shell.Calendar.ActiveTaskEditor);

        Press(window, Key.Escape);

        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.True(DrawerShows(window), "Escape closed the editor, not the Horizon");
        Assert.Same(title, Focused(window));
    }

    [AvaloniaFact]
    public void SavingTheEditor_ReturnsFocusToTheRebuiltTitle()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        Click(window, Title(window, "Lab report 3"));
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        editor.Title = "Lab report 3 (final)";
        Render(window);

        Click(window, In<Button>(window, "WholeTaskSaveButton"));
        Render(window);

        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
        var rebuilt = Title(window, "Lab report 3 (final)");
        Assert.Same(rebuilt, Focused(window));
    }

    [AvaloniaFact]
    public void Escape_ClosesTheHorizonFirst_AndTheInboxOnTheNextPress()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Click(window, In<ToggleButton>(window, "InboxRailToggle"));
        Open(scene);
        Assert.True(InboxDrawer(window).IsEffectivelyVisible);

        Press(window, Key.Escape);
        Assert.False(DrawerShows(window));
        Assert.True(InboxDrawer(window).IsEffectivelyVisible);

        Press(window, Key.Escape);
        Assert.False(InboxDrawer(window).IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void TheScrim_ShowsWhileEitherDrawerIsOpen_AndStaysNonModal()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        var scrim = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "InboxScrim");
        Assert.False(scrim.IsEffectivelyVisible);

        Open(scene);
        Assert.True(scrim.IsEffectivelyVisible, "the Horizon alone");
        Assert.False(scrim.IsHitTestVisible);

        Click(window, In<ToggleButton>(window, "InboxRailToggle"));
        Assert.True(scrim.IsEffectivelyVisible, "both drawers");

        Press(window, Key.Escape);
        Assert.True(scrim.IsEffectivelyVisible, "the Inbox alone");

        Press(window, Key.Escape);
        Assert.False(scrim.IsEffectivelyVisible);
    }

    // ---- accessibility and focus ---------------------------------------------------------

    [AvaloniaFact]
    public void AccessibleNames_ReachTheChip_TheCloseButton_AndTheTitles()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Assert.Equal("Open the Horizon, 6 deadlines", PeerName(Chip(window)));
        Open(scene);

        Assert.Equal("Close the Horizon", PeerName(In<Button>(Drawer(window), "HorizonCloseButton")));
        Assert.Equal("Draft §2.1, Thesis, due Fri, Nov 6", PeerName(Title(window, "Draft §2.1")));
        Assert.Equal("Scholarship essay, due Tue, Dec 8", PeerName(Title(window, "Scholarship essay")));
    }

    [AvaloniaFact]
    public void OpeningTheDrawer_MovesFocusToTheFirstTitle_AndClosingGivesItBackToTheChip()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;

        Open(scene);
        Assert.Same(Title(window, "Draft §2.1"), Focused(window));

        Press(window, Key.Escape);
        Assert.Same(Chip(window), Focused(window));
        // Opened by the chip's own click, closed by Escape: the chip follows.
        Assert.False(Chip(window).IsChecked);
    }

    [AvaloniaFact]
    public void OpenedByTheShortcutWithNoInvoker_ClosingGivesFocusToTheChip()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        // The window starts with focus on the chip, which would be the invoker; with nothing
        // focused when the shortcut is pressed, there is none to go back to.
        window.FocusManager?.Focus(null);
        Render(window);
        Assert.Null(Focused(window));

        Press(window, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Same(Title(window, "Draft §2.1"), Focused(window));

        Press(window, Key.Escape);
        Assert.False(DrawerShows(window));
        Assert.Same(Chip(window), Focused(window));
    }

    [AvaloniaFact]
    public void OverProjects_WithNoInvokerAndNoChip_ClosingGivesFocusToAVisibleControlOfTheSection()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        // Nothing focused when the shortcut is pressed: there is no invoker to go back to.
        window.FocusManager?.Focus(null);
        Render(window);
        Assert.DoesNotContain(Visible<ToggleButton>(window), toggle => toggle.Name == "HorizonChip");
        Assert.Null(Focused(window));

        Press(window, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.True(DrawerShows(window));
        Assert.Same(Title(window, "Draft §2.1"), Focused(window));

        Press(window, Key.Escape);

        Assert.False(DrawerShows(window));
        var focused = Assert.IsAssignableFrom<Control>(Focused(window));
        Assert.True(focused.IsEffectivelyVisible, $"focus is on a hidden {focused}");
        Assert.True(focused.IsEffectivelyEnabled, $"focus is on a disabled {focused}");
        Assert.Contains(SectionHost(window), focused.GetVisualAncestors());
    }

    [AvaloniaFact]
    public void OpeningAnEmptyDrawer_MovesFocusToItsCloseButton()
    {
        using var scene = new Scene();
        var window = scene.Window;

        Open(scene);

        Assert.Same(In<Button>(Drawer(window), "HorizonCloseButton"), Focused(window));
    }

    // ---- moving a deadline (G3) -----------------------------------------------------------

    /// <summary>
    /// The drag's platform half. The headless platform has no drag source, so the drawer's
    /// <see cref="HorizonDrawerView.StartDrag"/> seam hands this the payload, and the drag loop
    /// stays open until the test ends it. Meanwhile the test plays the drag over the window
    /// through the window's raw drag events, as a platform's drag loop does, and reads the effect
    /// the window's handlers left on each step.
    /// </summary>
    private sealed class DragProbe
    {
        private TaskCompletionSource<DragDropEffects>? _loop;

        public DragProbe(Window window)
        {
            In<HorizonDrawerView>(window, "HorizonDrawerContent").StartDrag = (_, payload, allowed) =>
            {
                Starts++;
                Payload = payload;
                Allowed = allowed;
                _loop = new TaskCompletionSource<DragDropEffects>();
                return _loop.Task;
            };

            // Last in the route, and handled events too: the effect as the drop target left it.
            foreach (var routedEvent in new[] { DragDrop.DragEnterEvent, DragDrop.DragOverEvent, DragDrop.DropEvent })
            {
                window.AddHandler(routedEvent, (_, e) => Effect = e.DragEffects, RoutingStrategies.Bubble, handledEventsToo: true);
            }
        }

        public int Starts { get; private set; }

        public IDataTransfer? Payload { get; private set; }

        public DragDropEffects Allowed { get; private set; }

        /// <summary>The effect the last step ended with; none when no drop target was under the pointer.</summary>
        public DragDropEffects Effect { get; private set; }

        /// <summary>One step of the drag at a point in the window.</summary>
        public DragDropEffects At(Window window, Point point, RawDragEventType type)
        {
            Effect = DragDropEffects.None;
            window.DragDrop(point, type, Assert.IsAssignableFrom<IDataTransfer>(Payload), DragDropEffects.Move, RawInputModifiers.None);
            Render(window);
            return Effect;
        }

        /// <summary>One step of a drag this probe did not start, carrying the payload given.</summary>
        public DragDropEffects At(Window window, Point point, RawDragEventType type, IDataTransfer payload)
        {
            Effect = DragDropEffects.None;
            window.DragDrop(point, type, payload, DragDropEffects.Move, RawInputModifiers.None);
            Render(window);
            return Effect;
        }

        /// <summary>Ends the drag loop, as the platform does after a drop or a cancel.</summary>
        public void End(Window window, DragDropEffects effect)
        {
            var loop = _loop;
            Assert.NotNull(loop);
            loop.TrySetResult(effect);
            Render(window);
        }
    }

    /// <summary>
    /// A real press on a line's own rule, away from its title, then a move along the rule past
    /// the 5px threshold: one drag starts. Returns the press point, for the release.
    /// </summary>
    private static Point StartDragOn(Window window, DragProbe probe, Control line)
    {
        var starts = probe.Starts;
        var rule = In<Control>(line, "TickRule");
        var press = rule.TranslatePoint(new Point(3, rule.Bounds.Height / 2), window);
        Assert.NotNull(press);
        window.MouseDown(press.Value, MouseButton.Left);
        window.MouseMove(new Point(press.Value.X + 10, press.Value.Y), RawInputModifiers.LeftMouseButton);
        Render(window);
        Assert.Equal(starts + 1, probe.Starts);
        return press.Value;
    }

    /// <summary>A point in a week row's own bottom padding, under its lines: the row itself is hit.</summary>
    private static Point EmptySpaceOf(Window window, Control row)
    {
        var point = row.TranslatePoint(new Point(row.Bounds.Width - 30, row.Bounds.Height - 4), window);
        Assert.NotNull(point);
        return point.Value;
    }

    private static List<HorizonGhostPanel> Ghosts(Window window) => [.. Visible<HorizonGhostPanel>(window)];

    private static bool Holds(Control row, string title)
        => Lines(row).Any(line => line.DataContext is HorizonDeadlineViewModel { Title: var shown } && shown == title);

    private static double CentreX(Visual visual, Visual host) => BoundsIn(visual, host).Center.X;

    private static DateOnly? DeadlineOf(Scene scene, string title)
        => scene.Data.Tasks.GetAll().Single(task => task.Title == title).Deadline;

    [AvaloniaFact]
    public void DraggingALineOntoALaterWeek_MovesItToTheSameWeekday_TheToastOffersUndo_AndClickingItRestoresTheDate()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var probe = new DragProbe(window);

        // Problem set 7 is due Wednesday 18 November, in WK 47. WK 49's Wednesday is 2 December.
        StartDragOn(window, probe, Line(window, "Problem set 7"));
        Assert.Equal(DragDropEffects.Move, probe.Allowed);
        var target = EmptySpaceOf(window, WeekRow(window, 49));
        Assert.Equal(DragDropEffects.Move, probe.At(window, target, RawDragEventType.DragEnter));
        Assert.Equal(DragDropEffects.Move, probe.At(window, target, RawDragEventType.Drop));
        probe.End(window, DragDropEffects.Move);
        window.MouseUp(target, MouseButton.Left);
        Render(window);

        Assert.Equal(new DateOnly(2026, 12, 2), DeadlineOf(scene, "Problem set 7"));
        Assert.True(Holds(WeekRow(window, 49), "Problem set 7"));
        Assert.False(Holds(WeekRow(window, 47), "Problem set 7"));
        Assert.Empty(Ghosts(window));
        Assert.Contains(Visible<TextBlock>(window), text => text.Text == "Moved the deadline of “Problem set 7” to Wed, Dec 2");

        Click(window, Visible<Button>(window).Single(button => PeerName(button) == "Undo"));

        Assert.Equal(new DateOnly(2026, 11, 18), DeadlineOf(scene, "Problem set 7"));
        Assert.True(Holds(WeekRow(window, 47), "Problem set 7"));
        Assert.False(Holds(WeekRow(window, 49), "Problem set 7"));
        Assert.DoesNotContain(Visible<Button>(window), button => PeerName(button) == "Undo");
    }

    [AvaloniaFact]
    public void APressOnATitle_IsAClickEvenPastTheThreshold_ItOpensTheEditorAndStartsNoDrag()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var probe = new DragProbe(window);
        var title = Title(window, "Problem set 7");
        var start = title.TranslatePoint(new Point(title.Bounds.Width / 2, title.Bounds.Height / 2), window);
        Assert.NotNull(start);
        var end = new Point(start.Value.X + 6, start.Value.Y); // past 5px, still on the title

        window.MouseDown(start.Value, MouseButton.Left);
        window.MouseMove(end, RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, MouseButton.Left);
        Render(window);

        Assert.Equal(0, probe.Starts);
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.Equal("Problem set 7", editor.Title);
        Assert.Equal(new DateOnly(2026, 11, 18), DeadlineOf(scene, "Problem set 7"));
    }

    [AvaloniaFact]
    public void OverAWeekThatWouldTakeTheDrop_ADashedGhostShowsAtTheSameWeekday_AndOverOneThatWouldNot_NothingDoes()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var probe = new DragProbe(window);
        var ownTick = In<Control>(Line(window, "Problem set 7"), "Tick"); // Wednesday, WK 47
        var press = StartDragOn(window, probe, Line(window, "Problem set 7"));

        Assert.Equal(DragDropEffects.Move, probe.At(window, EmptySpaceOf(window, WeekRow(window, 49)), RawDragEventType.DragEnter));

        // One ghost, in WK 49: the title and project in a dashed chip, over a dashed tick.
        var ghost = Assert.Single(Ghosts(window));
        Assert.Contains(WeekRow(window, 49), ghost.GetVisualAncestors());
        var texts = Visible<TextBlock>(ghost).Select(text => text.Text).ToList();
        Assert.Contains("Problem set 7", texts);
        Assert.Contains("Schoolwork", texts);
        var tick = In<Shape>(ghost, "GhostTick");
        foreach (var dashed in new[] { In<Shape>(ghost, "GhostOutline"), tick })
        {
            Assert.Equal(new double[] { 3, 2 }, dashed.StrokeDashArray);
            Assert.Equal(1.5, dashed.StrokeThickness);
            Assert.Equal(Graphite55, ColorOf(dashed.Stroke));
        }

        // The ghost's tick is where a Wednesday's tick is (right above WK 47's own), and the chip
        // is centred over it.
        var centre = CentreX(tick, window);
        Assert.InRange(centre, CentreX(ownTick, window) - 1, CentreX(ownTick, window) + 1);
        Assert.InRange(CentreX(In<Control>(ghost, "GhostChip"), window), centre - 1, centre + 1);

        // Its own week would not take it: no ghost, and no drop.
        Assert.Equal(DragDropEffects.None, probe.At(window, EmptySpaceOf(window, WeekRow(window, 47)), RawDragEventType.DragOver));
        Assert.Empty(Ghosts(window));

        // The ghost follows to another week that would, and leaving takes it away.
        Assert.Equal(DragDropEffects.Move, probe.At(window, EmptySpaceOf(window, WeekRow(window, 50)), RawDragEventType.DragOver));
        Assert.Contains(WeekRow(window, 50), Assert.Single(Ghosts(window)).GetVisualAncestors());
        probe.At(window, EmptySpaceOf(window, WeekRow(window, 50)), RawDragEventType.DragLeave);
        Assert.Empty(Ghosts(window));

        // A cancelled drag leaves none behind.
        probe.At(window, EmptySpaceOf(window, WeekRow(window, 50)), RawDragEventType.DragEnter);
        Assert.Single(Ghosts(window));
        probe.End(window, DragDropEffects.None);
        Assert.Empty(Ghosts(window));
        window.MouseUp(press, MouseButton.Left);

        // DECA regionals deck is due Tuesday 10 November, in WK 46. WK 45's Tuesday, 3 November, is
        // before today: that week shows nothing and takes no drop. WK 48's Tuesday is fine.
        press = StartDragOn(window, probe, Line(window, "DECA regionals deck"));
        Assert.Equal(DragDropEffects.None, probe.At(window, EmptySpaceOf(window, WeekRow(window, 45)), RawDragEventType.DragEnter));
        Assert.Empty(Ghosts(window));
        Assert.Equal(DragDropEffects.Move, probe.At(window, EmptySpaceOf(window, WeekRow(window, 48)), RawDragEventType.DragOver));
        Assert.Contains(WeekRow(window, 48), Assert.Single(Ghosts(window)).GetVisualAncestors());
        probe.End(window, DragDropEffects.None);
        window.MouseUp(press, MouseButton.Left);

        Assert.Equal(new DateOnly(2026, 11, 18), DeadlineOf(scene, "Problem set 7"));
        Assert.Equal(new DateOnly(2026, 11, 10), DeadlineOf(scene, "DECA regionals deck"));
    }

    [AvaloniaFact]
    public void ADeadlineDragOverTheWeekGrid_ShowsNoPreview_AndADropThereSchedulesNothing()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var probe = new DragProbe(window);
        var blocks = scene.Data.Blocks.GetAll().Count;
        var press = StartDragOn(window, probe, Line(window, "Problem set 7"));

        // The Monday column, well clear of the drawer.
        var surface = Visible<TimelineSurfaceView>(window).Single();
        var scroller = In<ScrollViewer>(surface, "Scroller");
        var monday = scroller.TranslatePoint(new Point(56 + 40, scroller.Bounds.Height / 2), window);
        Assert.NotNull(monday);
        probe.At(window, monday.Value, RawDragEventType.DragEnter);
        Assert.Equal(DragDropEffects.None, probe.At(window, monday.Value, RawDragEventType.DragOver));
        Assert.All(surface.GetVisualDescendants().OfType<TimelineDecorations>(), lane => Assert.True(lane.PreviewStartMinutes < 0));
        Assert.Empty(Ghosts(window));

        probe.At(window, monday.Value, RawDragEventType.Drop);
        probe.End(window, DragDropEffects.None);
        window.MouseUp(press, MouseButton.Left);
        Render(window);

        Assert.Equal(blocks, scene.Data.Blocks.GetAll().Count);
        Assert.Equal(new DateOnly(2026, 11, 18), DeadlineOf(scene, "Problem set 7"));
        Assert.False(scene.Shell.Calendar.IsUndoToastVisible);
    }

    [AvaloniaFact]
    public void TheUndoToastsButton_IsNamedUndo_ThroughItsAutomationPeer()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        var horizon = scene.Shell.Horizon;
        var problemSet = scene.Data.Tasks.GetAll().Single(task => task.Title == "Problem set 7");
        Assert.True(horizon.Move(Assert.IsType<HorizonDeadlineViewModel>(horizon.FindDeadline(problemSet.Id)), horizon.Weeks[4]));
        Render(window);

        var undo = Visible<Button>(window).Single(button => button.Content is "Undo");

        Assert.Equal("Undo", PeerName(undo));
    }

    /// <summary>
    /// At the smallest window the open drawer reaches over the middle of the surface, where the
    /// toast is centred. While the Horizon is open the toast centres in the room beside it, so its
    /// Undo can still be seen and clicked after a drop.
    /// </summary>
    [AvaloniaFact]
    public void AtTheSmallestWindow_TheToastSitsBesideTheOpenHorizon_AndItsUndoTakesAClick()
    {
        using var scene = new Scene(MockupData, CalendarViewKind.Week, 1100, 720);
        var window = scene.Window;
        Open(scene);
        var horizon = scene.Shell.Horizon;
        var problemSet = scene.Data.Tasks.GetAll().Single(task => task.Title == "Problem set 7");
        Assert.True(horizon.Move(Assert.IsType<HorizonDeadlineViewModel>(horizon.FindDeadline(problemSet.Id)), horizon.Weeks[4]));
        Render(window);

        var undo = Visible<Button>(window).Single(button => PeerName(button) == "Undo");
        Assert.False(BoundsIn(undo, window).Intersects(BoundsIn(Drawer(window), window)), "the drawer covers the toast's Undo");

        Click(window, undo);

        Assert.Equal(new DateOnly(2026, 11, 18), DeadlineOf(scene, "Problem set 7"));
    }

    // ---- moving a deadline: only on the Calendar, and only while the button is down ---------

    /// <summary>A point on a line's own rule, left of any tick: where a drag starts.</summary>
    private static Point RuleOf(Window window, Control line)
    {
        var rule = In<Control>(line, "TickRule");
        var point = rule.TranslatePoint(new Point(3, rule.Bounds.Height / 2), window);
        Assert.NotNull(point);
        return point.Value;
    }

    private static Point Right(Point point, double by) => new(point.X + by, point.Y);

    private static IDataTransfer DeadlinePayload(Scene scene, string title)
    {
        var task = scene.Data.Tasks.GetAll().Single(candidate => candidate.Title == title);
        var payload = new DataTransfer();
        payload.Add(DataTransferItem.Create(DeadlineDragData.Format, DeadlineDragData.Serialize(task.Id)));
        return payload;
    }

    /// <summary>
    /// The move's undo toast lives in the Calendar section. Over Projects the Horizon still opens
    /// and lists its lines, but a press and move on one starts no drag, and a week row shows no
    /// ghost and takes no drop. Back on the Calendar the same drag moves the deadline.
    /// </summary>
    [AvaloniaFact]
    public void OverProjects_ALineStartsNoDrag_AndNoWeekTakesADeadline_AndBackOnTheCalendarTheDragWorks()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var probe = new DragProbe(window);
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        Render(window);
        Assert.True(DrawerShows(window));

        var press = RuleOf(window, Line(window, "Problem set 7"));
        window.MouseDown(press, MouseButton.Left);
        window.MouseMove(Right(press, 10), RawInputModifiers.LeftMouseButton);
        Render(window);
        window.MouseUp(Right(press, 10), MouseButton.Left);
        Render(window);

        Assert.Equal(0, probe.Starts);

        // A deadline drag that reaches a week row all the same: no ghost, no effect, no write.
        var payload = DeadlinePayload(scene, "Problem set 7");
        var target = EmptySpaceOf(window, WeekRow(window, 49));
        Assert.Equal(DragDropEffects.None, probe.At(window, target, RawDragEventType.DragEnter, payload));
        Assert.Empty(Ghosts(window));
        Assert.Equal(DragDropEffects.None, probe.At(window, target, RawDragEventType.DragOver, payload));
        Assert.Empty(Ghosts(window));
        Assert.Equal(DragDropEffects.None, probe.At(window, target, RawDragEventType.Drop, payload));
        Assert.Equal(new DateOnly(2026, 11, 18), DeadlineOf(scene, "Problem set 7"));
        Assert.Empty(scene.Shell.Calendar.UndoEntries);
        Assert.False(scene.Shell.Calendar.IsUndoToastVisible);

        // Back on the Calendar, the same drag moves it.
        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);
        Render(window);
        press = StartDragOn(window, probe, Line(window, "Problem set 7"));
        target = EmptySpaceOf(window, WeekRow(window, 49));
        Assert.Equal(DragDropEffects.Move, probe.At(window, target, RawDragEventType.DragEnter));
        Assert.Equal(DragDropEffects.Move, probe.At(window, target, RawDragEventType.Drop));
        probe.End(window, DragDropEffects.Move);
        window.MouseUp(press, MouseButton.Left);
        Render(window);

        Assert.Equal(new DateOnly(2026, 12, 2), DeadlineOf(scene, "Problem set 7"));
    }

    /// <summary>
    /// A press whose release never reaches the line (a reload took the line away, or the window
    /// lost the pointer) leaves nothing armed: a move with no button held starts no drag, and an
    /// ordinary press and move afterwards still does.
    /// </summary>
    [AvaloniaFact]
    public void APressWhoseReleaseNeverArrives_ThenAMoveWithNoButtonHeld_StartsNoDrag_AndALaterPressAndMoveStillDoes()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var probe = new DragProbe(window);
        var press = RuleOf(window, Line(window, "Problem set 7"));

        window.MouseDown(press, MouseButton.Left);
        window.MouseMove(Right(press, 10)); // no button held: the release went somewhere else
        window.MouseMove(Right(press, 20));
        Render(window);

        Assert.Equal(0, probe.Starts);

        press = StartDragOn(window, probe, Line(window, "Problem set 7"));
        probe.End(window, DragDropEffects.None);
        window.MouseUp(press, MouseButton.Left);
        Render(window);
        Assert.Equal(new DateOnly(2026, 11, 18), DeadlineOf(scene, "Problem set 7"));
    }

    /// <summary>
    /// The platform can take the pointer away while the button is still down. The line hears the
    /// capture go and disarms, so the next move, button held or not, starts no drag.
    /// </summary>
    [AvaloniaFact]
    public void APressWhosePointerCaptureIsLost_LeavesNothingArmed_EvenWithTheButtonStillDown()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var probe = new DragProbe(window);
        IPointer? pointer = null;
        window.AddHandler(
            InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, RoutingStrategies.Tunnel, handledEventsToo: true);
        var press = RuleOf(window, Line(window, "Problem set 7"));
        window.MouseDown(press, MouseButton.Left);
        Assert.NotNull(pointer);

        pointer.Capture(null);
        window.MouseMove(Right(press, 10), RawInputModifiers.LeftMouseButton);
        Render(window);

        Assert.Equal(0, probe.Starts);
        window.MouseUp(Right(press, 10), MouseButton.Left);
    }

    [AvaloniaFact]
    public void BelowTheThreshold_APressAndA3pxMoveStartNoDrag_AndAPressAndReleaseLeaveNothingArmed()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var probe = new DragProbe(window);
        var press = RuleOf(window, Line(window, "Problem set 7"));

        window.MouseDown(press, MouseButton.Left);
        window.MouseMove(Right(press, 3), RawInputModifiers.LeftMouseButton);
        Render(window);
        Assert.Equal(0, probe.Starts);
        window.MouseUp(Right(press, 3), MouseButton.Left);
        Render(window);

        window.MouseDown(press, MouseButton.Left);
        window.MouseUp(press, MouseButton.Left);
        Render(window);
        // Nothing stayed armed: even a move past the threshold that reports the button down starts nothing.
        window.MouseMove(Right(press, 10), RawInputModifiers.LeftMouseButton);
        Render(window);

        Assert.Equal(0, probe.Starts);
    }

    /// <summary>
    /// An Inbox row's drag carries a <c>beboosted-task</c> payload. Over a Horizon week it shows no
    /// ghost and has no effect, and dropping it there schedules nothing and moves no deadline.
    /// </summary>
    [AvaloniaFact]
    public void AnInboxTaskDraggedOverAHorizonWeek_ShowsNoGhost_HasNoEffect_AndItsDropSchedulesAndMovesNothing()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var probe = new DragProbe(window);
        var deck = scene.Data.Tasks.GetAll().Single(task => task.Title == "DECA regionals deck");
        Assert.Contains(scene.Shell.Inbox.Tasks, row => row.Task.Id == deck.Id);
        var payload = new DataTransfer();
        payload.Add(DataTransferItem.Create(TaskDragData.Format, TaskDragData.Serialize(deck.Id, 60)));
        var blocks = scene.Data.Blocks.GetAll().Count;
        var deadlines = scene.Data.Tasks.GetAll().ToDictionary(task => task.Id, task => task.Deadline);
        var target = EmptySpaceOf(window, WeekRow(window, 48));

        Assert.Equal(DragDropEffects.None, probe.At(window, target, RawDragEventType.DragEnter, payload));
        Assert.Empty(Ghosts(window));
        Assert.Equal(DragDropEffects.None, probe.At(window, target, RawDragEventType.DragOver, payload));
        Assert.Empty(Ghosts(window));
        Assert.Equal(DragDropEffects.None, probe.At(window, target, RawDragEventType.Drop, payload));
        Render(window);

        Assert.Equal(blocks, scene.Data.Blocks.GetAll().Count);
        Assert.Equal(deadlines, scene.Data.Tasks.GetAll().ToDictionary(task => task.Id, task => task.Deadline));
        Assert.Empty(scene.Shell.Calendar.UndoEntries);
        Assert.False(scene.Shell.Calendar.IsUndoToastVisible);
        Assert.Equal(0, probe.Starts);
    }

    /// <summary>
    /// One drag walks through WK 50's own lines (a title, a tick rule), across its top edge into
    /// WK 49 and back. Showing a ghost moves the lines under the pointer; at every step exactly one
    /// ghost shows, in the row the pointer is over once the window has laid it out.
    /// </summary>
    [AvaloniaFact]
    public void WalkingOneDragThroughARowsLines_IntoTheNextRow_AndBack_ShowsOneGhost_InTheRowUnderThePointer()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var probe = new DragProbe(window);
        var press = StartDragOn(window, probe, Line(window, "Problem set 7"));

        Point Centre(Control control)
        {
            var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
            Assert.NotNull(point);
            return point.Value;
        }

        Point Inside(Control row, double fromTop)
        {
            var point = row.TranslatePoint(new Point(row.Bounds.Width - 30, fromTop), window);
            Assert.NotNull(point);
            return point.Value;
        }

        // Each step is found in the layout the step before it left.
        (string Step, Func<Point> At)[] walk =
        [
            ("WK 50's first title", () => Centre(Title(window, "Recommendation letters"))),
            ("WK 50's second tick rule", () => RuleOf(window, Line(window, "Scholarship essay"))),
            ("WK 50's first title again", () => Centre(Title(window, "Recommendation letters"))),
            ("just inside WK 50's top edge", () => Inside(WeekRow(window, 50), 2)),
            ("just across it, in WK 49", () => Inside(WeekRow(window, 49), WeekRow(window, 49).Bounds.Height - 2)),
            ("WK 49's empty line", () => Centre(In<Control>(WeekRow(window, 49), "EmptyWeekLine"))),
            ("back across, just inside WK 50's top edge", () => Inside(WeekRow(window, 50), 2)),
            ("WK 50's second title", () => Centre(Title(window, "Scholarship essay"))),
        ];

        foreach (var (step, at) in walk)
        {
            var point = at();
            Assert.Equal(DragDropEffects.Move, probe.At(window, point, RawDragEventType.DragOver));

            var ghosts = Ghosts(window);
            Assert.True(ghosts.Count == 1, $"{step}: {ghosts.Count} ghosts");
            var under = window.InputHitTest(point) as Visual;
            var row = under?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(control => control.Name == "WeekRow");
            Assert.True(row is not null, $"{step}: no week row under the pointer");
            Assert.True(ghosts[0].GetVisualAncestors().Contains(row), $"{step}: the ghost is not in the row under the pointer");
        }

        probe.End(window, DragDropEffects.None);
        window.MouseUp(press, MouseButton.Left);
        Assert.Empty(Ghosts(window));
    }

    /// <summary>
    /// A project name longer than the ghost's chip is trimmed with an ellipsis and capped at 110px,
    /// so the dragged deadline's title keeps room beside it.
    /// </summary>
    [AvaloniaFact]
    public void TheGhost_TrimsALongProjectName_SoTheTitleKeepsRoom()
    {
        const string LongName = "Advanced Placement Environmental Science field notebook";
        using var scene = new Scene(s => s.Deadline("Problem set 7", new DateOnly(2026, 11, 18), s.AddProject(LongName)));
        var window = scene.Window;
        Open(scene);
        var probe = new DragProbe(window);
        var press = StartDragOn(window, probe, Line(window, "Problem set 7"));

        Assert.Equal(DragDropEffects.Move, probe.At(window, EmptySpaceOf(window, WeekRow(window, 49)), RawDragEventType.DragEnter));

        var ghost = Assert.Single(Ghosts(window));
        var project = Visible<TextBlock>(ghost).Single(text => text.Text == LongName);
        Assert.Equal(TextTrimming.CharacterEllipsis, project.TextTrimming);
        Assert.InRange(project.Bounds.Width, 1, 110);
        Assert.True(In<TextBlock>(ghost, "GhostTitle").Bounds.Width >= 60, "the title has no room beside the project");

        probe.End(window, DragDropEffects.None);
        window.MouseUp(press, MouseButton.Left);
    }

    // ---- Ctrl+Z behind the editor ----------------------------------------------------------

    /// <summary>
    /// The editor over a task whose deadline was just moved holds the moved date and writes it
    /// back on Save. Ctrl+Z pressed in it, on a control that is not a text box, must leave the
    /// move, its undo entry and the editor as they were; once the editor closes, it undoes.
    /// </summary>
    [AvaloniaFact]
    public void CtrlZBehindTheOpenEditor_LeavesTheMoveTheEntryAndTheEditorAsTheyWere_AndUndoesOnceItCloses()
    {
        using var scene = new Scene(MockupData);
        var window = scene.Window;
        Open(scene);
        var horizon = scene.Shell.Horizon;
        var problemSet = scene.Data.Tasks.GetAll().Single(task => task.Title == "Problem set 7");
        Assert.True(horizon.Move(Assert.IsType<HorizonDeadlineViewModel>(horizon.FindDeadline(problemSet.Id)), horizon.Weeks[4]));
        Render(window);
        var moved = new DateOnly(2026, 12, 2);
        Assert.Equal(moved, DeadlineOf(scene, "Problem set 7"));

        Click(window, Title(window, "Problem set 7"));
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Shell.Calendar.ActiveTaskEditor);
        var completed = In<CheckBox>(window, "TaskCompletedBox");
        Assert.True(completed.Focus());
        Render(window);
        Assert.Same(completed, Focused(window));

        window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, keySymbol: "z");
        Render(window);

        Assert.Equal(moved, DeadlineOf(scene, "Problem set 7"));
        Assert.IsType<DeadlineMoveUndoEntry>(Assert.Single(scene.Shell.Calendar.UndoEntries));
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
        Assert.Equal(moved, DateOnly.FromDateTime(Assert.IsType<DateTimeOffset>(editor.Deadline).Date));
        Assert.False(editor.IsDirty);

        Press(window, Key.Escape);
        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
        window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, keySymbol: "z");
        Render(window);

        Assert.Equal(new DateOnly(2026, 11, 18), DeadlineOf(scene, "Problem set 7"));
        Assert.Empty(scene.Shell.Calendar.UndoEntries);
    }

    // ---- the toast beside the drawers ------------------------------------------------------

    /// <summary>Session notes whose every write fails as a locked database does.</summary>
    private sealed class LockedNotes(ISessionNoteRepository inner) : ISessionNoteRepository
    {
        public void Upsert(SessionNote note) => throw new SqliteException("database is locked", 5);

        public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate) => inner.Remove(blockId, occurrenceDate);

        public SessionNote? Get(CalendarBlockId blockId, DateOnly occurrenceDate) => inner.Get(blockId, occurrenceDate);

        public IReadOnlyList<SessionNote> GetForBlock(CalendarBlockId blockId) => inner.GetForBlock(blockId);

        public IReadOnlyList<SessionNote> GetForTask(TaskId taskId) => inner.GetForTask(taskId);
    }

    /// <summary>
    /// The longest notice the toast shows is the storage-failure sentence (133 characters), here
    /// from a session outcome whose handoff note cannot be written. Beside the open Horizon at the
    /// smallest window it does not fit on one line: it wraps inside the toast, which stays left of
    /// the drawer.
    /// </summary>
    [AvaloniaFact]
    public void AtTheSmallestWindow_ALongNoticeWrapsInsideTheToast_LeftOfTheOpenHorizon()
    {
        using var scene = new Scene(
            MockupData, CalendarViewKind.Week, 1100, 720, notes: seed => new LockedNotes(new InMemorySessionNoteRepository(seed.Blocks)));
        // The toast's time held, so it never goes on real time mid-test (H7 commit 4).
        scene.Shell.Calendar.UndoToastTime = UndoToastTimes.Held;
        var window = scene.Window;
        Open(scene);
        var session = scene.Data.Blocks.GetAll().First(block => block.Date == Today);

        scene.Shell.Calendar.RecordOutcome(session.Id, BlockOutcome.Done, null, "Stopped after the second paragraph");
        Render(window);

        Assert.True(scene.Shell.Calendar.IsUndoToastVisible);
        Assert.False(scene.Shell.Calendar.IsUndoAvailable);
        var text = Visible<TextBlock>(window).Single(block => block.Text == scene.Shell.Calendar.UndoToastText);
        Assert.True(text.Text?.Length >= 130, $"the notice is only {text.Text?.Length} characters");
        var toast = text.GetVisualAncestors().OfType<Border>().First(border => border.Classes.Contains("undoToast"));
        var toastBounds = BoundsIn(toast, window);
        var textBounds = BoundsIn(text, window);
        Assert.True(toastBounds.Contains(textBounds), $"the text ({textBounds}) runs past the toast ({toastBounds})");
        Assert.True(
            toastBounds.Right <= BoundsIn(Drawer(window), window).Left,
            $"the toast ({toastBounds}) reaches under the drawer ({BoundsIn(Drawer(window), window)})");
    }

    /// <summary>
    /// Both drawers open at the smallest window, and a deadline toast: its Undo is covered by
    /// neither, and a click at its centre reaches it.
    /// </summary>
    [AvaloniaFact]
    public void AtTheSmallestWindow_WithBothDrawersOpen_TheToastsUndoIsCoveredByNeither()
    {
        using var scene = new Scene(MockupData, CalendarViewKind.Week, 1100, 720);
        // The toast's time held, so it never goes on real time mid-test (H7 commit 4).
        scene.Shell.Calendar.UndoToastTime = UndoToastTimes.Held;
        var window = scene.Window;
        ShowToastBesideBothDrawers(scene);

        var undo = Visible<Button>(window).Single(button => PeerName(button) == "Undo");
        var bounds = BoundsIn(undo, window);
        Assert.False(bounds.Intersects(BoundsIn(Drawer(window), window)), "the Horizon covers Undo");
        Assert.False(bounds.Intersects(BoundsIn(InboxDrawer(window), window)), "the Inbox covers Undo");
        var hit = window.InputHitTest(bounds.Center) as Visual;
        Assert.True(
            hit is not null && (ReferenceEquals(hit, undo) || hit.GetVisualAncestors().Contains(undo)),
            $"a click at Undo's centre reaches {hit?.GetType().Name} #{(hit as Control)?.Name}");
    }

    /// <summary>Opens the Inbox and the Horizon, then moves Problem set 7 so the deadline toast shows.</summary>
    private static void ShowToastBesideBothDrawers(Scene scene)
    {
        var window = scene.Window;
        Click(window, In<ToggleButton>(window, "InboxRailToggle"));
        Open(scene);
        Assert.True(InboxDrawer(window).IsEffectivelyVisible);
        var horizon = scene.Shell.Horizon;
        var problemSet = scene.Data.Tasks.GetAll().Single(task => task.Title == "Problem set 7");
        Assert.True(horizon.Move(Assert.IsType<HorizonDeadlineViewModel>(horizon.FindDeadline(problemSet.Id)), horizon.Weeks[4]));
        Render(window);
        Assert.True(scene.Shell.Calendar.IsUndoToastVisible);
    }

    // ---- the fixture ----------------------------------------------------------------------

    [AvaloniaFact]
    public void TheScene_GivesTheCultureBack_WhenItsSetupThrows()
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        try
        {
            Assert.Throws<InvalidOperationException>(
                () => new Scene(_ => throw new InvalidOperationException("the seed fails")));
            Assert.Equal("fr-FR", CultureInfo.CurrentCulture.Name);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    // ---- captures --------------------------------------------------------------------------

    [AvaloniaFact]
    public void CaptureHorizonScreens()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        void Save(Window window, string name)
        {
            Render(window);
            var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(Path.Combine(directory!, name), new PngBitmapEncoderOptions());
        }

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800), (1100, 720) })
        {
            using var scene = new Scene(MockupData, CalendarViewKind.Week, width, height);
            Open(scene);
            Save(scene.Window, $"horizon-{width}x{height}.png");
        }

        using (var scene = new Scene(MockupData, CalendarViewKind.Week, 1100, 720))
        {
            Click(scene.Window, In<ToggleButton>(scene.Window, "InboxRailToggle"));
            Open(scene);
            Save(scene.Window, "horizon-with-inbox-1100x720.png");
        }

        using (var scene = new Scene(null, CalendarViewKind.Week, 1280, 800))
        {
            Open(scene);
            Save(scene.Window, "horizon-empty-1280x800.png");
        }
    }

    /// <summary>
    /// The mockup's moment (G3): Draft §2.1, due Friday in WK 45, dragged over WK 47, with the
    /// drag still in progress. The headless platform has no drag loop, so the drag is the probe's:
    /// a real press and move start it, and the window's own drag events carry it over WK 47.
    /// </summary>
    [AvaloniaFact]
    public void CaptureHorizonDrag()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        using var scene = new Scene(MockupData, CalendarViewKind.Week, 1280, 800);
        var window = scene.Window;
        Open(scene);
        var probe = new DragProbe(window);
        var press = StartDragOn(window, probe, Line(window, "Draft §2.1"));
        Assert.Equal(DragDropEffects.Move, probe.At(window, EmptySpaceOf(window, WeekRow(window, 47)), RawDragEventType.DragEnter));
        Assert.Single(Ghosts(window));

        Render(window);
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory!, "horizon-drag-1280x800.png"), new PngBitmapEncoderOptions());

        probe.End(window, DragDropEffects.None);
        window.MouseUp(press, MouseButton.Left);
    }

    /// <summary>The deadline toast beside both open drawers at the smallest window.</summary>
    [AvaloniaFact]
    public void CaptureHorizonToastBesideBothDrawers()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        using var scene = new Scene(MockupData, CalendarViewKind.Week, 1100, 720);
        ShowToastBesideBothDrawers(scene);
        Render(scene.Window);
        var frame = scene.Window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory!, "horizon-toast-both-drawers-1100x720.png"), new PngBitmapEncoderOptions());
    }
}
