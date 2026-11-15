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
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// H5, fix round 1. Inside an open date or time picker, Tab moves to the next column and
/// Shift+Tab back to the one before, so every column (the day and the year of a date, the minute
/// and AM/PM of a time) can be set from the keyboard, in the session editor and in the whole-task
/// editor alike. And Escape with a picker open closes only the picker, everywhere a date or time
/// field is: in the whole-task editor it no longer closes the editor and discards its edits, and
/// in Today's schedule flyout it closes the picker and leaves the flyout open. Every key here is a
/// real key event, down and up, sent through the window. These tests read in en-US. Today is
/// Tuesday, August 11, 2026.
/// </summary>
public sealed class PickerKeysTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Thursday = Today.AddDays(2);    // Thu Aug 13

    /// <summary>
    /// A shell over its own stores, in en-US. The session editor's own three fields are a one-off
    /// session's, 9:00 to 10:00 today; its three move fields are a Tuesday series' occurrence
    /// today, already moved to Thursday, 9:00 to 9:45. The whole-task editor is a new task's,
    /// with its first session today, 9:00 to 10:00.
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
        public (SessionEditorViewModel Editor, Control Field) OpenSessionEditorWith(string field)
        {
            SessionEditorViewModel editor;
            if (field.StartsWith("Move", StringComparison.Ordinal))
            {
                var task = AddTask("Morning run — 5 km");
                var series = CalendarBlock.CreateTaskSession(
                    task.Id, Today, new TimeOnly(16, 0), new TimeOnly(17, 0), Clock.Now,
                    RecurrenceRule.Weekly(1, DayOfWeek.Tuesday));
                Blocks.Add(series);
                Exceptions.Upsert(OccurrenceException.Move(series, Today, Thursday, new TimeOnly(9, 0), new TimeOnly(9, 45)));
                Shell.Calendar.Reload();
                editor = Assert.IsType<SessionEditorViewModel>(Shell.Calendar.OpenSessionEditorForBlock(series.Id, Today));
                Assert.True(editor.IsMovingOccurrence, "the premise: Move only this occurrence is ticked");
            }
            else
            {
                var task = AddTask("Lab app");
                var session = CalendarBlock.CreateTaskSession(task.Id, Today, new TimeOnly(9, 0), new TimeOnly(10, 0), Clock.Now);
                Blocks.Add(session);
                Shell.Calendar.Reload();
                editor = Assert.IsType<SessionEditorViewModel>(Shell.Calendar.OpenSessionEditorForBlock(session.Id, Today));
            }

            Render();
            var control = Field(field);
            Assert.True(control.IsEffectivelyVisible, $"{field} is not on screen");
            FocusAndCheck(control);
            return (editor, control);
        }

        /// <summary>Opens a new task's whole-task editor, its first session today, 9:00 to 10:00.</summary>
        public WholeTaskEditorViewModel OpenNewTaskEditor()
        {
            Shell.Calendar.OpenNewTaskEditorAt(Today, new TimeOnly(9, 0), new TimeOnly(10, 0));
            Render();
            return Assert.IsType<WholeTaskEditorViewModel>(Shell.Calendar.ActiveTaskEditor);
        }

        /// <summary>
        /// Today, one unscheduled task, its schedule flyout opened by a real click on its Schedule:
        /// the form's date is today and its start 14:15 (the clock reads 14:10).
        /// </summary>
        public (Flyout Flyout, ScheduleFlyoutContent Content) OpenTodayFlyout()
        {
            Tasks.Add(TaskItem.Create("Finish personal statement draft", Clock.Now));
            Shell.Calendar.ViewKind = CalendarViewKind.Today;
            Shell.Calendar.Reload();
            Render();
            var schedule = Window.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && b.Flyout is Flyout { Content: ScheduleFlyoutContent });
            var flyout = Assert.IsType<Flyout>(schedule.Flyout);
            Click(schedule);
            Assert.True(flyout.IsOpen, "the premise: a click on Schedule opens its flyout");
            return (flyout, Assert.IsType<ScheduleFlyoutContent>(flyout.Content));
        }

        private TaskItem AddTask(string title)
        {
            var task = TaskItem.Create(title, Clock.Now);
            Tasks.Add(task);
            return task;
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

        /// <summary>Focuses <paramref name="target"/> as a Tab would, and checks that it holds focus.</summary>
        public void FocusAndCheck(InputElement target)
        {
            target.Focus(NavigationMethod.Tab);
            Render();
            Assert.True(ReferenceEquals(target, Focused), $"the premise: focus is on {Describe(Focused)}, not {Describe(target)}");
        }

        /// <summary>A real key press: down, then up, through the window, as a keyboard sends it.</summary>
        public void Press(Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.KeyPress(key, modifiers, physical, null);
            Window.KeyRelease(key, modifiers, physical, null);
            Render();
        }

        public void Tab() => Press(Key.Tab, PhysicalKey.Tab);

        public void ShiftTab() => Press(Key.Tab, PhysicalKey.Tab, RawInputModifiers.Shift);

        public void Click(Control control)
        {
            var point = control.TranslatePoint(
                new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)!.Value;
            Window.MouseDown(point, MouseButton.Left);
            Window.MouseUp(point, MouseButton.Left);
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

    // ---- I1: the session editor, Tab between the picker's columns ----

    /// <summary>
    /// Enter opens the picker on its first column. Tab moves to the second (the day of a date, the
    /// minute of a time) and the picker stays open; Down steps that column on by one and Enter
    /// takes the value. The view model holds it: the second column moved, not the first.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("SessionDatePicker", "2026-08-11", "2026-08-12")]
    [InlineData("SessionStartPicker", "09:00", "09:01")]
    [InlineData("SessionEndPicker", "10:00", "10:01")]
    [InlineData("MoveDatePicker", "2026-08-13", "2026-08-14")]
    [InlineData("MoveStartPicker", "09:00", "09:01")]
    [InlineData("MoveEndPicker", "09:45", "09:46")]
    public void SessionEditor_Tab_MovesToTheSecondColumn_AndTheKeyboardSetsIt(string field, string before, string after)
    {
        using var scene = new Scene();
        var (editor, control) = scene.OpenSessionEditorWith(field);
        var popup = PickerPopup(control);
        Assert.Equal(before, ValueOf(editor, field));
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.True(popup.IsOpen, $"Enter on {field} does not open its picker");
        Assert.True(
            ReferenceEquals(FirstColumn(control), scene.Focused),
            $"the premise: after Enter, focus is on {Describe(scene.Focused)}");

        scene.Tab();

        Assert.True(popup.IsOpen, $"Tab closed {field}'s picker; focus is on {Describe(scene.Focused)}");
        Assert.True(
            ReferenceEquals(SecondColumn(control), scene.Focused),
            $"Tab in {field}'s picker put focus on {Describe(scene.Focused)}, not its second column");

        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.False(popup.IsOpen, $"Enter in {field}'s picker leaves it open; focus is on {Describe(scene.Focused)}");
        Assert.Equal(after, ValueOf(editor, field));
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
    }

    /// <summary>On a date, a second Tab reaches the year, and the keyboard sets it.</summary>
    [AvaloniaTheory]
    [InlineData("SessionDatePicker", "2027-08-11")]
    [InlineData("MoveDatePicker", "2027-08-13")]
    public void SessionEditor_ASecondTab_ReachesTheYear(string field, string after)
    {
        using var scene = new Scene();
        var (editor, control) = scene.OpenSessionEditorWith(field);
        var popup = PickerPopup(control);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.True(popup.IsOpen, $"Enter on {field} does not open its picker");

        scene.Tab();
        scene.Tab();

        Assert.True(popup.IsOpen, $"two Tabs closed {field}'s picker; focus is on {Describe(scene.Focused)}");
        Assert.True(
            ReferenceEquals(Column(control, "PART_YearSelector"), scene.Focused),
            $"two Tabs in {field}'s picker put focus on {Describe(scene.Focused)}, not its year");

        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.False(popup.IsOpen, $"Enter in {field}'s picker leaves it open; focus is on {Describe(scene.Focused)}");
        Assert.Equal(after, ValueOf(editor, field));
    }

    /// <summary>On a time, two Tabs reach AM/PM, and the keyboard turns the morning into the evening.</summary>
    [AvaloniaTheory]
    [InlineData("SessionStartPicker", "21:00")]
    [InlineData("SessionEndPicker", "22:00")]
    [InlineData("MoveStartPicker", "21:00")]
    [InlineData("MoveEndPicker", "21:45")]
    public void SessionEditor_TheAmPmColumn_CanBeSet(string field, string after)
    {
        using var scene = new Scene();
        var (editor, control) = scene.OpenSessionEditorWith(field);
        var popup = PickerPopup(control);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.True(popup.IsOpen, $"Enter on {field} does not open its picker");

        scene.Tab();
        scene.Tab();

        Assert.True(popup.IsOpen, $"two Tabs closed {field}'s picker; focus is on {Describe(scene.Focused)}");
        Assert.True(
            ReferenceEquals(Column(control, "PART_PeriodSelector"), scene.Focused),
            $"two Tabs in {field}'s picker put focus on {Describe(scene.Focused)}, not its AM/PM");

        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.False(popup.IsOpen, $"Enter in {field}'s picker leaves it open; focus is on {Describe(scene.Focused)}");
        Assert.Equal(after, ValueOf(editor, field));
    }

    /// <summary>
    /// Shift+Tab moves back a column and the picker stays open; from the first column it stays
    /// inside the picker too. Escape then still closes the picker and puts focus on the field.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("SessionDatePicker")]
    [InlineData("SessionStartPicker")]
    [InlineData("SessionEndPicker")]
    [InlineData("MoveDatePicker")]
    [InlineData("MoveStartPicker")]
    [InlineData("MoveEndPicker")]
    public void SessionEditor_ShiftTab_MovesBackAColumn_AndStaysInThePicker(string field)
    {
        using var scene = new Scene();
        var (editor, control) = scene.OpenSessionEditorWith(field);
        var popup = PickerPopup(control);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.True(popup.IsOpen, $"Enter on {field} does not open its picker");
        scene.Tab();
        Assert.True(
            ReferenceEquals(SecondColumn(control), scene.Focused),
            $"Tab in {field}'s picker put focus on {Describe(scene.Focused)}, not its second column");

        scene.ShiftTab();

        Assert.True(popup.IsOpen, $"Shift+Tab closed {field}'s picker; focus is on {Describe(scene.Focused)}");
        Assert.True(
            ReferenceEquals(FirstColumn(control), scene.Focused),
            $"Shift+Tab in {field}'s picker put focus on {Describe(scene.Focused)}, not back on its first column");

        scene.ShiftTab();

        Assert.True(popup.IsOpen, $"Shift+Tab from the first column closed {field}'s picker");
        Assert.True(
            IsInsideThePicker(control, scene.Focused),
            $"Shift+Tab from {field}'s first column left the picker for {Describe(scene.Focused)}");

        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.False(popup.IsOpen, $"Escape leaves {field}'s picker open; focus is on {Describe(scene.Focused)}");
        Assert.True(ReferenceEquals(control, scene.Focused), $"after Escape, focus is on {Describe(scene.Focused)}, not {field}");
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
    }

    // ---- Item 2: the whole-task editor ----

    /// <summary>
    /// A new task, a title typed into it. Enter on a date or time field (its own button is the Tab
    /// stop here) opens the picker; Escape closes the picker, focus is back on the field, and the
    /// editor is still open with the title as typed: nothing is discarded and nothing asks. A
    /// second Escape, the picker closed, is the editor's own Escape, as before: the editor closes.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("TaskDeadlinePicker")]
    [InlineData("InlineDatePicker")]
    [InlineData("InlineStartPicker")]
    [InlineData("InlineEndPicker")]
    public void WholeTaskEditor_Escape_ClosesOnlyThePicker_AndTheUnsavedEditsStay(string field)
    {
        using var scene = new Scene();
        var editor = scene.OpenNewTaskEditor();
        scene.FocusAndCheck(Assert.IsType<TextBox>(scene.Field("TaskTitleBox")));
        scene.Window.KeyTextInput("Lab report");
        scene.Render();
        Assert.Equal("Lab report", editor.Title);
        var control = scene.Field(field);
        var button = FlyoutButton(control);
        var popup = PickerPopup(control);
        scene.FocusAndCheck(button);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.True(popup.IsOpen, $"Enter on {field}'s button does not open its picker");

        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
        Assert.False(popup.IsOpen, $"Escape leaves {field}'s picker open; focus is on {Describe(scene.Focused)}");
        Assert.True(ReferenceEquals(button, scene.Focused), $"after Escape, focus is on {Describe(scene.Focused)}, not {field}");
        Assert.Equal("Lab report", editor.Title);
        Assert.Null(editor.Gate);
        Assert.Null(editor.Confirmation);

        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
    }

    /// <summary>
    /// Tab between the columns works here too. Enter opens the picker with focus on its first
    /// column; then Tab moves to the second column and the picker stays open, and Down and Enter
    /// set it.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("TaskDeadlinePicker", "2026-08-20", "2026-08-21")]
    [InlineData("InlineDatePicker", "2026-08-11", "2026-08-12")]
    [InlineData("InlineStartPicker", "09:00", "09:01")]
    [InlineData("InlineEndPicker", "10:00", "10:01")]
    public void WholeTaskEditor_Tab_MovesToTheSecondColumn_AndTheKeyboardSetsIt(string field, string before, string after)
    {
        using var scene = new Scene();
        var editor = scene.OpenNewTaskEditor();
        editor.Deadline = new DateTimeOffset(new DateTime(2026, 8, 20));
        scene.Render();
        Assert.Equal(before, ValueOf(editor, field));
        var control = scene.Field(field);
        var popup = PickerPopup(control);
        scene.FocusAndCheck(FlyoutButton(control));
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.True(popup.IsOpen, $"Enter on {field}'s button does not open its picker");
        scene.Render();
        Assert.True(
            ReferenceEquals(FirstColumn(control), scene.Focused),
            $"the premise: focus is on {Describe(scene.Focused)}, not {field}'s first column");

        scene.Tab();

        Assert.True(popup.IsOpen, $"Tab closed {field}'s picker; focus is on {Describe(scene.Focused)}");
        Assert.True(
            ReferenceEquals(SecondColumn(control), scene.Focused),
            $"Tab in {field}'s picker put focus on {Describe(scene.Focused)}, not its second column");

        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.False(popup.IsOpen, $"Enter in {field}'s picker leaves it open; focus is on {Describe(scene.Focused)}");
        Assert.Equal(after, ValueOf(editor, field));
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
    }

    // ---- Round 2, item 1: Enter on the whole-task editor's fields puts focus in the picker ----

    /// <summary>
    /// Enter on the field (its button is the Tab stop here) opens the picker with focus on its
    /// first column, so the arrows work at once: Down steps the month of a date, or the hour of a
    /// time, on by one, and Enter takes it into the view model.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("TaskDeadlinePicker", "2026-08-20", "2026-09-20")]
    [InlineData("InlineDatePicker", "2026-08-11", "2026-09-11")]
    [InlineData("InlineStartPicker", "09:00", "10:00")]
    [InlineData("InlineEndPicker", "10:00", "11:00")]
    public void WholeTaskEditor_Enter_PutsFocusInTheFirstColumn_AndTheKeyboardSetsIt(string field, string before, string after)
    {
        using var scene = new Scene();
        var editor = scene.OpenNewTaskEditor();
        editor.Deadline = new DateTimeOffset(new DateTime(2026, 8, 20));
        scene.Render();
        Assert.Equal(before, ValueOf(editor, field));
        var control = scene.Field(field);
        var popup = PickerPopup(control);
        scene.FocusAndCheck(FlyoutButton(control));

        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.True(popup.IsOpen, $"Enter on {field}'s button does not open its picker");
        Assert.True(
            ReferenceEquals(FirstColumn(control), scene.Focused),
            $"after Enter on {field}, focus is on {Describe(scene.Focused)}, not its first column");

        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.False(popup.IsOpen, $"Enter in {field}'s picker leaves it open; focus is on {Describe(scene.Focused)}");
        Assert.Equal(after, ValueOf(editor, field));
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
    }

    /// <summary>Space opens the picker too (the button's own key), and focus goes in just the same.</summary>
    [AvaloniaTheory]
    [InlineData("TaskDeadlinePicker")]
    [InlineData("InlineDatePicker")]
    [InlineData("InlineStartPicker")]
    [InlineData("InlineEndPicker")]
    public void WholeTaskEditor_Space_PutsFocusInTheFirstColumn(string field)
    {
        using var scene = new Scene();
        scene.OpenNewTaskEditor();
        var control = scene.Field(field);
        var popup = PickerPopup(control);
        scene.FocusAndCheck(FlyoutButton(control));

        scene.Press(Key.Space, PhysicalKey.Space);

        Assert.True(popup.IsOpen, $"Space on {field}'s button does not open its picker");
        Assert.True(
            ReferenceEquals(FirstColumn(control), scene.Focused),
            $"after Space on {field}, focus is on {Describe(scene.Focused)}, not its first column");
    }

    /// <summary>
    /// M1. Escape from inside the open picker (focus on its first column, after Enter) closes only
    /// the picker: focus is back on the field's button, the editor is still open with the title as
    /// typed, nothing asks. Enter again opens it with focus in its first column again.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("TaskDeadlinePicker")]
    [InlineData("InlineDatePicker")]
    [InlineData("InlineStartPicker")]
    [InlineData("InlineEndPicker")]
    public void WholeTaskEditor_EscapeFromInsideThePicker_ClosesOnlyThePicker(string field)
    {
        using var scene = new Scene();
        var editor = scene.OpenNewTaskEditor();
        scene.FocusAndCheck(Assert.IsType<TextBox>(scene.Field("TaskTitleBox")));
        scene.Window.KeyTextInput("Lab report");
        scene.Render();
        var control = scene.Field(field);
        var button = FlyoutButton(control);
        var popup = PickerPopup(control);
        scene.FocusAndCheck(button);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.True(
            popup.IsOpen && ReferenceEquals(FirstColumn(control), scene.Focused),
            $"the premise: after Enter on {field}, the picker is open with focus on its first column; focus is on {Describe(scene.Focused)}");

        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
        Assert.False(popup.IsOpen, $"Escape leaves {field}'s picker open; focus is on {Describe(scene.Focused)}");
        Assert.True(ReferenceEquals(button, scene.Focused), $"after Escape, focus is on {Describe(scene.Focused)}, not {field}");
        Assert.Equal("Lab report", editor.Title);
        Assert.Null(editor.Gate);
        Assert.Null(editor.Confirmation);

        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.True(popup.IsOpen, $"a second Enter on {field}'s button does not open its picker");
        Assert.True(
            ReferenceEquals(FirstColumn(control), scene.Focused),
            $"after a second Enter on {field}, focus is on {Describe(scene.Focused)}, not its first column");
    }

    // ---- Item 2: Today's schedule flyout ----

    /// <summary>
    /// Today's schedule flyout, opened by a real click on an unscheduled task's Schedule. Enter on
    /// the date or start field's button opens its picker; Escape closes the picker, focus is back
    /// on the field, and the flyout stays open. Headless draws the flyout and the picker inside
    /// the window; on the real platform each is a popup window of its own.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("Date")]
    [InlineData("Start time")]
    public void TodayFlyout_Escape_ClosesOnlyThePicker_AndTheFlyoutStaysOpen(string fieldName)
    {
        using var scene = new Scene();
        scene.Tasks.Add(TaskItem.Create("Finish personal statement draft", scene.Clock.Now));
        scene.Shell.Calendar.ViewKind = CalendarViewKind.Today;
        scene.Shell.Calendar.Reload();
        scene.Render();
        var schedule = scene.Window.GetVisualDescendants().OfType<Button>()
            .Single(b => b.IsEffectivelyVisible && b.Flyout is Flyout { Content: ScheduleFlyoutContent });
        var flyout = Assert.IsType<Flyout>(schedule.Flyout);
        scene.Click(schedule);
        Assert.True(flyout.IsOpen, "the premise: a click on Schedule opens its flyout");
        var control = Assert.IsType<ScheduleFlyoutContent>(flyout.Content).GetVisualDescendants()
            .OfType<TemplatedControl>()
            .Single(c => c is DatePicker or TimePicker && AutomationProperties.GetName(c) == fieldName);
        var button = FlyoutButton(control);
        var popup = PickerPopup(control);
        scene.FocusAndCheck(button);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.True(popup.IsOpen, $"Enter on the {fieldName} field's button does not open its picker");

        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.False(popup.IsOpen, $"Escape leaves the {fieldName} picker open; focus is on {Describe(scene.Focused)}");
        Assert.True(flyout.IsOpen, "Escape in the picker closed the flyout too");
        Assert.True(ReferenceEquals(button, scene.Focused), $"after Escape, focus is on {Describe(scene.Focused)}, not the {fieldName} field");
    }

    // ---- Round 2: the Today flyout's pickers from the keyboard ----

    /// <summary>
    /// Item 1. Enter on the field's button opens the picker with focus on its first column: Down
    /// steps the month, or the hour, on by one, and Enter takes it into the form. The flyout stays.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("Date", "2026-08-11", "2026-09-11")]
    [InlineData("Start time", "14:15", "15:15")]
    public void TodayFlyout_Enter_PutsFocusInTheFirstColumn_AndTheKeyboardSetsIt(string fieldName, string before, string after)
    {
        using var scene = new Scene();
        var (flyout, content) = scene.OpenTodayFlyout();
        var control = FlyoutField(content, fieldName);
        var popup = PickerPopup(control);
        Assert.Equal(before, ValueOf(content, fieldName));
        scene.FocusAndCheck(FlyoutButton(control));

        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.True(popup.IsOpen, $"Enter on the {fieldName} field's button does not open its picker");
        Assert.True(
            ReferenceEquals(FirstColumn(control), scene.Focused),
            $"after Enter on the {fieldName} field, focus is on {Describe(scene.Focused)}, not its first column");

        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.False(popup.IsOpen, $"Enter in the {fieldName} picker leaves it open; focus is on {Describe(scene.Focused)}");
        Assert.Equal(after, ValueOf(content, fieldName));
        Assert.True(flyout.IsOpen, $"Enter in the {fieldName} picker closed the flyout");
    }

    /// <summary>Item 1. Space on the field's button opens the picker with focus on its first column too.</summary>
    [AvaloniaTheory]
    [InlineData("Date")]
    [InlineData("Start time")]
    public void TodayFlyout_Space_PutsFocusInTheFirstColumn(string fieldName)
    {
        using var scene = new Scene();
        var (_, content) = scene.OpenTodayFlyout();
        var control = FlyoutField(content, fieldName);
        var popup = PickerPopup(control);
        scene.FocusAndCheck(FlyoutButton(control));

        scene.Press(Key.Space, PhysicalKey.Space);

        Assert.True(popup.IsOpen, $"Space on the {fieldName} field's button does not open its picker");
        Assert.True(
            ReferenceEquals(FirstColumn(control), scene.Focused),
            $"after Space on the {fieldName} field, focus is on {Describe(scene.Focused)}, not its first column");
    }

    /// <summary>
    /// Item 1. From that first column, Tab moves to the second (the day; the minute, in steps of
    /// 15 here) and the picker stays open; Down and Enter set it.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("Date", "2026-08-12")]
    [InlineData("Start time", "14:30")]
    public void TodayFlyout_Tab_MovesToTheSecondColumn_AndTheKeyboardSetsIt(string fieldName, string after)
    {
        using var scene = new Scene();
        var (flyout, content) = scene.OpenTodayFlyout();
        var control = FlyoutField(content, fieldName);
        var popup = PickerPopup(control);
        scene.FocusAndCheck(FlyoutButton(control));
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.True(
            popup.IsOpen && ReferenceEquals(FirstColumn(control), scene.Focused),
            $"the premise: after Enter on the {fieldName} field, the picker is open with focus on its first column; focus is on {Describe(scene.Focused)}");

        scene.Tab();

        Assert.True(popup.IsOpen, $"Tab closed the {fieldName} picker; focus is on {Describe(scene.Focused)}");
        Assert.True(
            ReferenceEquals(SecondColumn(control), scene.Focused),
            $"Tab in the {fieldName} picker put focus on {Describe(scene.Focused)}, not its second column");

        scene.Press(Key.Down, PhysicalKey.ArrowDown);
        scene.Press(Key.Enter, PhysicalKey.Enter);

        Assert.False(popup.IsOpen, $"Enter in the {fieldName} picker leaves it open; focus is on {Describe(scene.Focused)}");
        Assert.Equal(after, ValueOf(content, fieldName));
        Assert.True(flyout.IsOpen, $"Enter in the {fieldName} picker closed the flyout");
    }

    /// <summary>
    /// M1. Escape from inside the open picker (focus on its first column, after Enter) closes only
    /// the picker, with focus back on the field's button. Headless draws the flyout inside the
    /// window, where the window's own Escape binding never closes the flyout, so "the flyout is
    /// still open" cannot fail here; the picker closing and the focus can.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("Date")]
    [InlineData("Start time")]
    public void TodayFlyout_EscapeFromInsideThePicker_ClosesOnlyThePicker(string fieldName)
    {
        using var scene = new Scene();
        var (flyout, content) = scene.OpenTodayFlyout();
        var control = FlyoutField(content, fieldName);
        var button = FlyoutButton(control);
        var popup = PickerPopup(control);
        scene.FocusAndCheck(button);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        Assert.True(
            popup.IsOpen && ReferenceEquals(FirstColumn(control), scene.Focused),
            $"the premise: after Enter on the {fieldName} field, the picker is open with focus on its first column; focus is on {Describe(scene.Focused)}");

        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.False(popup.IsOpen, $"Escape leaves the {fieldName} picker open; focus is on {Describe(scene.Focused)}");
        Assert.True(ReferenceEquals(button, scene.Focused), $"after Escape, focus is on {Describe(scene.Focused)}, not the {fieldName} field");
        Assert.True(flyout.IsOpen, "Escape in the picker closed the flyout too");
    }

    /// <summary>
    /// Item 2. Shift+Tab inside the flyout's picker moves back a column and the picker stays open;
    /// from the first column it stays inside the picker too. Escape then closes only the picker.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("Date")]
    [InlineData("Start time")]
    public void TodayFlyout_ShiftTab_MovesBackAColumn_AndStaysInThePicker(string fieldName)
    {
        using var scene = new Scene();
        var (flyout, content) = scene.OpenTodayFlyout();
        var control = FlyoutField(content, fieldName);
        var button = FlyoutButton(control);
        var popup = PickerPopup(control);
        scene.FocusAndCheck(button);
        scene.Press(Key.Enter, PhysicalKey.Enter);
        scene.Tab();
        Assert.True(
            popup.IsOpen && ReferenceEquals(SecondColumn(control), scene.Focused),
            $"the premise: Enter, Tab put focus on the {fieldName} picker's second column; focus is on {Describe(scene.Focused)}");

        scene.ShiftTab();

        Assert.True(popup.IsOpen, $"Shift+Tab closed the {fieldName} picker; focus is on {Describe(scene.Focused)}");
        Assert.True(
            ReferenceEquals(FirstColumn(control), scene.Focused),
            $"Shift+Tab in the {fieldName} picker put focus on {Describe(scene.Focused)}, not back on its first column");

        scene.ShiftTab();

        Assert.True(popup.IsOpen, $"Shift+Tab from the first column closed the {fieldName} picker");
        Assert.True(
            IsInsideThePicker(control, scene.Focused),
            $"Shift+Tab from the {fieldName} picker's first column left the picker for {Describe(scene.Focused)}");

        scene.Press(Key.Escape, PhysicalKey.Escape);

        Assert.False(popup.IsOpen, $"Escape leaves the {fieldName} picker open; focus is on {Describe(scene.Focused)}");
        Assert.True(ReferenceEquals(button, scene.Focused), $"after Escape, focus is on {Describe(scene.Focused)}, not the {fieldName} field");
        Assert.True(flyout.IsOpen, "Escape in the picker closed the flyout too");
    }

    // ---- Round 2, N1: a picker closes when focus leaves it ----

    /// <summary>
    /// A picker opened with a click, then Tab: focus moves on to the next stop and the picker
    /// closes with it, rather than staying on screen over the rest of the editor.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("SessionDatePicker", "SessionStartPicker")]
    [InlineData("SessionStartPicker", "SessionEndPicker")]
    [InlineData("MoveDatePicker", "MoveStartPicker")]
    [InlineData("MoveStartPicker", "MoveEndPicker")]
    public void SessionEditor_Tab_FromAClickOpenedPicker_ClosesIt(string field, string next)
    {
        using var scene = new Scene();
        var (editor, control) = scene.OpenSessionEditorWith(field);
        var popup = PickerPopup(control);
        ClickOpen(scene, control, popup, field);

        scene.Tab();

        Assert.False(popup.IsOpen, $"Tab from {field} leaves its picker open; focus is on {Describe(scene.Focused)}");
        Assert.True(IsOnOrIn(scene.Field(next), scene.Focused), $"Tab from {field} put focus on {Describe(scene.Focused)}, not {next}");
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
    }

    /// <inheritdoc cref="SessionEditor_Tab_FromAClickOpenedPicker_ClosesIt"/>
    [AvaloniaTheory]
    [InlineData("TaskDeadlinePicker", "TaskEstimateBox")]
    [InlineData("InlineDatePicker", "InlineStartPicker")]
    [InlineData("InlineStartPicker", "InlineEndPicker")]
    public void WholeTaskEditor_Tab_FromAClickOpenedPicker_ClosesIt(string field, string next)
    {
        using var scene = new Scene();
        var editor = scene.OpenNewTaskEditor();
        var control = scene.Field(field);
        var popup = PickerPopup(control);
        ClickOpen(scene, control, popup, field);

        scene.Tab();

        Assert.False(popup.IsOpen, $"Tab from {field} leaves its picker open; focus is on {Describe(scene.Focused)}");
        Assert.True(IsOnOrIn(scene.Field(next), scene.Focused), $"Tab from {field} put focus on {Describe(scene.Focused)}, not {next}");
        Assert.Same(editor, scene.Shell.Calendar.ActiveTaskEditor);
    }

    /// <inheritdoc cref="SessionEditor_Tab_FromAClickOpenedPicker_ClosesIt"/>
    [AvaloniaTheory]
    [InlineData("Date", "Start time")]
    [InlineData("Start time", "Duration minutes")]
    public void TodayFlyout_Tab_FromAClickOpenedPicker_ClosesIt(string fieldName, string next)
    {
        using var scene = new Scene();
        var (flyout, content) = scene.OpenTodayFlyout();
        var control = FlyoutField(content, fieldName);
        var popup = PickerPopup(control);
        ClickOpen(scene, control, popup, fieldName);

        scene.Tab();

        var nextField = content.GetVisualDescendants().OfType<Control>().Single(c => AutomationProperties.GetName(c) == next);
        Assert.False(popup.IsOpen, $"Tab from the {fieldName} field leaves its picker open; focus is on {Describe(scene.Focused)}");
        Assert.True(IsOnOrIn(nextField, scene.Focused), $"Tab from the {fieldName} field put focus on {Describe(scene.Focused)}, not {next}");
        Assert.True(flyout.IsOpen, $"Tab from the {fieldName} field closed the flyout");
    }

    /// <summary>A real click opens the field's picker; focus is on the field (or its button), not inside the picker.</summary>
    private static void ClickOpen(Scene scene, Control field, Popup popup, string name)
    {
        scene.Click(field);
        Assert.True(popup.IsOpen, $"the premise: a click on {name} opens its picker");
        Assert.True(
            IsOnOrIn(field, scene.Focused),
            $"the premise: after a click on {name}, focus is on {Describe(scene.Focused)}, not the field");
    }

    private static Popup PickerPopup(Control field)
        => field.GetVisualDescendants().OfType<Popup>().Single(p => p.Name == "PART_Popup");

    /// <summary>The field's own button: the whole-task editor's and the flyout's Tab stop.</summary>
    private static Button FlyoutButton(Control field)
        => field.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_FlyoutButton");

    /// <summary>One column of the field's open picker, by its part name.</summary>
    private static DateTimePickerPanel Column(Control field, string part)
        => Assert.IsAssignableFrom<Visual>(PickerPopup(field).Child).GetVisualDescendants()
            .OfType<DateTimePickerPanel>().Single(p => p.Name == part);

    /// <summary>The first column: the month of a date (en-US), the hour of a time.</summary>
    private static DateTimePickerPanel FirstColumn(Control field)
        => Column(field, field is DatePicker ? "PART_MonthSelector" : "PART_HourSelector");

    /// <summary>The second column: the day of a date (en-US), the minute of a time.</summary>
    private static DateTimePickerPanel SecondColumn(Control field)
        => Column(field, field is DatePicker ? "PART_DaySelector" : "PART_MinuteSelector");

    private static bool IsInsideThePicker(Control field, Visual? visual)
        => visual is not null && PickerPopup(field).Child is Visual content
            && visual.GetSelfAndVisualAncestors().Contains(content);

    /// <summary>Where focus is, for the failure messages: the element and its named ancestors.</summary>
    private static string Describe(Visual? visual)
        => visual is null
            ? "nothing"
            : string.Join(" < ", visual.GetSelfAndVisualAncestors().Take(6)
                .Select(v => $"{v.GetType().Name}{(v is Control { Name: { } name } ? "#" + name : string.Empty)}"));

    /// <summary>A value as the tests write it: a date as yyyy-MM-dd, a time as HH:mm.</summary>
    private static string Format(object? value) => value switch
    {
        DateTimeOffset date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeSpan time => time.ToString(@"hh\:mm", CultureInfo.InvariantCulture),
        _ => "none",
    };

    /// <summary>The session editor's field value, as its view model holds it.</summary>
    private static string ValueOf(SessionEditorViewModel editor, string field) => Format(field switch
    {
        "SessionDatePicker" => (object?)editor.Schedule.Date,
        "SessionStartPicker" => editor.Schedule.Start,
        "SessionEndPicker" => editor.Schedule.End,
        "MoveDatePicker" => editor.MoveDate,
        "MoveStartPicker" => editor.MoveStart,
        "MoveEndPicker" => editor.MoveEnd,
        _ => throw new ArgumentOutOfRangeException(nameof(field), field, null),
    });

    /// <summary>The whole-task editor's field value, as its view model holds it.</summary>
    private static string ValueOf(WholeTaskEditorViewModel editor, string field) => Format(field switch
    {
        "TaskDeadlinePicker" => (object?)editor.Deadline,
        "InlineDatePicker" => editor.InlineSchedule.Date,
        "InlineStartPicker" => editor.InlineSchedule.Start,
        "InlineEndPicker" => editor.InlineSchedule.End,
        _ => throw new ArgumentOutOfRangeException(nameof(field), field, null),
    });

    /// <summary>One of the schedule flyout's two fields, by its accessible name.</summary>
    private static TemplatedControl FlyoutField(ScheduleFlyoutContent content, string fieldName)
        => content.GetVisualDescendants().OfType<TemplatedControl>()
            .Single(c => c is DatePicker or TimePicker && AutomationProperties.GetName(c) == fieldName);

    /// <summary>The schedule flyout's field value, as its view model holds it.</summary>
    private static string ValueOf(ScheduleFlyoutContent content, string fieldName)
    {
        var form = Assert.IsType<ScheduleFlyoutViewModel>(content.DataContext);
        return Format(fieldName switch
        {
            "Date" => (object?)form.Date,
            "Start time" => form.Start,
            _ => throw new ArgumentOutOfRangeException(nameof(fieldName), fieldName, null),
        });
    }

    /// <summary>Whether focus is on <paramref name="target"/> or inside it (a numeric field's text box).</summary>
    private static bool IsOnOrIn(Visual target, Visual? focused)
        => focused is not null && focused.GetSelfAndVisualAncestors().Contains(target);
}
