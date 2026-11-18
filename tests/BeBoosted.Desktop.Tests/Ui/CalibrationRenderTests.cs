using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

public sealed class CalibrationRenderTests
{
    [AvaloniaFact]
    public void CaptureCalibrationReferenceScreens()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var (editorWindow, editorShell, editorTask) = CreateEditorScenario(width, height);
            editorShell.Calendar.OpenWholeTaskEditor(editorTask.Id);
            Capture(editorWindow, directory!, $"editor-margin-note-{width}x{height}.png");
            editorWindow.Close();

            var (draftWindow, draftShell) = CreateDraftScenario(width, height);
            draftShell.Calendar.CreateDraft(PlanningPeriod.ForToday(TestShell.DesignDate));
            Capture(draftWindow, directory!, $"plan-draft-reality-{width}x{height}.png");
            draftWindow.Close();

            var (weekWindow, weekShell) = CreateDraftScenario(width, height);
            weekShell.Calendar.CreateDraft(PlanningPeriod.ForWeek(TestShell.DesignDate));
            Capture(weekWindow, directory!, $"plan-draft-reality-week-{width}x{height}.png");
            weekWindow.Close();
        }
    }

    [AvaloniaFact]
    public void WholeTaskEditor_RendersTheExactTaskHistoryMarginNote()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var ledger = new InMemorySessionOutcomeLedger();
        var now = new DateTimeOffset(TestShell.DesignDate.ToDateTime(new TimeOnly(8, 0)));
        var task = TaskItem.Create("Draft essay", now, estimatedDuration: TimeSpan.FromMinutes(90));
        tasks.Add(task);
        ledger.Upsert(new SessionOutcomeRecord(
            CalendarBlockId.New(), TestShell.DesignDate.AddDays(-7), task.Id, null,
            BlockOutcome.NeedsMoreTime, PlannedMinutes: 90, RemainingMinutes: 40,
            RecordedAt: now));
        var shell = TestShell.Create(tasks: tasks, blocks: blocks, outcomeLedger: ledger);
        var window = new MainWindow { DataContext = shell, Width = 1280, Height = 800 };
        window.Show();

        shell.Calendar.OpenWholeTaskEditor(task.Id);
        window.CaptureRenderedFrame();

        var note = window.GetVisualDescendants().OfType<TextBlock>()
            .Single(block => block.Name == "EstimateMarginNoteText");
        Assert.True(note.IsEffectivelyVisible);
        Assert.Equal("Past sessions of this task: 2\u00A0h\u00A010 of 1\u00A0h\u00A030 planned", note.Text);
        Assert.Contains("meta", note.Classes);
        Assert.Contains("mono", note.Classes);
        window.Close();
    }

    [AvaloniaFact]
    public void TodayDraft_RendersTheExactAccessiblePlanningRealityNote()
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var ledger = new InMemorySessionOutcomeLedger();
        var now = new DateTimeOffset(TestShell.DesignDate.ToDateTime(new TimeOnly(8, 0)));
        for (var index = 1; index <= 4; index++)
        {
            var date = TestShell.DesignDate.AddDays(index * -7);
            var historyTaskId = TaskId.New();
            var block = CalendarBlock.CreateTaskSession(
                historyTaskId, date, new TimeOnly(9, 0), new TimeOnly(10, 0), now);
            block.RecordOutcome(BlockOutcome.Done, now);
            blocks.Add(block);
            ledger.Upsert(new SessionOutcomeRecord(
                block.Id, date, historyTaskId, null,
                BlockOutcome.Done, 60, null, now));
        }

        tasks.Add(TaskItem.Create("Plan me", now, estimatedDuration: TimeSpan.FromMinutes(30)));
        var shell = TestShell.Create(tasks: tasks, blocks: blocks, outcomeLedger: ledger);
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();

        shell.Calendar.CreateDraft(PlanningPeriod.ForToday(TestShell.DesignDate));
        window.CaptureRenderedFrame();

        const string expected =
            "Your Tuesdays have realized about 1\u00A0h of planned work (last 8 weeks).";
        var note = window.GetVisualDescendants().OfType<TextBlock>()
            .Single(block => block.IsEffectivelyVisible && block.Text == expected);
        Assert.Equal("Planning reality note", AutomationProperties.GetName(note));
        Assert.Contains("meta", note.Classes);
        Assert.Contains("mono", note.Classes);
        window.Close();
    }

    [AvaloniaFact]
    public void WeekDraft_RendersTheExactAccessiblePlanningRealityNoteOnTheFloatingCard()
    {
        var (window, shell) = CreateDraftScenario(1440, 960);

        shell.Calendar.CreateDraft(PlanningPeriod.ForWeek(TestShell.DesignDate));
        window.CaptureRenderedFrame();

        var note = window.GetVisualDescendants().OfType<TextBlock>()
            .Single(block => block.Name == "DraftRealityNoteText");
        Assert.True(note.IsEffectivelyVisible);
        Assert.Equal(
            "Your weeks have realized about 1\u00A0h of 1\u00A0h\u00A030 planned (last 8 weeks).",
            note.Text);
        Assert.Equal("Planning reality note", AutomationProperties.GetName(note));
        Assert.Contains("meta", note.Classes);
        Assert.Contains("mono", note.Classes);
        window.Close();
    }

    private static (MainWindow Window, ShellViewModel Shell, TaskItem Task)
        CreateEditorScenario(int width, int height)
    {
        var tasks = new InMemoryTaskRepository();
        var ledger = new InMemorySessionOutcomeLedger();
        var now = new DateTimeOffset(TestShell.DesignDate.ToDateTime(new TimeOnly(8, 0)));
        var task = TaskItem.Create("Draft essay", now, estimatedDuration: TimeSpan.FromMinutes(90));
        tasks.Add(task);
        ledger.Upsert(new SessionOutcomeRecord(
            CalendarBlockId.New(), TestShell.DesignDate.AddDays(-7), task.Id, null,
            BlockOutcome.NeedsMoreTime, PlannedMinutes: 90, RemainingMinutes: 40,
            RecordedAt: now));
        var shell = TestShell.Create(tasks: tasks, outcomeLedger: ledger);
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        return (window, shell, task);
    }

    private static (MainWindow Window, ShellViewModel Shell)
        CreateDraftScenario(int width, int height)
    {
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var ledger = new InMemorySessionOutcomeLedger();
        var now = new DateTimeOffset(TestShell.DesignDate.ToDateTime(new TimeOnly(8, 0)));
        for (var index = 1; index <= 4; index++)
        {
            var date = TestShell.DesignDate.AddDays(index * -7);
            var historyTaskId = TaskId.New();
            var block = CalendarBlock.CreateTaskSession(
                historyTaskId, date, new TimeOnly(9, 0), new TimeOnly(10, 0), now);
            block.RecordOutcome(BlockOutcome.Done, now);
            blocks.Add(block);
            ledger.Upsert(new SessionOutcomeRecord(
                block.Id, date, historyTaskId, null, BlockOutcome.Done, 60, null, now));
        }

        // Last week's Wednesday also planned two hours that did not happen, so a week
        // averages 1 h 30 planned against 1 h realized; Tuesdays are unaffected.
        var missedDate = TestShell.DesignDate.AddDays(-6);
        var missedTaskId = TaskId.New();
        var missed = CalendarBlock.CreateTaskSession(
            missedTaskId, missedDate, new TimeOnly(13, 0), new TimeOnly(15, 0), now);
        missed.RecordOutcome(BlockOutcome.DidntHappen, now);
        blocks.Add(missed);
        ledger.Upsert(new SessionOutcomeRecord(
            missed.Id, missedDate, missedTaskId, null, BlockOutcome.DidntHappen, 120, null, now));

        tasks.Add(TaskItem.Create("Plan me", now, estimatedDuration: TimeSpan.FromMinutes(30)));
        var shell = TestShell.Create(tasks: tasks, blocks: blocks, outcomeLedger: ledger);
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        return (window, shell);
    }

    private static void Capture(MainWindow window, string directory, string fileName)
    {
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, fileName), new PngBitmapEncoderOptions());
    }
}
