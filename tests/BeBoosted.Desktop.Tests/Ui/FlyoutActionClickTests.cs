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
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// A flyout's action buttons, pressed with the pointer as a person presses them — not by
/// executing their commands. Button raises Click before it reads its Command, so a flyout
/// that closes inside Click detaches its content and the command never runs. Design date:
/// Tuesday 11 August 2026, the clock at 14:10; the sessions here are this afternoon.
/// </summary>
public sealed class FlyoutActionClickTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;

    private sealed record Scene(
        MainWindow Window, ShellViewModel Shell, InMemoryCalendarBlockRepository Blocks, CalendarBlock Session, TaskItem Loose);

    private static Scene Show(CalendarViewKind view)
    {
        var clock = new FakeClock(Today);
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var task = TaskItem.Create("Read Jane Eyre", clock.Now, estimatedDuration: TimeSpan.FromMinutes(90));
        tasks.Add(task);
        var session = CalendarBlock.CreateTaskSession(task.Id, Today, new TimeOnly(15, 0), new TimeOnly(16, 30), clock.Now);
        blocks.Add(session);
        var loose = TaskItem.Create("Draft essay outline", clock.Now, estimatedDuration: TimeSpan.FromMinutes(45));
        tasks.Add(loose);

        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        shell.Calendar.ViewKind = view;
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        Render(window);
        return new Scene(window, shell, blocks, session, loose);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A real press and release over the control's centre.</summary>
    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Render(window);
    }

    private static Button VisibleButton(Window window, Func<Button, bool> match)
        => window.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && match(button));

    private static CalendarBlockView BlockView(Window window, CalendarBlock session)
        => window.GetVisualDescendants().OfType<CalendarBlockView>()
            .Single(view => view.DataContext is CalendarBlockViewModel { IsProposal: false } block && block.Id == session.Id);

    private static Border RowView(Window window, Func<DailyRowViewModel, bool> match)
        => window.GetVisualDescendants().OfType<Border>()
            .Single(border => border.Classes.Contains("dailyRow") && border.IsEffectivelyVisible
                && border.DataContext is DailyRowViewModel row && match(row));

    [AvaloniaFact]
    public void TheWeekBlocksOpenDeskItem_OpensTheDesk_OnARealClick()
    {
        var scene = Show(CalendarViewKind.Week);
        var block = BlockView(scene.Window, scene.Session);
        var flyout = Assert.IsAssignableFrom<FlyoutBase>(block.FindControl<Border>("BlockBorder")!.ContextFlyout);
        flyout.ShowAt(block);
        Render(scene.Window);

        Click(scene.Window, VisibleButton(scene.Window, b => AutomationProperties.GetName(b) == "Open desk for Read Jane Eyre"));

        Assert.Equal(scene.Session.Id, scene.Shell.ActiveDesk?.BlockId);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheWeekBlocksDidntHappen_RecordsIt_OnARealClick()
    {
        var scene = Show(CalendarViewKind.Week);
        var block = BlockView(scene.Window, scene.Session);
        Click(scene.Window, block.FindControl<Button>("OutcomeButton")!);

        Click(scene.Window, VisibleButton(scene.Window, b => b.Content as string == "Didn't happen"));

        Assert.Equal(BlockOutcome.DidntHappen, scene.Blocks.GetById(scene.Session.Id)?.Outcome);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheTodayRowsNeedsMoreTimeSave_RecordsItWithTheMinutes_OnARealClick()
    {
        var scene = Show(CalendarViewKind.Today);
        var row = RowView(scene.Window, r => r.BlockId == scene.Session.Id);
        ((DailyRowViewModel)row.DataContext!).RemainingMinutes = 40;
        Click(scene.Window, VisibleButton(scene.Window, b => AutomationProperties.GetName(b) == "Record outcome for Read Jane Eyre"));

        Click(scene.Window, VisibleButton(scene.Window, b => b.Content as string == "Save"));

        Assert.Equal(BlockOutcome.NeedsMoreTime, scene.Blocks.GetById(scene.Session.Id)?.Outcome);
        var reslot = Assert.Single(scene.Shell.Calendar.Daily.ScheduledRows, r => r.Kind == DailyRowKind.Proposal);
        Assert.Equal("Re-slot · 40 min left", reslot.SessionLabel);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheTodayProposalsApprove_ApprovesIt_OnARealClick()
    {
        var scene = Show(CalendarViewKind.Today);
        scene.Shell.Calendar.CreateDraft(PlanningPeriod.ForToday(Today));
        Render(scene.Window);
        Assert.True(scene.Shell.Calendar.HasDraft);
        Click(scene.Window, VisibleButton(scene.Window, b => AutomationProperties.GetName(b) == "Proposal actions for Draft essay outline"));

        Click(scene.Window, VisibleButton(scene.Window, b => b.Content as string == "Approve this session"));

        Assert.False(scene.Shell.Calendar.HasDraft);
        Assert.Contains(scene.Blocks.GetAll(), b => b.TaskId == scene.Loose.Id && b.Kind == BlockKind.TaskSession);
        scene.Window.Close();
    }

    /// <summary>H7, the owner's D5: the Week proposal's action says "session", as Today's does.</summary>
    [AvaloniaFact]
    public void TheWeekProposalsApproveThisSession_ApprovesIt_OnARealClick()
    {
        var scene = Show(CalendarViewKind.Week);
        scene.Shell.Calendar.CreateDraft(PlanningPeriod.ForToday(Today));
        Render(scene.Window);
        Assert.True(scene.Shell.Calendar.HasDraft);
        Click(scene.Window, VisibleButton(scene.Window, b => AutomationProperties.GetName(b) == "Proposal actions for Draft essay outline"));

        Click(scene.Window, VisibleButton(scene.Window, b => b.Content as string == "Approve this session"));

        Assert.False(scene.Shell.Calendar.HasDraft);
        Assert.Contains(scene.Blocks.GetAll(), b => b.TaskId == scene.Loose.Id && b.Kind == BlockKind.TaskSession);
        scene.Window.Close();
    }
}
