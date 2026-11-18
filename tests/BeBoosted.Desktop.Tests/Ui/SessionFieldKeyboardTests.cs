using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// H5: the session editor's six date and time fields are Tab stops themselves, and Avalonia's
/// DatePicker and TimePicker handle no keys, so a keyboard user who reached one could not open
/// it. Enter or Space on a focused field opens its picker, as a click on it does; Escape closes
/// the picker, gives focus back to the field and leaves the editor open; a value chosen with the
/// keyboard reaches the view model. Every key here is a real key event, down and up, sent
/// through the window. These tests read in en-US. Today is Tuesday, August 11, 2026.
/// </summary>
public sealed class SessionFieldKeyboardTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Thursday = Today.AddDays(2);    // Thu Aug 13

    /// <summary>
    /// A shell over its own stores, in en-US. The session's own three fields are a one-off
    /// session's, 9:00 to 10:00 today; the three move fields are a Tuesday series' occurrence
    /// today, already moved to Thursday, 9:00 to 9:45, so Move only this occurrence is ticked
    /// and the editor opens clean.
    /// </summary>
    private sealed class Scene : IDisposable
    {
        private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

        public Scene()
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Blocks.Tasks = Tasks;
            Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
            Shell = TestShell.Create(tasks: Tasks, blocks: Blocks, exceptions: Exceptions);
            Window = new MainWindow { DataContext = Shell, Width = 1280, Height = 800 };
            Window.Show();
            Render();
        }

        public FakeClock Clock { get; } = new(Today);

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public ShellViewModel Shell { get; }

        public MainWindow Window { get; }

        /// <summary>Opens the session editor that shows <paramref name="field"/>, and focuses the field.</summary>
        public (SessionEditorViewModel Editor, Control Field) OpenWith(string field)
        {
            var editor = field.StartsWith("Move", StringComparison.Ordinal) ? OpenMovedOccurrence() : OpenOneOff();
            Render();
            var control = Field(field);
            Assert.True(control.IsEffectivelyVisible, $"{field} is not on screen");
            control.Focus(NavigationMethod.Tab);
            Render();
            Assert.Same(control, Focused);
            return (editor, control);
        }

        private SessionEditorViewModel OpenOneOff()
        {
            var task = TaskItem.Create("Lab app", Clock.Now);
            Tasks.Add(task);
            var session = CalendarBlock.CreateTaskSession(task.Id, Today, new TimeOnly(9, 0), new TimeOnly(10, 0), Clock.Now);
            Blocks.Add(session);
            Shell.Calendar.Reload();
            return Assert.IsType<SessionEditorViewModel>(Shell.Calendar.OpenSessionEditorForBlock(session.Id, Today));
        }

        private SessionEditorViewModel OpenMovedOccurrence()
        {
            var task = TaskItem.Create("Morning run — 5 km", Clock.Now);
            Tasks.Add(task);
            var series = CalendarBlock.CreateTaskSession(
                task.Id, Today, new TimeOnly(16, 0), new TimeOnly(17, 0), Clock.Now,
                RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
            Blocks.Add(series);
            Exceptions.Upsert(OccurrenceException.Move(series, Today, Thursday, new TimeOnly(9, 0), new TimeOnly(9, 45)));
            Shell.Calendar.Reload();
            var editor = Assert.IsType<SessionEditorViewModel>(Shell.Calendar.OpenSessionEditorForBlock(series.Id, Today));
            Assert.True(editor.IsMovingOccurrence, "the premise: Move only this occurrence is ticked");
            return editor;
        }

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            Window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        public Control Field(string name)
            => Window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);

        public Visual? Focused => TopLevel.GetTopLevel(Window)!.FocusManager!.GetFocusedElement() as Visual;

        /// <summary>A real key press: down, then up, through the window, as a keyboard sends it.</summary>
        public void Press(Key key, PhysicalKey physical)
        {
            Window.KeyPress(key, RawInputModifiers.None, physical, null);
            Window.KeyRelease(key, RawInputModifiers.None, physical, null);
            Render();
        }

        public void Dispose()
        {
            foreach (var popup in Window.GetVisualDescendants().OfType<Popup>().Where(p => p.IsOpen).ToList())
            {
                popup.IsOpen = false;
            }

            Window.Close();
            CultureInfo.CurrentCulture = _culture;
        }
    }

    private static Popup PickerPopup(Control field)
        => field.GetVisualDescendants().OfType<Popup>().Single(p => p.Name == "PART_Popup");

    /// <summary>Where focus is, for the failure messages: the element and its named ancestors.</summary>
    private static string Describe(Visual? visual)
        => visual is null
            ? "nothing"
            : string.Join(" < ", visual.GetSelfAndVisualAncestors().Take(6)
                .Select(v => $"{v.GetType().Name}{(v is Control { Name: { } name } ? "#" + name : string.Empty)}"));

    /// <summary>The field's value as the view model holds it: a date as yyyy-MM-dd, a time as HH:mm.</summary>
    private static string ValueOf(SessionEditorViewModel editor, string field)
    {
        var value = field switch
        {
            "SessionDatePicker" => (object?)editor.Schedule.Date,
            "SessionStartPicker" => editor.Schedule.Start,
            "SessionEndPicker" => editor.Schedule.End,
            "MoveDatePicker" => editor.MoveDate,
            "MoveStartPicker" => editor.MoveStart,
            "MoveEndPicker" => editor.MoveEnd,
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, null),
        };
        return value switch
        {
            DateTimeOffset date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TimeSpan time => time.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
            _ => "none",
        };
    }

    // ---- Opening ----

    [AvaloniaTheory]
    [InlineData("SessionDatePicker")]
    [InlineData("SessionStartPicker")]
    [InlineData("SessionEndPicker")]
    [InlineData("MoveDatePicker")]
    [InlineData("MoveStartPicker")]
    [InlineData("MoveEndPicker")]
    public void Enter_OnTheFocusedField_OpensItsPicker(string field)
    {
        using var scene = new Scene();
        var (editor, control) = scene.OpenWith(field);
        var popup = PickerPopup(control);
        Assert.False(popup.IsOpen);

        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.True(popup.IsOpen, $"Enter on {field} does not open its picker; focus is on {Describe(scene.Focused)}");
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
    }

    [AvaloniaTheory]
    [InlineData("SessionDatePicker")]
    [InlineData("SessionStartPicker")]
    [InlineData("SessionEndPicker")]
    [InlineData("MoveDatePicker")]
    [InlineData("MoveStartPicker")]
    [InlineData("MoveEndPicker")]
    public void Space_OnTheFocusedField_OpensItsPicker(string field)
    {
        using var scene = new Scene();
        var (editor, control) = scene.OpenWith(field);
        var popup = PickerPopup(control);

        scene.Press(Key.Space, PhysicalKey.Space);

        Assert.True(popup.IsOpen, $"Space on {field} does not open its picker; focus is on {Describe(scene.Focused)}");
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
    }

    // ---- Escape ----

    /// <summary>
    /// Escape in the open picker closes it, focus is back on the field, and the editor is still
    /// open. A second Escape, the picker closed, is the editor's own Escape, as before: this
    /// editor, opened on its own, closes.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("SessionDatePicker")]
    [InlineData("SessionStartPicker")]
    [InlineData("SessionEndPicker")]
    [InlineData("MoveDatePicker")]
    [InlineData("MoveStartPicker")]
    [InlineData("MoveEndPicker")]
    public void Escape_ClosesThePicker_FocusReturnsToTheField_AndTheEditorStaysOpen(string field)
    {
        using var scene = new Scene();
        var (editor, control) = scene.OpenWith(field);
        var popup = PickerPopup(control);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.True(popup.IsOpen, $"Enter on {field} does not open its picker");

        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.False(popup.IsOpen, $"Escape leaves {field}'s picker open; focus is on {Describe(scene.Focused)}");
        Assert.True(ReferenceEquals(control, scene.Focused), $"after Escape, focus is on {Describe(scene.Focused)}, not {field}");
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
        Assert.Null(editor.Gate);
        Assert.Null(editor.Confirmation);

        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
    }

    // ---- Choosing ----

    /// <summary>
    /// The picker's own keys, as after a click: Down steps its first column on by one (the month
    /// for a date, in en-US; the hour for a time), and Enter takes the value. The view model holds
    /// it, the field shows it, and the editor is dirty, as after a choice made with the mouse.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("SessionDatePicker", "2026-08-11", "2026-09-11")]
    [InlineData("SessionStartPicker", "09:00", "10:00")]
    [InlineData("SessionEndPicker", "10:00", "11:00")]
    [InlineData("MoveDatePicker", "2026-08-13", "2026-09-13")]
    [InlineData("MoveStartPicker", "09:00", "10:00")]
    [InlineData("MoveEndPicker", "09:45", "10:45")]
    public void TheKeyboard_ChoosesAValue_AndTheEditorHearsIt(string field, string before, string after)
    {
        using var scene = new Scene();
        var (editor, control) = scene.OpenWith(field);
        var popup = PickerPopup(control);
        Assert.Equal(before, ValueOf(editor, field));
        Assert.False(editor.IsDirty);

        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.True(popup.IsOpen, $"Enter on {field} does not open its picker");
        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        Assert.True(popup.IsOpen, $"Down closed {field}'s picker");
        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.False(popup.IsOpen, $"Enter in {field}'s picker leaves it open; focus is on {Describe(scene.Focused)}");
        Assert.Equal(after, ValueOf(editor, field));
        Assert.True(editor.IsDirty);
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
        var shown = control switch
        {
            DatePicker date => date.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TimePicker time => time.SelectedTime?.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
            _ => null,
        };
        Assert.Equal(after, shown);
    }

    // ---- The mouse ----

    /// <summary>
    /// A click opens the field as before. Escape in the picker a click opened closes the picker
    /// in the same way: focus on the field, the editor still open.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("SessionDatePicker")]
    [InlineData("SessionStartPicker")]
    [InlineData("SessionEndPicker")]
    [InlineData("MoveDatePicker")]
    [InlineData("MoveStartPicker")]
    [InlineData("MoveEndPicker")]
    public void Escape_ClosesAPickerAClickOpened_TheSameWay(string field)
    {
        using var scene = new Scene();
        var (editor, control) = scene.OpenWith(field);
        var popup = PickerPopup(control);
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), scene.Window)!.Value;
        scene.Window.MouseDown(center, MouseButton.Left);
        scene.Window.MouseUp(center, MouseButton.Left);
        scene.Render();
        Assert.True(popup.IsOpen, $"a click on {field} does not open its picker");

        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.False(popup.IsOpen, $"Escape leaves {field}'s picker open; focus is on {Describe(scene.Focused)}");
        Assert.True(ReferenceEquals(control, scene.Focused), $"after Escape, focus is on {Describe(scene.Focused)}, not {field}");
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
    }

    // ---- Pins ----

    /// <summary>
    /// A pin: the whole-task editor's Deadline field, where one Tab from Project lands on the
    /// field's own button, opens on Enter as it did before H5. That editor is not changed.
    /// </summary>
    [AvaloniaFact]
    public void TheDeadlineField_StillOpensOnEnter()
    {
        using var scene = new Scene();
        var task = TaskItem.Create("Draft §2.1", scene.Clock.Now, deadline: new DateOnly(2026, 8, 20));
        scene.Tasks.Add(task);
        var editor = scene.Shell.Calendar.OpenWholeTaskEditor(task.Id);
        scene.Render();
        var picker = (DatePicker)scene.Field("TaskDeadlinePicker");
        var popup = PickerPopup(picker);
        scene.Window.GetVisualDescendants().OfType<ComboBox>()
            .Single(c => AutomationProperties.GetName(c) == "Project").Focus(NavigationMethod.Tab);
        scene.Render();

        scene.Press(Key.Tab, PhysicalKey.Tab);
        var button = picker.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_FlyoutButton");
        Assert.Same(button, scene.Focused);
        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.True(popup.IsOpen, "Enter on the Deadline field's button no longer opens its picker");
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
    }
}
