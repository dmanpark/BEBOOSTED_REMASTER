using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The owner's ruling at Program close (H7): the undo toast keeps its place above the drawers, and
/// a × after its Undo (32×32, named Dismiss, the drawers' close glyph) hides it at once, as its 10
/// seconds running out does; its entry stays on the ledger. Escape does not touch the toast, and a
/// click on its words does nothing. And its 10 seconds run whenever it shows on the Calendar, also
/// when it was left up on leaving the Calendar or raised from Projects (final review, item 74).
/// The scene is ruling 10's: the smallest window (1100×720), a full Inbox open, the composer's hint
/// row showing, and a toast whose words carry a long title; with the ledger open too, the toast
/// covers the Inbox's Plan… and Priority Sort. Today is Tuesday 11 August 2026 at 2:10 PM; en-US.
/// Setup goes through view-model entry points; every action under test is a real click or key.
/// </summary>
public sealed class UndoToastDismissalUiTests
{
    private static readonly DateOnly Tuesday = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Thursday = Tuesday.AddDays(2);

    private const string LongTitle =
        "Write the methods section of the lab report on enzyme kinetics, with every figure redrawn and captioned";

    private static TimeOnly At(int hour, int minute = 0) => new(hour, minute);

    /// <summary>A clock that stays at 2:10 PM today.</summary>
    private sealed class StillClock : IClock
    {
        public DateTimeOffset Now { get; } = new(Tuesday.ToDateTime(At(14, 10)));

        public DateOnly Today => Tuesday;
    }

    /// <summary>
    /// The window at 1100×720 over in-memory stores, in en-US: twelve tasks in the Inbox, "Essay"
    /// today 9–10 AM, and the long-titled session Thursday 9–10 AM. Disposing closes the window and
    /// restores the culture.
    /// </summary>
    private sealed class Scene : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;
        private readonly MainWindow? _window;

        public Scene()
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                Blocks.Tasks = Tasks;
                for (var index = 1; index <= 12; index++)
                {
                    Task($"Inbox task {index}");
                }

                Essay = Session(Task("Essay"), Tuesday, At(9), At(10));
                Long = Session(Task(LongTitle), Thursday, At(9), At(10));
                Shell = TestShell.Create(tasks: Tasks, blocks: Blocks, clock: Clock);
                // The toast's time held, so it never goes on real time mid-test (H7 commit 4).
                Shell.Calendar.UndoToastTime = UndoToastTimes.Held;
                Shell.Calendar.ViewKind = CalendarViewKind.Week;
                Shell.Calendar.Reload();
                _window = new MainWindow { DataContext = Shell, Width = 1100, Height = 720 };
                _window.Show();
                Render();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public StillClock Clock { get; } = new();

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public ShellViewModel Shell { get; }

        public CalendarViewModel Calendar => Shell.Calendar;

        public MainWindow Window => _window ?? throw new InvalidOperationException("The scene has no window.");

        public CalendarBlock Essay { get; }

        public CalendarBlock Long { get; }

        /// <summary>Whether the long-titled session is on the calendar (its unscheduling undone).</summary>
        public bool LongIsScheduled => Blocks.GetById(Long.Id) is not null;

        public TaskItem Task(string title)
        {
            var task = TaskItem.Create(title, Clock.Now, estimatedDuration: TimeSpan.FromMinutes(60));
            Tasks.Add(task);
            return task;
        }

        public CalendarBlock Session(TaskItem task, DateOnly date, TimeOnly start, TimeOnly end)
        {
            var session = CalendarBlock.CreateTaskSession(task.Id, date, start, end, Clock.Now);
            Blocks.Add(session);
            return session;
        }

        /// <summary>
        /// Ruling 10's case: the Inbox open (from its view model, so no pointer rests on the rail),
        /// the ledger too when asked, the composer's hint row showing, and the long session
        /// unscheduled, whose toast wraps to two lines.
        /// </summary>
        public void RaiseTheToast(bool withTheLedger)
        {
            Shell.IsInboxOpen = true;
            Render();
            if (withTheLedger)
            {
                Shell.ToggleLedgerCommand.Execute(null);
                Render();
            }

            Shell.Chat.InputText = "Finish the deck before Friday, about 2 hours";
            Render();
            Calendar.UnscheduleBlock(Long.Id);
            Render();
            Assert.True(In<Control>(Window, "ComposerHintsRow").IsEffectivelyVisible, "the hint row is not showing");
            Assert.True(ToastShows(Window), "the toast is not showing");
            Assert.False(LongIsScheduled);
        }

        public void Show(AppSection section)
        {
            Shell.NavigateCommand.Execute(section);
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

    private static bool ToastShows(Window window)
        => Visible<Border>(window).Any(border => border.Classes.Contains("undoToast"));

    private static Border Toast(Window window)
        => Visible<Border>(window).Single(border => border.Classes.Contains("undoToast"));

    private static TextBlock ToastMessage(Window window)
        => Visible<TextBlock>(Toast(window)).Single(block => block.Text == ((ShellViewModel)window.DataContext!).Calendar.UndoToastText);

    private static Button ToastButton(Window window, string name)
        => Visible<Button>(Toast(window)).Single(button => PeerName(button) == name);

    private static Button ToastUndo(Window window) => ToastButton(window, "Undo");

    private static Button ToastDismiss(Window window) => ToastButton(window, "Dismiss");

    private static Border InboxDrawer(Window window) => In<Border>(window, "InboxDrawer");

    private static Button PlanButton(Window window)
        => Visible<Button>(InboxDrawer(window)).Single(button => button.Content as string == "Plan…");

    private static string PeerName(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    private static IInputElement? Focused(Window window) => window.FocusManager?.GetFocusedElement();

    private static Point CentreOf(Control control, Window window)
        => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException("The control is not in the window.");

    /// <summary>True when a press at <paramref name="point"/> lands on <paramref name="target"/> or inside it.</summary>
    private static bool Reaches(Window window, Point point, Visual target)
        => window.InputHitTest(point) is Visual hit && (ReferenceEquals(hit, target) || hit.GetVisualAncestors().Contains(target));

    private static bool IsTheInboxsCaptureBox(Scene scene, IInputElement? element)
        => element is TextBox box && box.GetVisualAncestors().Contains(InboxDrawer(scene.Window));

    // ---- input --------------------------------------------------------------------------------

    /// <summary>A real press and release at <paramref name="point"/>, the window drawn after.</summary>
    private static void ClickAt(Scene scene, Point point)
    {
        scene.Window.MouseDown(point, MouseButton.Left);
        scene.Window.MouseUp(point, MouseButton.Left);
        scene.Render();
    }

    private static void Click(Scene scene, Control control) => ClickAt(scene, CentreOf(control, scene.Window));

    /// <summary>
    /// A real double click at <paramref name="point"/>: two presses and releases in quick
    /// succession, the window drawn after each, as the first click's change lands before the second.
    /// </summary>
    private static void DoubleClickAt(Scene scene, Point point)
    {
        ClickAt(scene, point);
        ClickAt(scene, point);
    }

    /// <summary>A real key press and release on the window, with the key's physical key.</summary>
    private static void Press(Scene scene, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var physical = key switch
        {
            Key.Escape => PhysicalKey.Escape,
            Key.Tab => PhysicalKey.Tab,
            Key.Enter => PhysicalKey.Enter,
            Key.Z => PhysicalKey.Z,
            _ => PhysicalKey.None,
        };
        scene.Window.KeyPress(key, modifiers, physical, keySymbol: null);
        scene.Render();
        scene.Window.KeyRelease(key, modifiers, physical, keySymbol: null);
        scene.Render();
    }

    /// <summary>
    /// Enter held down: its first key-down and then <paramref name="repeats"/> auto-repeats, each a
    /// key-down with no key-up between them, the window drawn after each.
    /// </summary>
    private static void HoldEnter(Scene scene, int repeats)
    {
        for (var press = 0; press <= repeats; press++)
        {
            scene.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, keySymbol: "\r");
            scene.Render();
        }
    }

    private static void ReleaseEnter(Scene scene)
    {
        scene.Window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, keySymbol: "\r");
        scene.Render();
    }

    // ---- the × --------------------------------------------------------------------------------

    [AvaloniaFact]
    public void TheToastsDismiss_Is32By32_AndNamedDismiss()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: true);

        var dismiss = ToastDismiss(scene.Window);

        Assert.Equal(32, dismiss.Bounds.Width, 0.5);
        Assert.Equal(32, dismiss.Bounds.Height, 0.5);
        Assert.Equal("Dismiss", PeerName(dismiss));
    }

    /// <summary>
    /// The re-review's N1: × keeps the icon style's rounded look, so its keyboard focus ring is
    /// rounded as every other button's is; only its hit area is square. Its radius is the drawers'
    /// close control's, on the button and on the border that draws its ring.
    /// </summary>
    [AvaloniaFact]
    public void TheToastsDismiss_IsRoundedAsTheDrawersCloseControlIs()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: true);
        var dismiss = ToastDismiss(scene.Window);
        var close = In<Button>(scene.Window, "LedgerCloseButton");

        Assert.NotEqual(default, close.CornerRadius);
        Assert.Equal(close.CornerRadius, dismiss.CornerRadius);
        var ring = dismiss.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "PART_ButtonBorder");
        Assert.Equal(close.CornerRadius, ring.CornerRadius);
    }

    /// <summary>
    /// The whole 32×32 takes a press, not only the 12×12 glyph (review N3), its corners included
    /// (its hit area is square, though × is drawn rounded): a real click in its lower right corner,
    /// 15 px right of and below its centre (in its reach into the toast's padding), hides the toast.
    /// </summary>
    [AvaloniaFact]
    public void AClickInsideDismisssHitArea_OutsideItsGlyph_HidesTheToast()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: true);
        var dismiss = ToastDismiss(scene.Window);
        var corner = CentreOf(dismiss, scene.Window) + new Point(15, 15);
        var bounds = new Rect(dismiss.TranslatePoint(default, scene.Window) ?? default, dismiss.Bounds.Size);
        Assert.True(bounds.Contains(corner), $"the point {corner} is not inside Dismiss's bounds {bounds}");

        ClickAt(scene, corner);

        Assert.False(ToastShows(scene.Window), "a click inside the 32×32, outside the glyph, left the toast showing");
    }

    [AvaloniaFact]
    public void AClickOnDismiss_HidesTheToast_AndAClickThenReachesTheInboxsPlanButton()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: true);
        var window = scene.Window;
        var plan = CentreOf(PlanButton(window), window);
        Assert.True(Reaches(window, plan, Toast(window)), "the toast does not cover Plan…: not ruling 10's case");

        Click(scene, ToastDismiss(window));

        Assert.False(ToastShows(window), "Dismiss left the toast showing");
        Assert.False(scene.LongIsScheduled);
        Assert.Single(scene.Shell.Ledger.Rows);
        Assert.True(scene.Shell.IsInboxOpen);
        Assert.True(Reaches(window, plan, PlanButton(window)), "Plan… is still covered");

        ClickAt(scene, plan);

        Assert.True(scene.Calendar.HasDraft, "the click did not reach Plan…");
    }

    [AvaloniaFact]
    public void AfterDismiss_CtrlZStillUndoesTheEntry()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: true);
        Click(scene, ToastDismiss(scene.Window));
        Assert.False(ToastShows(scene.Window), "Dismiss left the toast showing");
        Assert.False(IsTheInboxsCaptureBox(scene, Focused(scene.Window)), "focus is in a text box, which keeps Ctrl+Z");

        Press(scene, Key.Z, RawInputModifiers.Control);

        Assert.True(scene.LongIsScheduled, "Ctrl+Z did not undo the dismissed toast's entry");
        Assert.Empty(scene.Shell.Ledger.Rows);
    }

    [AvaloniaFact]
    public void Tab_ReachesDismissAfterUndo()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: false);
        var undo = ToastUndo(scene.Window);
        Assert.True(undo.Focus(NavigationMethod.Tab), "the toast's Undo did not take focus");
        scene.Render();

        Press(scene, Key.Tab);

        Assert.Same(ToastDismiss(scene.Window), Focused(scene.Window));
    }

    // ---- what does not dismiss it ---------------------------------------------------------------

    [AvaloniaFact]
    public void EscapeWithTheToastUpAndTheInboxOpen_ClosesTheInbox_AndLeavesTheToast()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: false);

        Press(scene, Key.Escape);

        Assert.False(scene.Shell.IsInboxOpen, "Escape did not close the Inbox");
        Assert.True(ToastShows(scene.Window), "Escape took the toast");
    }

    [AvaloniaFact]
    public void AClickOnTheToastsWords_DoesNothing()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: true);

        Click(scene, ToastMessage(scene.Window));

        Assert.True(ToastShows(scene.Window), "a click on the toast's words took the toast");
        Assert.False(scene.LongIsScheduled);
        Assert.Single(scene.Shell.Ledger.Rows);
    }

    [AvaloniaFact]
    public void AClickOnTheToastsUndo_StillUndoes()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: true);

        Click(scene, ToastUndo(scene.Window));

        Assert.True(scene.LongIsScheduled, "the toast's Undo did not undo");
        Assert.Empty(scene.Shell.Ledger.Rows);
    }

    // ---- one press does one thing: a double click on the toast's buttons ----------------------

    // At 1100×720 with the Horizon or the ledger open, the toast centres over the Inbox; still, its
    // × and Undo never lie over Plan… or Priority Sort, always to their right. What lies under them
    // once the toast hides can be the week grid or the Inbox's empty footer; with this long toast it
    // is the week's days area, where a click on an empty slot opens a new session's editor. The
    // stop does not depend on what is under them.

    private static Control DaysArea(Window window) => In<Control>(window, "DaysArea");

    [AvaloniaFact]
    public void ADoubleClickOnDismiss_HidesTheToast_AndItsSecondPressReachesNothingBeneath()
    {
        using var longDoubleClickWindow = HeadlessClicks.LongDoubleClickWindow();
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: true);
        var window = scene.Window;
        var point = CentreOf(ToastDismiss(window), window);

        DoubleClickAt(scene, point);

        Assert.False(ToastShows(window), "a double click on Dismiss left the toast showing");
        Assert.True(scene.Calendar.ActiveTaskEditor is null, "the second press reached the calendar: a new session's editor opened");
        Assert.True(Reaches(window, point, DaysArea(window)), "the calendar's days area is not under Dismiss");
        Assert.False(scene.Calendar.HasDraft);
        Assert.True(scene.Shell.IsInboxOpen);
        Assert.False(scene.LongIsScheduled);
        Assert.Single(scene.Shell.Ledger.Rows);

        // A later single press there works as normal: it reaches the calendar.
        ClickAt(scene, point + new Point(8, 0));

        Assert.NotNull(scene.Calendar.ActiveTaskEditor);
    }

    [AvaloniaFact]
    public void ADoubleClickOnUndo_UndoesExactlyOnce_AndItsSecondPressReachesNothingBeneath()
    {
        using var longDoubleClickWindow = HeadlessClicks.LongDoubleClickWindow();
        using var scene = new Scene();
        scene.Calendar.UnscheduleBlock(scene.Essay.Id);
        scene.RaiseTheToast(withTheLedger: true);
        var window = scene.Window;
        Assert.Equal(2, scene.Shell.Ledger.Rows.Count);
        var point = CentreOf(ToastUndo(window), window);

        DoubleClickAt(scene, point);

        Assert.True(scene.LongIsScheduled, "the toast's Undo did not undo");
        Assert.Null(scene.Blocks.GetById(scene.Essay.Id));
        Assert.Single(scene.Shell.Ledger.Rows);
        Assert.False(ToastShows(window), "the toast still shows after its entry was undone");
        Assert.True(scene.Calendar.ActiveTaskEditor is null, "the second press reached the calendar: a new session's editor opened");
        Assert.True(Reaches(window, point, DaysArea(window)), "the calendar's days area is not under Undo");
        Assert.False(scene.Calendar.HasDraft);
        Assert.True(scene.Shell.IsInboxOpen);
    }

    [AvaloniaFact]
    public void AfterADoubleClickOnDismiss_ASingleClickOnPlanWorks()
    {
        using var longDoubleClickWindow = HeadlessClicks.LongDoubleClickWindow();
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: true);
        var window = scene.Window;
        DoubleClickAt(scene, CentreOf(ToastDismiss(window), window));
        Assert.False(ToastShows(window), "a double click on Dismiss left the toast showing");

        Click(scene, PlanButton(window));

        Assert.True(scene.Calendar.HasDraft, "the click did not reach Plan…");
    }

    /// <summary>
    /// The stop lets go (review M1): after a double click on ×, a later double click elsewhere keeps
    /// its second press. A real double click on the first word of the composer's text selects that
    /// word, which takes the second press.
    /// </summary>
    [AvaloniaFact]
    public void AfterADoubleClickOnDismiss_ADoubleClickOnAWordInTheComposer_SelectsIt()
    {
        using var longDoubleClickWindow = HeadlessClicks.LongDoubleClickWindow();
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: true);
        var window = scene.Window;
        DoubleClickAt(scene, CentreOf(ToastDismiss(window), window));
        Assert.False(ToastShows(window), "a double click on Dismiss left the toast showing");
        var composer = In<TextBox>(window, "ComposerInput");
        Assert.StartsWith("Finish ", composer.Text, StringComparison.Ordinal);
        var onFinish = composer.TranslatePoint(new Point(14, composer.Bounds.Height / 2), window)
            ?? throw new InvalidOperationException("The composer is not in the window.");

        DoubleClickAt(scene, onFinish);

        // The selection as its range: the box's SelectedText reads empty here though the range is set.
        var start = Math.Min(composer.SelectionStart, composer.SelectionEnd);
        var end = Math.Max(composer.SelectionStart, composer.SelectionEnd);
        Assert.Equal("Finish", composer.Text?[start..end]);
    }

    // ---- focus --------------------------------------------------------------------------------

    /// <summary>Focus moved from where it is onto the toast's Undo, as Tab moves it, then a real Tab to ×.</summary>
    private static void TabToDismiss(Scene scene)
    {
        Assert.True(ToastUndo(scene.Window).Focus(NavigationMethod.Tab), "the toast's Undo did not take focus");
        scene.Render();
        Press(scene, Key.Tab);
        Assert.Same(ToastDismiss(scene.Window), Focused(scene.Window));
    }

    [AvaloniaFact]
    public void EnterOnDismiss_GivesFocusBackToWhereItWasBeforeItEnteredTheToast()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: false);
        var before = Focused(scene.Window);
        Assert.True(IsTheInboxsCaptureBox(scene, before), $"focus starts on {before}");
        TabToDismiss(scene);

        Press(scene, Key.Enter);

        Assert.False(ToastShows(scene.Window), "Enter on Dismiss left the toast showing");
        Assert.Same(before, Focused(scene.Window));
    }

    [AvaloniaFact]
    public void AClickOnDismiss_LeavesFocusWhereItWas()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: false);
        var before = Focused(scene.Window);
        Assert.True(IsTheInboxsCaptureBox(scene, before), $"focus starts on {before}");

        Click(scene, ToastDismiss(scene.Window));

        Assert.False(ToastShows(scene.Window), "Dismiss left the toast showing");
        Assert.Same(before, Focused(scene.Window));
    }

    /// <summary>
    /// Focus on an older row's Undo in the ledger, then on the toast's ×; that older entry is
    /// undone from elsewhere, and its row (and the Undo focus came from) leaves. Enter on × then
    /// gives focus to the section's first control, the fallback the right-hand drawers use.
    /// </summary>
    [AvaloniaFact]
    public void WhenWhereFocusWasHasGone_EnterOnDismissGivesFocusToTheSectionsFirstControl()
    {
        using var scene = new Scene();
        scene.Calendar.UnscheduleBlock(scene.Essay.Id);
        scene.RaiseTheToast(withTheLedger: true);
        Assert.True(
            Focused(scene.Window) is Button { Name: "LedgerRowUndo", DataContext: LedgerRowViewModel row }
                && row.Description.Contains("Essay", StringComparison.Ordinal),
            $"focus starts on {Focused(scene.Window)}");
        TabToDismiss(scene);
        scene.Calendar.UndoEntry(scene.Calendar.UndoEntries[0]);
        scene.Render();
        Assert.Single(scene.Shell.Ledger.Rows);
        Assert.True(ToastShows(scene.Window), "undoing the older entry took the toast");
        Assert.Same(ToastDismiss(scene.Window), Focused(scene.Window));

        Press(scene, Key.Enter);

        Assert.False(ToastShows(scene.Window), "Enter on Dismiss left the toast showing");
        var sectionHost = In<ContentControl>(scene.Window, "SectionHost");
        var first = sectionHost.GetVisualDescendants().OfType<Control>()
            .First(control => control.Focusable && control.IsEffectivelyVisible && control.IsEffectivelyEnabled);
        Assert.Same(first, Focused(scene.Window));
    }

    /// <summary>
    /// The re-review's N3: a key that went down on × and never came up (Alt held there, then Alt+Tab
    /// away, so the window never sees its key-up) is not waited on. A later real click on × gives
    /// focus back to where it was at once, as any click does.
    /// </summary>
    [AvaloniaFact]
    public void AKeyDownOnDismissWhoseKeyUpNeverCame_DoesNotHoldBackALaterClick()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: false);
        var before = Focused(scene.Window);
        Assert.True(IsTheInboxsCaptureBox(scene, before), $"focus starts on {before}");
        TabToDismiss(scene);
        scene.Window.KeyPress(Key.LeftAlt, RawInputModifiers.Alt, PhysicalKey.AltLeft, keySymbol: null);
        scene.Render();
        Assert.Same(ToastDismiss(scene.Window), Focused(scene.Window));

        Click(scene, ToastDismiss(scene.Window));

        Assert.False(ToastShows(scene.Window), "Dismiss left the toast showing");
        Assert.Same(before, Focused(scene.Window));
    }

    // ---- Enter held on × (review I1) -------------------------------------------------------------

    /// <summary>
    /// Two changes on the open ledger, focus on the older row's Undo, then real Tabs to the toast's
    /// Undo and its ×. Enter held there: its first key-down hides the toast, and its repeats reach
    /// nothing, so the older change is not undone; once Enter comes up, focus is on that row's Undo.
    /// </summary>
    [AvaloniaFact]
    public void EnterHeldOnDismiss_ReachedFromALedgerRowsUndo_UndoesNothing_AndFocusGoesBackAtTheKeyUp()
    {
        using var scene = new Scene();
        scene.Calendar.UnscheduleBlock(scene.Essay.Id);
        scene.RaiseTheToast(withTheLedger: true);
        var window = scene.Window;
        var olderUndo = Assert.IsType<Button>(Focused(window));
        Assert.True(
            olderUndo is { Name: "LedgerRowUndo", DataContext: LedgerRowViewModel row } && row.Description.Contains("Essay", StringComparison.Ordinal),
            $"focus starts on {olderUndo}");
        Press(scene, Key.Tab);
        Assert.Same(ToastUndo(window), Focused(window));
        Press(scene, Key.Tab);
        Assert.Same(ToastDismiss(window), Focused(window));

        HoldEnter(scene, repeats: 4);

        Assert.False(ToastShows(window), "Enter on Dismiss left the toast showing");
        Assert.Equal(2, scene.Shell.Ledger.Rows.Count);
        Assert.Null(scene.Blocks.GetById(scene.Essay.Id));
        Assert.False(scene.LongIsScheduled);

        ReleaseEnter(scene);

        Assert.Same(olderUndo, Focused(window));
        Assert.Equal(2, scene.Shell.Ledger.Rows.Count);
    }

    /// <summary>
    /// Text in the composer, focus on its Send, then a real Shift+Tab back to the toast's × (the
    /// toast comes before the composer). Enter held there: nothing is sent; once Enter comes up,
    /// focus is on Send, and the text is still there.
    /// </summary>
    [AvaloniaFact]
    public void EnterHeldOnDismiss_ReachedFromTheComposersSend_SendsNothing_AndFocusGoesBackAtTheKeyUp()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: false);
        var window = scene.Window;
        var typed = scene.Shell.Chat.InputText;
        var send = Visible<Button>(In<Border>(window, "ComposerStrip")).Single(button => PeerName(button) == "Send message");
        Assert.True(send.Focus(NavigationMethod.Tab), "Send did not take focus");
        scene.Render();
        Press(scene, Key.Tab, RawInputModifiers.Shift);
        Assert.Same(ToastDismiss(window), Focused(window));

        HoldEnter(scene, repeats: 4);

        Assert.False(ToastShows(window), "Enter on Dismiss left the toast showing");
        Assert.Equal(typed, scene.Shell.Chat.InputText);
        Assert.Empty(scene.Shell.Chat.Items);

        ReleaseEnter(scene);

        Assert.Same(send, Focused(window));
        Assert.Equal(typed, scene.Shell.Chat.InputText);
        Assert.Empty(scene.Shell.Chat.Items);
    }

    // ---- the toast forgets where focus came from once it hides (review N5) -----------------------

    [AvaloniaFact]
    public void WhenTheToastHidesByItsUndo_ItNoLongerHoldsWhereFocusCameFrom()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: false);
        Assert.True(ToastUndo(scene.Window).Focus(NavigationMethod.Tab), "the toast's Undo did not take focus");
        scene.Render();
        Assert.True(scene.Window.HoldsWhereFocusCameFromIntoTheToast, "focus entering the toast was not recorded");

        Press(scene, Key.Enter);

        Assert.False(ToastShows(scene.Window), "the toast still shows after its entry was undone");
        Assert.False(scene.Window.HoldsWhereFocusCameFromIntoTheToast);
    }

    [AvaloniaFact]
    public void WhenTheToastHidesByItsTime_ItNoLongerHoldsWhereFocusCameFrom()
    {
        using var scene = new Scene();
        scene.RaiseTheToast(withTheLedger: false);
        Assert.True(ToastUndo(scene.Window).Focus(NavigationMethod.Tab), "the toast's Undo did not take focus");
        scene.Render();
        Assert.True(scene.Window.HoldsWhereFocusCameFromIntoTheToast, "focus entering the toast was not recorded");

        // What the toast's timer calls at the end of its 10 seconds.
        scene.Calendar.ExpireUndoToast();
        scene.Render();

        Assert.False(ToastShows(scene.Window));
        Assert.False(scene.Window.HoldsWhereFocusCameFromIntoTheToast);
    }

    // ---- its time, wherever it was raised (final review, item 74) ------------------------------

    /// <summary>The view showing the Calendar; while the toast shows on it, it runs the toast's time.</summary>
    private static CalendarView CalendarSection(Window window) => Visible<CalendarView>(window).Single();

    /// <summary>
    /// The toast's whole time runs from now, on the Calendar view now showing (a new one, not
    /// <paramref name="before"/>, the one the Calendar had before it was left), and the toast stays
    /// until that time ends; then it goes. Driven through the view's timer, never by waiting on real
    /// time (H7 commit 4): the scene holds the time at <see cref="UndoToastTimes.Held"/>, and the
    /// test ends it as the timer's tick does.
    /// </summary>
    private static void AssertItsWholeTimeRunsFromNow_ThenItGoes(Scene scene, CalendarView before)
    {
        var view = CalendarSection(scene.Window);
        Assert.NotSame(before, view);
        Assert.True(view.IsUndoToastTimerRunning, "the toast's time did not start when the Calendar showed it");
        Assert.Equal(scene.Calendar.UndoToastTime, view.UndoToastTimerInterval);
        Assert.True(ToastShows(scene.Window), "the toast went before its time ended");

        view.EndTheUndoToastsTime();
        scene.Render();

        Assert.False(ToastShows(scene.Window), "the toast stayed up past its time");
    }

    /// <summary>
    /// The usual path: a toast raised while the Calendar shows runs the Calendar's time on the
    /// view's timer (here the scene's held time), so no test in this class reads the toast under
    /// the app's live 10 seconds (H7 commit 4's review, N1).
    /// </summary>
    [AvaloniaFact]
    public void AToastRaisedOnTheCalendar_RunsTheCalendarsTime()
    {
        using var scene = new Scene();
        scene.Calendar.UnscheduleBlock(scene.Long.Id);
        scene.Render();

        var view = CalendarSection(scene.Window);
        Assert.True(view.IsUndoToastTimerRunning, "the toast's time did not start");
        Assert.Equal(UndoToastTimes.Held, view.UndoToastTimerInterval);
    }

    /// <summary>
    /// The timer's own tick hides the toast when its time runs out: nothing in the test ends the
    /// time. The time is set to a millisecond and the test waits, rendering, up to 5 seconds of real
    /// time: a slow machine passes later, and only a stall longer than 5 seconds could fail it (H7 commit 4's review, M1;
    /// the failure bar's <c>ABackdatedReport_ExpiresOnItsNextTick</c> does the same).
    /// </summary>
    [AvaloniaFact]
    public async Task TheToastsTimer_HidesItOnItsOwn_WhenItsTimeRunsOut()
    {
        using var scene = new Scene();
        scene.Calendar.UndoToastTime = TimeSpan.FromMilliseconds(1);
        scene.Calendar.UnscheduleBlock(scene.Long.Id);
        scene.Render();

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (scene.Calendar.IsUndoToastVisible && DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), TestContext.Current.CancellationToken);
            scene.Render();
        }

        Assert.False(scene.Calendar.IsUndoToastVisible, "the toast's timer never hid it");
        Assert.False(ToastShows(scene.Window));
        Assert.Single(scene.Shell.Ledger.Rows);
    }

    [AvaloniaFact]
    public void AToastLeftUpWhenTheCalendarIsLeft_ShowsOnTheReturn_AndExpiresAfterItsTime()
    {
        using var scene = new Scene();
        scene.Calendar.UnscheduleBlock(scene.Long.Id);
        scene.Render();
        Assert.True(ToastShows(scene.Window), "the toast is not showing");
        var left = CalendarSection(scene.Window);
        scene.Show(AppSection.Projects);
        Assert.False(ToastShows(scene.Window), "the Calendar's toast shows over Projects");

        scene.Show(AppSection.Calendar);
        Assert.True(ToastShows(scene.Window), "the toast did not come back with the Calendar");
        AssertItsWholeTimeRunsFromNow_ThenItGoes(scene, left);

        Assert.Single(scene.Shell.Ledger.Rows);
    }

    [AvaloniaFact]
    public void AToastRaisedFromProjects_ShowsOnTheCalendar_AndExpiresAfterItsTime()
    {
        using var scene = new Scene();
        var left = CalendarSection(scene.Window);
        scene.Show(AppSection.Projects);
        scene.Shell.Projects.NewProjectName = "Schoolwork";
        Assert.True(scene.Shell.Projects.TryCreateProject());
        var detail = Assert.IsType<ProjectDetailViewModel>(scene.Shell.Projects.Detail);
        var task = TaskItem.Create("Stats HW", scene.Clock.Now, projectId: detail.Project.Id);
        scene.Tasks.Add(task);
        scene.Blocks.Add(CalendarBlock.CreateTaskSession(
            task.Id, Tuesday, At(16), At(17), scene.Clock.Now, RecurrenceRule.Weekly(1, DayOfWeek.Tuesday)));
        detail.Refresh();
        scene.Render();
        // An occurrence row's tick: today's run of the weekly series, marked done.
        Assert.Single(detail.Tasks, row => row.TaskId == task.Id).ToggleDoneCommand.Execute(null);
        scene.Render();
        Assert.Equal("Marked “Stats HW” done", Assert.Single(scene.Shell.Ledger.Rows).Description);

        scene.Show(AppSection.Calendar);
        Assert.True(ToastShows(scene.Window), "the toast raised from Projects does not show on the Calendar");
        AssertItsWholeTimeRunsFromNow_ThenItGoes(scene, left);

        Assert.Single(scene.Shell.Ledger.Rows);
    }
}
