using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The session ledger's drawer as the window renders it (H3d): Ctrl+Shift+L and its Meta form, the
/// Horizon's place on the right, the rows newest first with the time in mono and an Undo each, the
/// empty state, the footer, focus, Tab, Escape, the scrim, wrapping at the smallest window, the
/// toast beside it, and what typing a capital L does in a text box. Today is Tuesday 11 August 2026
/// at 2:10 PM (the week runs Monday 10 to Sunday 16 August); en-US. Setup goes through view-model
/// entry points; every action under test is a real click or key press.
/// </summary>
public sealed class LedgerDrawerUiTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);
    private static readonly DateOnly Friday = Tuesday.AddDays(3);

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    /// <summary>A clock the test moves by hand, within today.</summary>
    private sealed class HandClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(Tuesday.ToDateTime(At(14, 10)));

        public DateOnly Today => Tuesday;
    }

    /// <summary>
    /// The window over in-memory stores, in en-US: "Essay" today 9–10 AM, "Lab report" Thursday
    /// 4–5 PM, and "Read chapter" in the Inbox, plus whatever <paramref name="seed"/> adds.
    /// Disposing closes the window and restores the culture.
    /// </summary>
    private sealed class Scene : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;
        private readonly MainWindow? _window;

        public Scene(
            int width = 1440, int height = 960, CalendarViewKind view = CalendarViewKind.Week, Action<Scene>? seed = null)
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                Blocks.Tasks = Tasks;
                Essay = Session(Task("Essay"), Tuesday, At(9), At(10));
                Lab = Session(Task("Lab report"), Thursday, At(16), At(17));
                Reading = Task("Read chapter");
                seed?.Invoke(this);
                Shell = TestShell.Create(tasks: Tasks, blocks: Blocks, clock: Clock);
                Shell.Calendar.ViewKind = view;
                Shell.Calendar.Reload();
                _window = new MainWindow { DataContext = Shell, Width = width, Height = height };
                _window.Show();
                Render();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public HandClock Clock { get; } = new();

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public ShellViewModel Shell { get; }

        public CalendarViewModel Calendar => Shell.Calendar;

        public MainWindow Window => _window ?? throw new InvalidOperationException("The scene has no window.");

        public CalendarBlock Essay { get; }

        public CalendarBlock Lab { get; }

        public TaskItem Reading { get; }

        public TaskItem Task(string title, int minutes = 60)
        {
            var task = TaskItem.Create(title, Clock.Now, estimatedDuration: TimeSpan.FromMinutes(minutes));
            Tasks.Add(task);
            return task;
        }

        public CalendarBlock Session(TaskItem task, DateOnly date, TimeOnly start, TimeOnly end)
        {
            var session = CalendarBlock.CreateTaskSession(task.Id, date, start, end, Clock.Now);
            Blocks.Add(session);
            return session;
        }

        public CalendarBlock Stored(CalendarBlock session)
            => Blocks.GetById(session.Id) ?? throw new InvalidOperationException("The session is gone.");

        /// <summary>Two changes three minutes apart: Essay marked done at 2:10, Lab report unscheduled at 2:13.</summary>
        public void TwoChanges()
        {
            Calendar.RecordOutcome(Essay.Id, BlockOutcome.Done, null);
            Clock.Now = Clock.Now.AddMinutes(3);
            Calendar.UnscheduleBlock(Lab.Id);
            Render();
        }

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
        }

        public void Dispose()
        {
            _window?.Close();
            CultureInfo.CurrentCulture = _previous;
        }
    }

    // ---- lookup -------------------------------------------------------------------------------

    private static IEnumerable<T> Visible<T>(Visual root) where T : Visual
        => root.GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);

    private static T In<T>(Visual root, string name) where T : Control
        => Visible<T>(root).Single(control => control.Name == name);

    private static Border Drawer(Window window)
        => window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "LedgerDrawer");

    private static Border HorizonDrawer(Window window)
        => window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "HorizonDrawer");

    private static Border InboxDrawer(Window window)
        => window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "InboxDrawer");

    private static bool DrawerShows(Window window) => Drawer(window).IsEffectivelyVisible;

    /// <summary>The drawer's rows, top to bottom, as the window shows them.</summary>
    private static List<Control> Rows(Window window)
        => [.. Visible<Control>(Drawer(window)).Where(control => control.Name == "LedgerRow")];

    private static string RowTime(Control row) => In<TextBlock>(row, "LedgerRowTime").Text ?? string.Empty;

    private static string RowDescription(Control row) => In<TextBlock>(row, "LedgerRowDescription").Text ?? string.Empty;

    /// <summary>
    /// A row as it reads: its time, the separator and its words, with the separator's margins as
    /// the spaces either side of it (it stands clear of both).
    /// </summary>
    private static string RowText(Control row)
    {
        var time = In<TextBlock>(row, "LedgerRowTime");
        var separator = In<TextBlock>(row, "LedgerRowSeparator");
        var words = In<TextBlock>(row, "LedgerRowDescription");
        Assert.True(separator.Bounds.Left - time.Bounds.Right >= 4, "the separator touches the time");
        Assert.True(words.Bounds.Left - separator.Bounds.Right >= 4, "the separator touches the words");
        return $"{time.Text} {separator.Text} {words.Text}";
    }

    private static Button RowUndo(Control row) => In<Button>(row, "LedgerRowUndo");

    private static Control Row(Window window, string description)
        => Rows(window).Single(row => RowDescription(row) == description);

    private static Button CloseButton(Window window) => In<Button>(Drawer(window), "LedgerCloseButton");

    private static Rect BoundsIn(Visual visual, Visual host)
        => new(visual.TranslatePoint(default, host)!.Value, visual.Bounds.Size);

    private static string PeerName(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    private static IInputElement? Focused(Window window) => window.FocusManager?.GetFocusedElement();

    private static Control SectionHost(Window window) => In<ContentControl>(window, "SectionHost");

    // ---- input --------------------------------------------------------------------------------

    /// <summary>A real press and release over the control's centre.</summary>
    private static void Click(Scene scene, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), scene.Window);
        Assert.NotNull(centre);
        scene.Window.MouseDown(centre.Value, MouseButton.Left);
        scene.Window.MouseUp(centre.Value, MouseButton.Left);
        scene.Render();
    }

    /// <summary>A real key press and release on the window, with the key's physical key.</summary>
    private static void Press(Scene scene, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var physical = key switch
        {
            Key.Escape => PhysicalKey.Escape,
            Key.Tab => PhysicalKey.Tab,
            Key.Enter => PhysicalKey.Enter,
            Key.L => PhysicalKey.L,
            Key.H => PhysicalKey.H,
            _ => PhysicalKey.None,
        };
        scene.Window.KeyPress(key, modifiers, physical, keySymbol: null);
        scene.Render();
        scene.Window.KeyRelease(key, modifiers, physical, keySymbol: null);
        scene.Render();
    }

    private static void CtrlShiftL(Scene scene) => Press(scene, Key.L, RawInputModifiers.Control | RawInputModifiers.Shift);

    /// <summary>A capital L typed as a person types it: Shift held, the L key down, its text, the key up.</summary>
    private static void TypeCapitalL(Scene scene)
    {
        scene.Window.KeyPress(Key.L, RawInputModifiers.Shift, PhysicalKey.L, keySymbol: "L");
        scene.Window.KeyTextInput("L");
        scene.Window.KeyRelease(Key.L, RawInputModifiers.Shift, PhysicalKey.L, keySymbol: "L");
        scene.Render();
    }

    // ---- the shortcut -------------------------------------------------------------------------

    [AvaloniaFact]
    public void CtrlShiftL_OpensAndClosesTheDrawer_AsDoesTheMetaForm()
    {
        using var scene = new Scene();
        Assert.False(DrawerShows(scene.Window));

        CtrlShiftL(scene);
        Assert.True(DrawerShows(scene.Window));
        Assert.True(scene.Shell.IsLedgerOpen);

        CtrlShiftL(scene);
        Assert.False(DrawerShows(scene.Window));

        Press(scene, Key.L, RawInputModifiers.Meta | RawInputModifiers.Shift);
        Assert.True(DrawerShows(scene.Window));
        Press(scene, Key.L, RawInputModifiers.Meta | RawInputModifiers.Shift);
        Assert.False(DrawerShows(scene.Window));
    }

    [AvaloniaFact]
    public void OpeningTheLedger_ClosesTheHorizon_AndTheReverse_AndTheInboxStaysOpenBesideEither()
    {
        using var scene = new Scene();
        var window = scene.Window;
        Click(scene, In<ToggleButton>(window, "InboxRailToggle"));
        Press(scene, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.True(HorizonDrawer(window).IsEffectivelyVisible);

        CtrlShiftL(scene);

        Assert.True(DrawerShows(window));
        Assert.False(HorizonDrawer(window).IsEffectivelyVisible);
        Assert.True(InboxDrawer(window).IsEffectivelyVisible);
        Assert.False(BoundsIn(Drawer(window), window).Intersects(BoundsIn(InboxDrawer(window), window)));

        Press(scene, Key.H, RawInputModifiers.Control | RawInputModifiers.Shift);

        Assert.False(DrawerShows(window));
        Assert.True(HorizonDrawer(window).IsEffectivelyVisible);
        Assert.True(InboxDrawer(window).IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Escape_ClosesTheLedger_AndFocusGoesBackToTheInvoker_ThenTheInboxOnTheNextPress()
    {
        using var scene = new Scene();
        var window = scene.Window;
        scene.TwoChanges();
        Click(scene, In<ToggleButton>(window, "InboxRailToggle"));
        var invoker = In<Button>(window, "NewTaskButton");
        invoker.Focus();
        scene.Render();
        Assert.Same(invoker, Focused(window));

        CtrlShiftL(scene);
        Assert.True(DrawerShows(window));
        Assert.Same(RowUndo(Rows(window)[0]), Focused(window));

        Press(scene, Key.Escape);

        Assert.False(DrawerShows(window));
        Assert.True(InboxDrawer(window).IsEffectivelyVisible);
        Assert.Same(invoker, Focused(window));

        Press(scene, Key.Escape);
        Assert.False(InboxDrawer(window).IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void OpenedWithNoInvoker_ClosingGivesFocusToAVisibleControlOfTheSection()
    {
        using var scene = new Scene();
        var window = scene.Window;
        window.FocusManager?.Focus(null);
        scene.Render();
        Assert.Null(Focused(window));

        CtrlShiftL(scene);
        Assert.Same(CloseButton(window), Focused(window));
        Press(scene, Key.Escape);

        Assert.False(DrawerShows(window));
        var focused = Assert.IsAssignableFrom<Control>(Focused(window));
        Assert.True(focused.IsEffectivelyVisible, $"focus is on a hidden {focused}");
        Assert.Contains(SectionHost(window), focused.GetVisualAncestors());
    }

    [AvaloniaFact]
    public void OpeningAnEmptyLedger_FocusesItsCloseControl_WhichClosesIt()
    {
        using var scene = new Scene();
        var window = scene.Window;

        CtrlShiftL(scene);

        Assert.Same(CloseButton(window), Focused(window));
        Assert.Equal("Close", PeerName(CloseButton(window)));
        Click(scene, CloseButton(window));
        Assert.False(DrawerShows(window));
    }

    [AvaloniaFact]
    public void CtrlShiftL_UnderTheEditor_DoesNothing_AndOverProjects_OpensTheDrawer()
    {
        using var scene = new Scene();
        var window = scene.Window;
        scene.Calendar.OpenTaskEditorForTask(scene.Reading.Id);
        scene.Render();

        CtrlShiftL(scene);
        Assert.False(DrawerShows(window));
        Assert.NotNull(scene.Calendar.ActiveTaskEditor);
        scene.Calendar.CloseActiveEditor();
        scene.Render();

        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        scene.Render();
        CtrlShiftL(scene);
        Assert.True(DrawerShows(window));
    }

    [AvaloniaFact]
    public void TheScrim_ShowsWhileTheLedgerIsOpen_AndStaysNonModal()
    {
        using var scene = new Scene();
        var window = scene.Window;
        var scrim = window.GetVisualDescendants().OfType<Control>().Single(control => control.Name == "InboxScrim");
        Assert.False(scrim.IsEffectivelyVisible);

        CtrlShiftL(scene);

        Assert.True(scrim.IsEffectivelyVisible);
        Assert.False(scrim.IsHitTestVisible);
    }

    // ---- what it shows ------------------------------------------------------------------------

    [AvaloniaFact]
    public void TheDrawer_ReadsThisSession_ItsRowsNewestFirst_TheTimeInMono_AndTheFooterFromTheKeymap()
    {
        using var scene = new Scene();
        var window = scene.Window;
        scene.TwoChanges();

        CtrlShiftL(scene);

        var drawer = Drawer(window);
        Assert.Contains(Visible<TextBlock>(drawer), block => block.Text == "This session");
        Assert.Equal(
            ["2:13 PM · Unscheduled “Lab report” · Thu 4:00 PM", "2:10 PM · Marked “Essay” done"],
            Rows(window).Select(RowText));
        foreach (var row in Rows(window))
        {
            var time = In<TextBlock>(row, "LedgerRowTime");
            Assert.Contains("IBM Plex Mono", time.FontFamily.ToString(), StringComparison.Ordinal);
            Assert.True(time.FontSize >= 11, $"the time is {time.FontSize}px");
            Assert.True(In<TextBlock>(row, "LedgerRowDescription").FontSize >= 11);
            Assert.Equal("Undo", PeerName(RowUndo(row)));
        }

        var footer = In<TextBlock>(drawer, "LedgerFooterText");
        Assert.Equal("Ctrl+Shift+L toggles this list.", footer.Text);
        Assert.Contains("IBM Plex Mono", footer.FontFamily.ToString(), StringComparison.Ordinal);
        Assert.True(footer.FontSize >= 11, $"the footer is {footer.FontSize}px");
        Assert.DoesNotContain(Visible<TextBlock>(drawer), block => block.Text == "Nothing to undo yet.");
    }

    [AvaloniaFact]
    public void AnEmptyLedger_SaysNothingToUndoYet_AndShowsNoRows()
    {
        using var scene = new Scene();
        var window = scene.Window;

        CtrlShiftL(scene);

        Assert.Contains(Visible<TextBlock>(Drawer(window)), block => block.Text == "Nothing to undo yet.");
        Assert.Empty(Rows(window));
        Assert.Equal("Ctrl+Shift+L toggles this list.", In<TextBlock>(Drawer(window), "LedgerFooterText").Text);
    }

    [AvaloniaFact]
    public void ClickingAnOlderRowsUndo_UndoesThatEntry_ItsRowLeaves_AndFocusMovesToTheRowThatTookItsPlace()
    {
        using var scene = new Scene();
        var window = scene.Window;
        scene.TwoChanges();
        CtrlShiftL(scene);

        Click(scene, RowUndo(Row(window, "Marked “Essay” done")));

        Assert.Equal(BlockOutcome.None, scene.Stored(scene.Essay).Outcome);
        Assert.Null(scene.Blocks.GetById(scene.Lab.Id));
        Assert.Equal(["2:13 PM · Unscheduled “Lab report” · Thu 4:00 PM"], Rows(window).Select(RowText));
        Assert.True(scene.Calendar.IsUndoToastVisible);
        Assert.Equal("Unscheduled “Lab report” · Thu 4:00 PM", scene.Calendar.UndoToastText);
        Assert.Same(RowUndo(Rows(window)[0]), Focused(window));
    }

    [AvaloniaFact]
    public void EnterOnTheLastRowsUndo_UndoesIt_AndFocusGoesToTheCloseControlWhenTheListEmpties()
    {
        using var scene = new Scene();
        var window = scene.Window;
        scene.Calendar.UnscheduleBlock(scene.Lab.Id);
        scene.Render();
        CtrlShiftL(scene);
        Assert.Same(RowUndo(Rows(window)[0]), Focused(window));

        Press(scene, Key.Enter);

        Assert.NotNull(scene.Blocks.GetById(scene.Lab.Id));
        Assert.Empty(Rows(window));
        Assert.Contains(Visible<TextBlock>(Drawer(window)), block => block.Text == "Nothing to undo yet.");
        Assert.Same(CloseButton(window), Focused(window));
    }

    [AvaloniaFact]
    public void AChangeMadeWhileTheDrawerIsOpen_ShowsItsRowAtOnce()
    {
        using var scene = new Scene();
        var window = scene.Window;
        CtrlShiftL(scene);
        Assert.Empty(Rows(window));

        scene.Calendar.UnscheduleBlock(scene.Lab.Id);
        scene.Render();

        Assert.Equal(["2:10 PM · Unscheduled “Lab report” · Thu 4:00 PM"], Rows(window).Select(RowText));
        Assert.DoesNotContain(Visible<TextBlock>(Drawer(window)), block => block.Text == "Nothing to undo yet.");
    }

    [AvaloniaFact]
    public void Tab_ReachesEveryRowsUndo_InOrder_AndShiftTabReachesTheCloseControl()
    {
        using var scene = new Scene();
        var window = scene.Window;
        scene.TwoChanges();
        scene.Calendar.ScheduleTask(scene.Reading.Id, Friday, At(9));
        scene.Render();
        CtrlShiftL(scene);
        var undos = Rows(window).Select(RowUndo).ToList();
        Assert.Equal(3, undos.Count);
        Assert.Same(undos[0], Focused(window));

        Press(scene, Key.Tab);
        Assert.Same(undos[1], Focused(window));
        Press(scene, Key.Tab);
        Assert.Same(undos[2], Focused(window));

        Press(scene, Key.Tab, RawInputModifiers.Shift);
        Press(scene, Key.Tab, RawInputModifiers.Shift);
        Assert.Same(undos[0], Focused(window));
        Press(scene, Key.Tab, RawInputModifiers.Shift);
        Assert.Same(CloseButton(window), Focused(window));
    }

    // ---- the drawer's place and its long rows --------------------------------------------------

    private const string LongTitle =
        "Write the methods section of the lab report on enzyme kinetics, with every figure redrawn and captioned";

    [AvaloniaFact]
    public void TheDrawer_SitsInTheHorizonsPlace_440Wide_AtTheInboxsHeight_AndEndsAboveTheComposer()
    {
        using var scene = new Scene(1100, 720);
        var window = scene.Window;
        scene.Shell.IsInboxOpen = true;
        scene.Render();

        CtrlShiftL(scene);

        var ledger = BoundsIn(Drawer(window), window);
        var inbox = BoundsIn(InboxDrawer(window), window);
        Assert.Equal(440, ledger.Width, 0.5);
        Assert.Equal(inbox.Top, ledger.Top, 0.5);
        var railEdge = BoundsIn(SectionHost(window), window).Left;
        Assert.Equal(inbox.Left - railEdge, window.Bounds.Width - ledger.Right, 0.5);
        var composer = BoundsIn(In<Border>(window, "ComposerStrip"), window);
        Assert.True(ledger.Bottom <= composer.Top, $"the drawer ends at {ledger.Bottom}, the composer starts at {composer.Top}");
        Assert.False(ledger.Intersects(inbox), $"the ledger {ledger} and the Inbox {inbox} overlap");
    }

    /// <summary>
    /// The H3a review's ask for ruling 10, on the rows: at the smallest window, descriptions that
    /// carry a long title wrap inside the drawer, nothing runs past it or scrolls sideways, and each
    /// Undo stays whole, inside the drawer, at the same right edge as the others, on its row.
    /// </summary>
    [AvaloniaFact]
    public void AtTheSmallestWindow_LongDescriptionsWrapInsideTheDrawer_AndEveryUndoStaysWholeAndAligned()
    {
        CalendarBlock? first = null;
        CalendarBlock? second = null;
        using var scene = new Scene(1100, 720, seed: s =>
        {
            first = s.Session(s.Task(LongTitle), Thursday, At(9), At(10));
            second = s.Session(s.Task(LongTitle + " and checked twice"), Friday, At(9), At(10));
        });
        var window = scene.Window;
        scene.Calendar.UnscheduleBlock(Assert.IsType<CalendarBlock>(first).Id);
        scene.Calendar.RecordOutcome(scene.Essay.Id, BlockOutcome.Done, null);
        scene.Calendar.UnscheduleBlock(Assert.IsType<CalendarBlock>(second).Id);
        scene.Render();

        CtrlShiftL(scene);

        var drawer = BoundsIn(Drawer(window), window);
        var rows = Rows(window);
        Assert.Equal(3, rows.Count);
        var undoRights = new List<double>();
        foreach (var row in rows)
        {
            var description = In<TextBlock>(row, "LedgerRowDescription");
            var text = BoundsIn(description, window);
            var undo = BoundsIn(RowUndo(row), window);
            Assert.True(drawer.Contains(text), $"the words ({text}) run past the drawer ({drawer})");
            Assert.True(drawer.Contains(undo), $"Undo ({undo}) runs past the drawer ({drawer})");
            Assert.True(BoundsIn(row, window).Contains(undo), "Undo sits outside its row");
            Assert.True(undo.Left >= text.Right, $"Undo ({undo}) overlaps the words ({text})");
            var word = Visible<TextBlock>(RowUndo(row)).Single();
            Assert.Equal("Undo", word.Text);
            Assert.True(undo.Contains(BoundsIn(word, window)), $"the word ({BoundsIn(word, window)}) runs past its button ({undo})");
            Assert.True(word.DesiredSize.Width <= word.Bounds.Width + 0.5, "the word Undo is cut short");
            Assert.True(undo.Top < text.Top + 10, $"Undo ({undo}) is not on its row's first line ({text})");
            undoRights.Add(undo.Right);
        }

        Assert.All(undoRights, right => Assert.Equal(undoRights[0], right, 0.5));
        var wrapped = In<TextBlock>(Row(window, $"Unscheduled “{LongTitle}” · Thu 9:00 AM"), "LedgerRowDescription");
        Assert.True(
            wrapped.Bounds.Height > In<TextBlock>(Row(window, "Marked “Essay” done"), "LedgerRowDescription").Bounds.Height * 1.5,
            "the long description is on one line");
        var scroller = In<ScrollViewer>(Drawer(window), "LedgerScroll");
        Assert.Equal(ScrollBarVisibility.Disabled, scroller.HorizontalScrollBarVisibility);
        Assert.True(scroller.Extent.Width <= scroller.Viewport.Width + 0.5, "the rows run past the drawer sideways");
    }

    // ---- a capital L in a text box -------------------------------------------------------------

    [AvaloniaFact]
    public void ACapitalL_TypedInTheComposer_TypesL_AndLeavesTheDrawerAlone_WhileCtrlShiftLTogglesItAndTypesNothing()
    {
        using var scene = new Scene();
        var window = scene.Window;
        var composer = In<TextBox>(window, "ComposerInput");
        Click(scene, composer);
        Assert.Same(composer, Focused(window));

        TypeCapitalL(scene);

        Assert.Equal("L", composer.Text);
        Assert.False(DrawerShows(window));

        CtrlShiftL(scene);

        Assert.True(DrawerShows(window));
        Assert.Equal("L", composer.Text);
    }

    [AvaloniaFact]
    public void ACapitalL_TypedInATasksTitleBox_TypesL_AndLeavesTheDrawerAlone()
    {
        using var scene = new Scene();
        var window = scene.Window;
        scene.Calendar.OpenTaskEditorForTask(scene.Reading.Id);
        scene.Render();
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Calendar.ActiveTaskEditor);
        editor.Title = string.Empty;
        scene.Render();
        var title = In<TextBox>(window, "TaskTitleBox");
        Assert.Same(title, Focused(window));

        TypeCapitalL(scene);

        Assert.Equal("L", title.Text);
        Assert.False(DrawerShows(window));
    }

    [AvaloniaFact]
    public void ACapitalL_TypedInASessionsNoteBox_TypesL_AndLeavesTheDrawerAlone()
    {
        using var scene = new Scene();
        var window = scene.Window;
        scene.Shell.OpenDesk(scene.Essay.Id, Tuesday);
        scene.Render();
        var note = In<TextBox>(window, "DeskHandoffField");
        Click(scene, note);
        Assert.Same(note, Focused(window));

        TypeCapitalL(scene);

        Assert.Equal("L", note.Text);
        Assert.False(DrawerShows(window));
        Assert.True(scene.Shell.IsDeskActive);
    }

    // ---- the toast beside the drawer (ruling 10) -----------------------------------------------

    private static Border Toast(Window window)
        => Visible<Border>(window).Single(border => border.Classes.Contains("undoToast"));

    private static TextBlock ToastMessage(Window window)
        => Visible<TextBlock>(Toast(window)).Single(block => block.Text == ((ShellViewModel)window.DataContext!).Calendar.UndoToastText);

    private static Button ToastUndo(Window window) => Visible<Button>(Toast(window)).Single(button => PeerName(button) == "Undo");

    /// <summary>True when a press at <paramref name="point"/> lands on <paramref name="target"/> or inside it.</summary>
    private static bool Reaches(Window window, Point point, Visual target)
        => window.InputHitTest(point) is Visual hit && (ReferenceEquals(hit, target) || hit.GetVisualAncestors().Contains(target));

    [AvaloniaFact]
    public void AtTheSmallestWindow_TheToastStandsBesideTheOpenLedger_AndItsUndoTakesAClick()
    {
        using var scene = new Scene(1100, 720);
        var window = scene.Window;
        CtrlShiftL(scene);

        scene.Calendar.UnscheduleBlock(scene.Lab.Id);
        scene.Render();

        var toast = BoundsIn(Toast(window), window);
        Assert.False(toast.Intersects(BoundsIn(Drawer(window), window)), $"the drawer covers the toast ({toast})");
        Click(scene, ToastUndo(window));
        Assert.NotNull(scene.Blocks.GetById(scene.Lab.Id));
    }

    /// <summary>
    /// Ruling 10's case: the smallest window, a full Inbox and the ledger open, the composer's hint
    /// row showing, and a toast whose words carry a long title. Neither drawer covers any of it: the
    /// ledger stands clear of it, and where the Inbox and the toast share room the toast is drawn on
    /// top, so its words and its Undo are seen and take a press.
    /// </summary>
    [AvaloniaFact]
    public void AtTheSmallestWindow_WithAFullInbox_TheLedgerOpen_AndTheHintRowShowing_NeitherDrawerCoversTheToast()
    {
        CalendarBlock? longOne = null;
        using var scene = new Scene(1100, 720, seed: s =>
        {
            for (var index = 1; index <= 12; index++)
            {
                s.Task($"Inbox task {index}");
            }

            longOne = s.Session(s.Task(LongTitle), Thursday, At(9), At(10));
        });
        var window = scene.Window;
        Click(scene, In<ToggleButton>(window, "InboxRailToggle"));
        CtrlShiftL(scene);
        scene.Shell.Chat.InputText = "Finish the deck before Friday, about 2 hours";
        scene.Render();
        Assert.True(In<Control>(window, "ComposerHintsRow").IsEffectivelyVisible, "the hint row is not showing");
        var inbox = BoundsIn(InboxDrawer(window), window);
        Assert.Equal(520, inbox.Height, 0.5);

        scene.Calendar.UnscheduleBlock(Assert.IsType<CalendarBlock>(longOne).Id);
        scene.Render();

        var toast = Toast(window);
        var message = ToastMessage(window);
        var undo = ToastUndo(window);
        Assert.False(BoundsIn(toast, window).Intersects(BoundsIn(Drawer(window), window)), "the ledger covers the toast");
        var words = BoundsIn(message, window);
        foreach (var point in new[] { words.TopLeft + new Point(2, 2), words.Center, words.BottomLeft + new Point(2, -2), words.TopRight + new Point(-2, 2) })
        {
            Assert.True(Reaches(window, point, toast), $"a press on the toast's words at {point} lands elsewhere");
        }

        var bounds = BoundsIn(undo, window);
        // Its centre and its left and right ends, clear of the rounded corners.
        foreach (var point in new[] { bounds.Center, new Point(bounds.Left + 8, bounds.Center.Y), new Point(bounds.Right - 8, bounds.Center.Y) })
        {
            Assert.True(Reaches(window, point, undo), $"a press on Undo at {point} lands elsewhere");
        }

        Click(scene, undo);
        Assert.NotNull(scene.Blocks.GetById(Assert.IsType<CalendarBlock>(longOne).Id));
    }

    // ---- captures (opt-in; BEBOOSTED_SCREENSHOT_DIR) ------------------------------------------

    [AvaloniaFact]
    public void CaptureLedgerScreens()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        void Save(Scene scene, string name)
        {
            scene.Render();
            var frame = scene.Window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(Path.Combine(directory!, name), new PngBitmapEncoderOptions());
        }

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800), (1100, 720) })
        {
            CalendarBlock? longOne = null;
            using var scene = new Scene(width, height, seed: s => longOne = s.Session(s.Task(LongTitle), Friday, At(9), At(10)));
            SeveralKinds(scene, Assert.IsType<CalendarBlock>(longOne));
            CtrlShiftL(scene);
            Save(scene, $"ledger-{width}x{height}.png");
        }

        using (var scene = new Scene(1280, 800))
        {
            CtrlShiftL(scene);
            Save(scene, "ledger-empty-1280x800.png");
        }

        using (var scene = new Scene(1100, 720, seed: s =>
        {
            for (var index = 1; index <= 12; index++)
            {
                s.Task($"Inbox task {index}");
            }

            s.Session(s.Task(LongTitle), Thursday, At(9), At(10));
        }))
        {
            // Opened from its view model, so no pointer rests on the rail to raise a tooltip.
            scene.Shell.IsInboxOpen = true;
            scene.Render();
            CtrlShiftL(scene);
            scene.Shell.Chat.InputText = "Finish the deck before Friday, about 2 hours";
            scene.Render();
            var longOne = scene.Blocks.GetAll().Single(block => block.Date == Thursday && block.StartTime == At(9));
            scene.Calendar.UnscheduleBlock(longOne.Id);
            Save(scene, "ledger-toast-inbox-hints-1100x720.png");
        }
    }

    /// <summary>Rows of several kinds, minutes apart, one of them long: done, moved, scheduled, unscheduled.</summary>
    private static void SeveralKinds(Scene scene, CalendarBlock longOne)
    {
        scene.Clock.Now = new DateTimeOffset(Tuesday.ToDateTime(At(9, 55)));
        scene.Calendar.ScheduleTask(scene.Reading.Id, Friday, At(14));
        scene.Clock.Now = new DateTimeOffset(Tuesday.ToDateTime(At(10, 20)));
        scene.Calendar.UnscheduleBlock(longOne.Id);
        scene.Clock.Now = new DateTimeOffset(Tuesday.ToDateTime(At(10, 31)));
        scene.Calendar.MoveBlock(scene.Lab.Id, Thursday, At(17));
        scene.Clock.Now = new DateTimeOffset(Tuesday.ToDateTime(At(10, 42)));
        scene.Calendar.RecordOutcome(scene.Essay.Id, BlockOutcome.Done, null);
        // The drawer alone, as the mockup draws it: the last change's toast has had its 10 seconds.
        scene.Calendar.ExpireUndoToast();
        scene.Render();
    }
}
