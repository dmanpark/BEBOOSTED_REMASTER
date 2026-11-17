using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The ledger's toast and Ctrl+Z as the window has them (H3a): a real click on the toast's Undo
/// and a real Ctrl+Z or ⌘Z on the window each take back the newest entry, and the toast reads its
/// message before its Undo. Today is Wednesday 4 November 2026 (ISO week 45, Monday 2 to Sunday 8
/// November); en-US. Entries are made through the Calendar; every action under test is real input.
/// </summary>
public sealed class UndoLedgerUiTests
{
    private static readonly DateOnly Today = new(2026, 11, 4);
    private static readonly DateOnly ThisFriday = new(2026, 11, 6);
    private static readonly DateOnly NextMonday = new(2026, 11, 9);
    private static readonly DateOnly NextFriday = new(2026, 11, 13);

    /// <summary>The window over three tasks due this Friday, in en-US. Disposing closes it.</summary>
    private sealed class Scene : IDisposable
    {
        private readonly CultureInfo _previousCulture;
        private readonly MainWindow? _window;

        public Scene()
        {
            _previousCulture = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            try
            {
                var clock = new FakeClock(Today);
                foreach (var title in new[] { "Essay", "Lab report", "Quiz" })
                {
                    Tasks.Add(TaskItem.Create(
                        title, clock.Now, estimatedDuration: TimeSpan.FromMinutes(60), deadline: ThisFriday));
                }

                Shell = TestShell.Create(tasks: Tasks, clock: clock);
                // The toast's time held, so it never goes on real time mid-test (H7 commit 4).
                Shell.Calendar.UndoToastTime = UndoToastTimes.Held;
                _window = new MainWindow { DataContext = Shell, Width = 1440, Height = 960 };
                _window.Show();
                Render(_window);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public InMemoryTaskRepository Tasks { get; } = new();

        public ShellViewModel Shell { get; }

        public MainWindow Window => _window ?? throw new InvalidOperationException("The scene has no window.");

        public TaskItem Task(string title) => Tasks.GetAll().Single(task => task.Title == title);

        public DateOnly? DeadlineOf(string title) => Task(title).Deadline;

        /// <summary>Moves the task's deadline to next week, as a Horizon drop does, and draws the window.</summary>
        public void MoveToNextWeek(string title)
        {
            Assert.True(Shell.Calendar.MoveDeadline(Task(title).Id, ThisFriday, NextMonday), $"{title}'s deadline moved");
            Render(Window);
        }

        public void Dispose()
        {
            _window?.Close();
            CultureInfo.CurrentCulture = _previousCulture;
        }
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
    }

    private static IEnumerable<T> Visible<T>(Visual root) where T : Visual
        => root.GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);

    private static string? PeerName(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    private static Rect BoundsIn(Visual visual, Visual host)
        => new(visual.TranslatePoint(default, host)!.Value, visual.Bounds.Size);

    private static Border Toast(Window window)
        => Visible<Border>(window).Single(border => border.Classes.Contains("undoToast"));

    private static Button ToastUndo(Window window) => Visible<Button>(Toast(window)).Single(button => PeerName(button) == "Undo");

    /// <summary>A real press and release over the control's centre.</summary>
    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.NotNull(centre);
        window.MouseDown(centre.Value, MouseButton.Left);
        window.MouseUp(centre.Value, MouseButton.Left);
        Render(window);
    }

    private static void PressUndo(Window window, RawInputModifiers modifier)
    {
        window.KeyPress(Key.Z, modifier, PhysicalKey.Z, keySymbol: "z");
        Render(window);
    }

    /// <summary>Every control under <paramref name="root"/> that has an automation peer, in the tree's order.</summary>
    private static List<Control> AutomationOrder(Control root)
    {
        var owners = new List<Control>();

        void Walk(AutomationPeer peer)
        {
            foreach (var child in peer.GetChildren())
            {
                if (child is ControlAutomationPeer { Owner: var owner })
                {
                    owners.Add(owner);
                }

                Walk(child);
            }
        }

        Walk(ControlAutomationPeer.CreatePeerForElement(root));
        return owners;
    }

    [AvaloniaFact]
    public void TheToastsUndo_ThenCtrlZ_ThenMetaZ_EachTakeBackTheNewestEntry()
    {
        using var scene = new Scene();
        var window = scene.Window;
        scene.MoveToNextWeek("Essay");
        scene.MoveToNextWeek("Lab report");
        scene.MoveToNextWeek("Quiz");

        Click(window, ToastUndo(window));

        Assert.Equal(ThisFriday, scene.DeadlineOf("Quiz"));
        Assert.Equal(NextFriday, scene.DeadlineOf("Lab report"));
        Assert.Equal(NextFriday, scene.DeadlineOf("Essay"));
        Assert.DoesNotContain(Visible<Button>(window), button => PeerName(button) == "Undo");

        PressUndo(window, RawInputModifiers.Control);

        Assert.Equal(ThisFriday, scene.DeadlineOf("Lab report"));
        Assert.Equal(NextFriday, scene.DeadlineOf("Essay"));

        PressUndo(window, RawInputModifiers.Meta);

        Assert.Equal(ThisFriday, scene.DeadlineOf("Essay"));
        Assert.Empty(scene.Shell.Calendar.Ledger.Entries);
    }

    /// <summary>
    /// Ruling 11: the message comes before Undo in the automation tree and in the visual tree that
    /// Tab walks, and on screen Undo sits 14px after the message, on the same line. Since H7 the
    /// toast's × follows Undo and holds the toast's right.
    /// </summary>
    [AvaloniaFact]
    public void TheToastsMessage_ComesBeforeItsUndo_AndUndoStillSitsAtItsRight()
    {
        using var scene = new Scene();
        var window = scene.Window;
        scene.MoveToNextWeek("Essay");
        var toast = Toast(window);
        var message = Visible<TextBlock>(toast).Single(text => text.Text == scene.Shell.Calendar.UndoToastText);
        var undo = ToastUndo(window);
        var messageBounds = BoundsIn(message, window);
        var undoBounds = BoundsIn(undo, window);
        var toastBounds = BoundsIn(toast, window);
        var where = $"message {messageBounds}, Undo {undoBounds}, toast {toastBounds}";

        var peers = AutomationOrder(toast);
        Assert.Contains(message, peers);
        Assert.True(peers.IndexOf(message) < peers.IndexOf(undo), $"Undo is read before the message ({where})");
        var visuals = toast.GetVisualDescendants().ToList();
        Assert.True(visuals.IndexOf(message) < visuals.IndexOf(undo), "Undo comes before the message in the visual tree");

        Assert.Equal(messageBounds.Right + 14, undoBounds.Left, 1);
        var dismissBounds = BoundsIn(Visible<Button>(toast).Single(button => PeerName(button) == "Dismiss"), window);
        Assert.Equal(undoBounds.Right + 4, dismissBounds.Left, 1);
        Assert.Equal(toastBounds.Right - 8, dismissBounds.Right, 1);
        Assert.Equal(toastBounds.Left + 16, messageBounds.Left, 1);
        Assert.Equal(messageBounds.Center.Y, undoBounds.Center.Y, 1);
    }
}
