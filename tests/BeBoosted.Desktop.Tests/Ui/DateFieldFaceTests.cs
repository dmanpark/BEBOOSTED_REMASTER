using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// H4: every date field in the app wears one face, from one shared style: its date as one mono
/// text, "MMM d, yyyy" in the current culture, or a pencil-gray em dash when it has none, at
/// least 32px tall, the whole field opening the picker. The control underneath is Avalonia's own
/// DatePicker, unchanged: it opens, takes a date and reports it, and the keyboard, its name and
/// its single Tab stop are what they were. These tests read in en-US. Today is Tuesday,
/// August 11, 2026.
/// </summary>
public sealed class DateFieldFaceTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;   // Tue Aug 11
    private const string TodayFace = "Aug 11, 2026";

    /// <summary>A shell over its own stores, in en-US, at the size the editors are captured at.</summary>
    private sealed class Scene : IDisposable
    {
        private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

        public Scene()
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Blocks.Tasks = Tasks;
            Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
            Shell = TestShell.Create(tasks: Tasks, blocks: Blocks, exceptions: Exceptions);
            Window = new MainWindow { DataContext = Shell, Width = 1100, Height = 720 };
            Window.Show();
            Render();
        }

        public FakeClock Clock { get; } = new(Today);

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public ShellViewModel Shell { get; }

        public MainWindow Window { get; }

        public TaskItem Task(string title, DateOnly? deadline = null)
        {
            var task = TaskItem.Create(title, Clock.Now, deadline: deadline);
            Tasks.Add(task);
            return task;
        }

        public CalendarBlock Session(TaskItem task, TimeOnly start, TimeOnly end, RecurrenceRule? recurrence = null)
        {
            var block = CalendarBlock.CreateTaskSession(task.Id, Today, start, end, Clock.Now, recurrence);
            Blocks.Add(block);
            return block;
        }

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public DatePicker Picker(string name)
            => Window.GetVisualDescendants().OfType<DatePicker>().Single(p => p.Name == name);

        public void Dispose()
        {
            Window.Close();
            CultureInfo.CurrentCulture = _culture;
        }
    }

    private static Button FlyoutButton(DatePicker picker)
        => picker.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_FlyoutButton");

    private static Rect BoundsIn(Visual visual, Visual relativeTo)
        => new(visual.TranslatePoint(default, relativeTo)!.Value, visual.Bounds.Size);

    /// <summary>
    /// What a person sees in the field: one text, nothing else, in mono, in the face's colour;
    /// the field at least 32px tall and its button covering all of it, so anywhere on it opens it.
    /// </summary>
    private static TextBlock AssertTheFace(DatePicker picker, string expected)
    {
        Assert.True(picker.IsEffectivelyVisible, $"{picker.Name} is not on screen");
        var shown = picker.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.IsEffectivelyVisible && !string.IsNullOrEmpty(text.Text))
            .ToList();
        var face = Assert.Single(shown);
        Assert.Equal(expected, face.Text);
        Assert.Equal(
            ((FontFamily)picker.FindResource("FontMono")!).Name, face.FontFamily.Name);

        Assert.True(picker.Bounds.Height >= 32, $"{picker.Name} is {picker.Bounds.Height}px tall");
        var button = BoundsIn(FlyoutButton(picker), picker);
        Assert.True(
            button.Left <= 0.5 && button.Top <= 0.5
                && button.Right >= picker.Bounds.Width - 0.5 && button.Bottom >= picker.Bounds.Height - 0.5,
            $"{picker.Name}'s button covers {button} of a {picker.Bounds.Size} field, so part of it does not open it");
        return face;
    }

    private static Color Foreground(TextBlock text) => ((ISolidColorBrush)text.Foreground!).Color;

    // ---- The face ----

    [AvaloniaFact]
    public void TheDeadlineField_ShowsItsDate_AsOneMonoText_InGraphite()
    {
        using var scene = new Scene();
        var task = scene.Task("Draft §2.1", deadline: new DateOnly(2026, 8, 20));
        scene.Shell.Calendar.OpenWholeTaskEditor(task.Id);
        scene.Render();

        var face = AssertTheFace(scene.Picker("TaskDeadlinePicker"), "Aug 20, 2026");
        Assert.Equal(Color.Parse("#20231F"), Foreground(face)); // BrushGraphite
    }

    [AvaloniaFact]
    public void AnEmptyDeadlineField_ShowsADash_InPencilGray()
    {
        using var scene = new Scene();
        var task = scene.Task("Draft §2.1");
        scene.Shell.Calendar.OpenWholeTaskEditor(task.Id);
        scene.Render();

        var face = AssertTheFace(scene.Picker("TaskDeadlinePicker"), "—");
        Assert.Equal(Color.Parse("#73776E"), Foreground(face)); // BrushPencilGray
    }

    [AvaloniaFact]
    public void TheFirstSessionDateField_ShowsItsDate()
    {
        using var scene = new Scene();
        scene.Shell.Calendar.OpenNewTaskEditorAt(Today, new TimeOnly(9, 0), new TimeOnly(10, 0));
        scene.Render();

        AssertTheFace(scene.Picker("InlineDatePicker"), TodayFace);
    }

    [AvaloniaFact]
    public void TheSessionDateField_ShowsItsDate()
    {
        using var scene = new Scene();
        var session = scene.Session(scene.Task("Lab app"), new TimeOnly(9, 0), new TimeOnly(10, 0));
        scene.Shell.Calendar.OpenSessionEditorForBlock(session.Id, Today);
        scene.Render();

        AssertTheFace(scene.Picker("SessionDatePicker"), TodayFace);
    }

    [AvaloniaFact]
    public void TheMoveDateField_ShowsItsDate()
    {
        using var scene = new Scene();
        var series = scene.Session(
            scene.Task("Morning run — 5 km"), new TimeOnly(16, 0), new TimeOnly(17, 0),
            RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        var editor = Assert.IsType<SessionEditorViewModel>(
            scene.Shell.Calendar.OpenSessionEditorForBlock(series.Id, Today));
        editor.IsMovingOccurrence = true;
        scene.Render();

        AssertTheFace(scene.Picker("MoveDatePicker"), TodayFace);
    }

    /// <summary>
    /// The face is the pattern in the current culture, not a fixed English text: in German the
    /// month is German. (The culture is put back in a finally, whatever the test does.)
    /// </summary>
    [AvaloniaFact]
    public void TheFace_IsThePatternInTheCurrentCulture()
    {
        using var scene = new Scene();
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var deadline = new DateTime(2026, 10, 20);
            var german = deadline.ToString(DateFieldTextConverter.Format, CultureInfo.GetCultureInfo("de-DE"));
            Assert.NotEqual(deadline.ToString(DateFieldTextConverter.Format, CultureInfo.InvariantCulture), german);
            Assert.StartsWith("Okt", german, StringComparison.Ordinal); // the premise: a German month

            var task = scene.Task("Draft §2.1", deadline: DateOnly.FromDateTime(deadline));
            scene.Shell.Calendar.OpenWholeTaskEditor(task.Id);
            scene.Render();

            AssertTheFace(scene.Picker("TaskDeadlinePicker"), german);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    // ---- Still the same control ----

    private static Popup PickerPopup(DatePicker picker)
        => picker.GetVisualDescendants().OfType<Popup>().Single(p => p.Name == "PART_Popup");

    /// <summary>
    /// A press near the field's far edge, well away from the text, opens the picker; the
    /// picker takes a date through its own accept button, and the editor hears of it.
    /// </summary>
    [AvaloniaFact]
    public void TheDeadlineField_OpensFromItsFarEdge_TakesADate_AndReportsItToTheEditor()
    {
        using var scene = new Scene();
        var task = scene.Task("Draft §2.1");
        var editor = scene.Shell.Calendar.OpenWholeTaskEditor(task.Id)!;
        scene.Render();
        var picker = scene.Picker("TaskDeadlinePicker");
        var popup = PickerPopup(picker);

        var edge = picker.TranslatePoint(new Point(picker.Bounds.Width - 6, picker.Bounds.Height / 2), scene.Window)!.Value;
        scene.Window.MouseDown(edge, MouseButton.Left);
        scene.Window.MouseUp(edge, MouseButton.Left);
        scene.Render();
        Assert.True(popup.IsOpen, "a press at the field's far edge opens the picker");

        var presenter = Assert.IsType<DatePickerPresenter>(popup.Child);
        presenter.Date = new DateTimeOffset(new DateTime(2026, 8, 27));
        presenter.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_AcceptButton")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        scene.Render();

        Assert.False(popup.IsOpen);
        Assert.Equal(new DateOnly(2026, 8, 27), DateOnly.FromDateTime(editor.Deadline!.Value.Date));
        AssertTheFace(picker, "Aug 27, 2026");
    }

    /// <summary>
    /// The keyboard, as a keyboard user reaches the field: one real Tab from Project lands on the
    /// Deadline field, Enter opens it, and Enter in the picker takes the date. (The whole-task
    /// editor is where Tab lands on the field's own button; the session editor's pickers are
    /// themselves its Tab stops, and a key on a DatePicker does not reach its button.)
    /// </summary>
    [AvaloniaFact]
    public void TheDeadlineField_OpensFromTheKeyboard_AndEnterTakesTheDate()
    {
        using var scene = new Scene();
        var task = scene.Task("Draft §2.1", deadline: new DateOnly(2026, 8, 20));
        var editor = scene.Shell.Calendar.OpenWholeTaskEditor(task.Id)!;
        scene.Render();
        var picker = scene.Picker("TaskDeadlinePicker");
        var popup = PickerPopup(picker);
        scene.Window.GetVisualDescendants().OfType<ComboBox>()
            .Single(c => AutomationProperties.GetName(c) == "Project").Focus(NavigationMethod.Tab);
        Dispatcher.UIThread.RunJobs();

        Tab(scene);
        Assert.Same(FlyoutButton(picker), Focused(scene.Window));
        scene.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        scene.Render();
        Assert.True(popup.IsOpen, "Enter on the field opens the picker");

        var presenter = Assert.IsType<DatePickerPresenter>(popup.Child);
        presenter.Date = new DateTimeOffset(new DateTime(2026, 8, 27));
        presenter.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        scene.Render();

        Assert.False(popup.IsOpen);
        Assert.Equal(new DateOnly(2026, 8, 27), DateOnly.FromDateTime(editor.Deadline!.Value.Date));
        AssertTheFace(picker, "Aug 27, 2026");
    }

    // ---- The stock parts the face keeps ----

    /// <summary>
    /// The shared face keeps the stock day, month and year texts and their grid, because the
    /// control writes the date into them. They are kept out of sight, out of reach and out of
    /// hearing: no Tab stop, no hit target, nothing in the automation tree's control or content
    /// view, so a screen reader hears the date once and never as day, month and year again.
    /// </summary>
    [AvaloniaFact]
    public void TheStockPartsTheFieldKeeps_AreNeitherTabStops_NorHitTargets_NorHeard()
    {
        using var scene = new Scene();
        var task = scene.Task("Draft §2.1", deadline: new DateOnly(2026, 8, 20));
        scene.Shell.Calendar.OpenWholeTaskEditor(task.Id);
        scene.Render();
        var picker = scene.Picker("TaskDeadlinePicker");

        string[] names =
        [
            "PART_ButtonContentGrid", "PART_DayTextBlock", "PART_MonthTextBlock", "PART_YearTextBlock",
            "PART_FirstSpacer", "PART_SecondSpacer",
        ];
        var stock = picker.GetVisualDescendants().OfType<Control>().Where(c => names.Contains(c.Name)).ToList();
        Assert.Equal(names.Length, stock.Count);
        var segments = stock.OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("20", segments); // the premise: the control still writes the date into them

        foreach (var part in stock)
        {
            Assert.False(part.IsEffectivelyVisible, $"{part.Name} is on screen");
            Assert.False(part.IsHitTestVisible, $"{part.Name} can take a press");
            Assert.False(part.Focusable, $"{part.Name} can take focus");
            var peer = ControlAutomationPeer.CreatePeerForElement(part);
            Assert.False(peer.IsControlElement(), $"{part.Name} is in the automation tree's control view");
            Assert.False(peer.IsContentElement(), $"{part.Name} is in the automation tree's content view");
        }

        // Across the whole field, a press lands on the field's button, never on a stock part.
        for (var x = 2.0; x < picker.Bounds.Width; x += 8)
        {
            var point = picker.TranslatePoint(new Point(x, picker.Bounds.Height / 2), scene.Window)!.Value;
            var hit = Assert.IsAssignableFrom<Visual>(((Visual)scene.Window).GetVisualsAt(point).First());
            Assert.DoesNotContain(hit.GetSelfAndVisualAncestors().OfType<Control>(), c => names.Contains(c.Name));
        }

        // What the automation tree offers under the field: the date at most once, and none of
        // the day, the month or the year on its own.
        var heard = new List<string>();
        void Listen(AutomationPeer peer)
        {
            foreach (var child in peer.GetChildren())
            {
                if ((child.IsControlElement() || child.IsContentElement()) && child.GetName() is { Length: > 0 } name)
                {
                    heard.Add(name);
                }

                Listen(child);
            }
        }

        var field = ControlAutomationPeer.CreatePeerForElement(picker);
        Assert.Equal("Deadline", field.GetName());
        Listen(field);
        Assert.DoesNotContain(heard, name => segments.Contains(name));
        Assert.True(heard.Count(name => name.Contains("Aug 20, 2026", StringComparison.Ordinal)) <= 1);
    }

    // ---- What a screen reader hears (fix round, N4) ----

    /// <summary>One line per peer under (and including) the field, for the failure messages.</summary>
    private static List<(AutomationPeer Peer, Control? Owner, string Line)> PeerFacts(Control field)
    {
        var facts = new List<(AutomationPeer, Control?, string)>();
        void Walk(AutomationPeer peer, int depth)
        {
            var owner = (peer as ControlAutomationPeer)?.Owner;
            var value = peer.GetProvider<IValueProvider>() is { } provider ? $"'{provider.Value}'" : "none";
            facts.Add((peer, owner, $"{new string(' ', depth * 2)}{owner?.GetType().Name}#{owner?.Name}: "
                + $"{peer.GetAutomationControlType()}, content={peer.IsContentElement()}, "
                + $"control={peer.IsControlElement()}, name='{peer.GetName()}', value={value}"));
            foreach (var child in peer.GetChildren())
            {
                Walk(child, depth + 1);
            }
        }

        Walk(ControlAutomationPeer.CreatePeerForElement(field), 0);
        return facts;
    }

    /// <summary>
    /// What the content view offers for a field, and what the element a keyboard user lands on
    /// reports: the field's own name everywhere, and no element named after its type.
    /// </summary>
    private static void AssertWhatIsHeard(DatePicker picker, Visual? focused, string fieldName, string face)
    {
        var facts = PeerFacts(picker);
        var focusedPeer = ControlAutomationPeer.CreatePeerForElement(Assert.IsAssignableFrom<Control>(focused));
        var report = string.Join(Environment.NewLine, facts.Select(f => f.Line))
            + $"{Environment.NewLine}focused: {focused?.GetType().Name}#{(focused as Control)?.Name}, "
            + $"name='{focusedPeer.GetName()}'";

        Assert.Equal(fieldName, facts[0].Peer.GetName());
        foreach (var (peer, owner, line) in facts.Where(f => f.Peer.IsContentElement()))
        {
            var name = peer.GetName() ?? string.Empty;
            Assert.False(
                name.StartsWith("Avalonia.", StringComparison.Ordinal)
                    || (owner is not null && (name == owner.GetType().FullName || name == owner.ToString())),
                $"a content-view element reports a type name: {line}{Environment.NewLine}{report}");
        }

        var button = Assert.Single(facts, f => f.Owner is Button { Name: "PART_FlyoutButton" });
        Assert.True(fieldName == button.Peer.GetName(), $"the field's button is named '{button.Peer.GetName()}'{Environment.NewLine}{report}");
        Assert.True(fieldName == focusedPeer.GetName(), $"the focused element is named '{focusedPeer.GetName()}'{Environment.NewLine}{report}");
        Assert.True(
            facts.Count(f => f.Peer.IsContentElement() && f.Peer.GetName() == face) <= 1,
            $"the date is offered more than once{Environment.NewLine}{report}");
    }

    /// <summary>
    /// The Deadline field, reached by a real Tab: focus lands on the field's button, which reports
    /// the field's name, as the field does; nothing in the content view reports a type name.
    /// </summary>
    [AvaloniaFact]
    public void TheDeadlineField_IsHeardByItsName_NotByATypeName()
    {
        using var scene = new Scene();
        var task = scene.Task("Draft §2.1", deadline: new DateOnly(2026, 8, 20));
        scene.Shell.Calendar.OpenWholeTaskEditor(task.Id);
        scene.Render();
        var picker = scene.Picker("TaskDeadlinePicker");
        scene.Window.GetVisualDescendants().OfType<ComboBox>()
            .Single(c => AutomationProperties.GetName(c) == "Project").Focus(NavigationMethod.Tab);
        Dispatcher.UIThread.RunJobs();
        Tab(scene);
        Assert.Same(FlyoutButton(picker), Focused(scene.Window));

        AssertWhatIsHeard(picker, Focused(scene.Window), "Deadline", "Aug 20, 2026");
    }

    /// <summary>
    /// The session date field, as the session editor opens with it focused: the field itself is
    /// the focused element and reports its name; its button reports the same name.
    /// </summary>
    [AvaloniaFact]
    public void TheSessionDateField_IsHeardByItsName_NotByATypeName()
    {
        using var scene = new Scene();
        var session = scene.Session(scene.Task("Lab app"), new TimeOnly(9, 0), new TimeOnly(10, 0));
        scene.Shell.Calendar.OpenSessionEditorForBlock(session.Id, Today);
        scene.Render();
        var picker = scene.Picker("SessionDatePicker");
        Assert.Same(picker, Focused(scene.Window));

        AssertWhatIsHeard(picker, Focused(scene.Window), "Session date", TodayFace);
    }

    /// <summary>
    /// The move field, the one date field named through LabeledBy and not by a name of its own
    /// (fix round 2, RN2). Reached by a real Tab from the move checkbox, the field itself takes
    /// focus and reports its label, DATE; its button reports the same, through the template's
    /// LabeledBy binding, and not a type name.
    /// </summary>
    [AvaloniaFact]
    public void TheMoveDateField_IsHeardByItsLabel_NotByATypeName()
    {
        using var scene = new Scene();
        var series = scene.Session(
            scene.Task("Morning run — 5 km"), new TimeOnly(16, 0), new TimeOnly(17, 0),
            RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
        var editor = Assert.IsType<SessionEditorViewModel>(
            scene.Shell.Calendar.OpenSessionEditorForBlock(series.Id, Today));
        editor.IsMovingOccurrence = true;
        scene.Render();
        var picker = scene.Picker("MoveDatePicker");
        Assert.Null(AutomationProperties.GetName(picker)); // the premise: named by its label alone
        Assert.NotNull(AutomationProperties.GetLabeledBy(picker));
        scene.Window.GetVisualDescendants().OfType<CheckBox>()
            .Single(c => c.Name == "SessionMoveBox").Focus(NavigationMethod.Tab);
        Dispatcher.UIThread.RunJobs();
        Tab(scene);
        Assert.Same(picker, Focused(scene.Window));

        AssertWhatIsHeard(picker, Focused(scene.Window), "DATE", TodayFace);
    }

    // ---- One Tab stop ----

    /// <summary>The authored control owning the focus, by its accessible name or its name.</summary>
    private static string FocusStop(Window window)
    {
        var focused = TopLevel.GetTopLevel(window)!.FocusManager!.GetFocusedElement() as Visual;
        for (var visual = focused; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is Control { TemplatedParent: null } control
                && (AutomationProperties.GetName(control) is not null || control.Name is not null))
            {
                return AutomationProperties.GetName(control) ?? control.Name!;
            }
        }

        return "null";
    }

    private static Visual? Focused(Window window)
        => TopLevel.GetTopLevel(window)!.FocusManager!.GetFocusedElement() as Visual;

    private static void Tab(Scene scene, bool backwards = false)
    {
        scene.Window.KeyPress(
            Key.Tab, backwards ? RawInputModifiers.Shift : RawInputModifiers.None, PhysicalKey.Tab, null);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A real Tab walk through the whole-task editor: the deadline field is one stop, both ways.</summary>
    [AvaloniaFact]
    public void TheDeadlineField_IsOneTabStop_BothWays()
    {
        using var scene = new Scene();
        var task = scene.Task("Draft §2.1", deadline: new DateOnly(2026, 8, 20));
        scene.Shell.Calendar.OpenWholeTaskEditor(task.Id);
        scene.Render();
        var picker = scene.Picker("TaskDeadlinePicker");
        scene.Window.GetVisualDescendants().OfType<ComboBox>()
            .Single(c => AutomationProperties.GetName(c) == "Project").Focus(NavigationMethod.Tab);
        Dispatcher.UIThread.RunJobs();

        Tab(scene);
        Assert.Equal("Deadline", FocusStop(scene.Window));
        Assert.Same(FlyoutButton(picker), Focused(scene.Window));
        Tab(scene);
        Assert.Equal("Estimated minutes", FocusStop(scene.Window));
        Tab(scene, backwards: true);
        Assert.Same(FlyoutButton(picker), Focused(scene.Window));
        Tab(scene, backwards: true);
        Assert.Equal("Project", FocusStop(scene.Window));
    }

    /// <summary>
    /// Today's Schedule flyout is the one date field under Avalonia's own Tab navigation (both
    /// editors step through a list of their own), so it is where a stray focusable part in the
    /// shared template would become a second stop. One Tab from the field's button leaves the
    /// field for the start time; one Shift+Tab comes back to the button, and one more leaves.
    /// </summary>
    [AvaloniaFact]
    public void TheTodayFlyoutsDateField_IsOneTabStop_BothWays()
    {
        using var scene = new Scene();
        scene.Task("Finish personal statement draft");
        scene.Shell.Calendar.ViewKind = CalendarViewKind.Today;
        scene.Shell.Calendar.Reload();
        scene.Render();
        var editor = scene.Shell.Calendar.Daily.UnscheduledRows.Single().ScheduleEditor!;

        var host = new Window { Content = new ScheduleFlyoutContent { DataContext = editor }, Width = 400, Height = 400 };
        host.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            host.CaptureRenderedFrame();
            var picker = Assert.Single(host.GetVisualDescendants().OfType<DatePicker>());
            var start = Assert.Single(host.GetVisualDescendants().OfType<TimePicker>());
            bool InPicker(Visual? visual) => visual is not null && visual.GetSelfAndVisualAncestors().Contains(picker);
            void Press(bool backwards)
            {
                host.KeyPress(Key.Tab, backwards ? RawInputModifiers.Shift : RawInputModifiers.None, PhysicalKey.Tab, null);
                Dispatcher.UIThread.RunJobs();
            }

            FlyoutButton(picker).Focus(NavigationMethod.Tab);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(FlyoutButton(picker), Focused(host));

            Press(backwards: false);
            Assert.False(InPicker(Focused(host)), "one Tab from the date field's button is still inside the field");
            Assert.True(
                Focused(host) is { } next && next.GetSelfAndVisualAncestors().Contains(start),
                "one Tab from the date field goes on to the start time");

            Press(backwards: true);
            Assert.Same(FlyoutButton(picker), Focused(host));

            Press(backwards: true);
            Assert.False(InPicker(Focused(host)), "one Shift+Tab from the date field's button is still inside the field");
        }
        finally
        {
            host.Close();
        }
    }

    // ---- Capture (opt-in) ----

    /// <summary>
    /// The whole-task editor with its two date fields, one of them empty: a new task's empty
    /// DEADLINE beside its ESTIMATE, and its FIRST SESSION's date. Runs only when
    /// BEBOOSTED_SCREENSHOT_DIR is set.
    /// </summary>
    [AvaloniaFact]
    public void CaptureDatePickers()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        using var scene = new Scene();
        scene.Shell.Calendar.OpenNewTaskEditorAt(Today, new TimeOnly(9, 0), new TimeOnly(10, 0));
        scene.Render();
        Assert.Equal("—", AssertTheFace(scene.Picker("TaskDeadlinePicker"), "—").Text);
        var frame = scene.Window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory!, "date-pickers-1100x720.png"), new PngBitmapEncoderOptions());
    }

    /// <summary>Today's Schedule flyout, hosted on its own: the same shared style reaches it.</summary>
    [AvaloniaFact]
    public void TheTodayScheduleFlyoutsDateField_ShowsItsDate()
    {
        using var scene = new Scene();
        scene.Task("Finish personal statement draft");
        scene.Shell.Calendar.ViewKind = CalendarViewKind.Today;
        scene.Shell.Calendar.Reload();
        scene.Render();
        var editor = scene.Shell.Calendar.Daily.UnscheduledRows.Single().ScheduleEditor!;

        var host = new Window { Content = new ScheduleFlyoutContent { DataContext = editor }, Width = 400, Height = 400 };
        host.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            host.CaptureRenderedFrame();
            AssertTheFace(Assert.Single(host.GetVisualDescendants().OfType<DatePicker>()), TodayFace);
        }
        finally
        {
            host.Close();
        }
    }
}
