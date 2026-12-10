using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The completion offer on the Calendar's toast (Slice C, Task C6), as drawn: completing the last
/// open task linked to an item shows <c>Completed "{task}".</c> with the offer as the toast's one
/// button in Undo's place; a click on it marks the item done. A completion with nothing to offer
/// stays silent, as every completion was before.
/// </summary>
public sealed class CompletionOfferToastTests
{
    private sealed record Scene(MainWindow Window, ShellViewModel Shell, SeededWorkspace Seeded)
    {
        public SectionItem Crawler()
            => TestShell.SectionServiceOf(Shell).GetItems(Seeded.Mobs.Id).Single(i => i.Title == "Spore Crawler");
    }

    /// <summary>The <c>bb seed</c> sample set, on Today, with the toast held up for the test's length.</summary>
    private static Scene ShowToday()
    {
        var shell = TestShell.Create(tasks: new InMemoryTaskRepository());
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        shell.Calendar.UndoToastTime = UndoToastTimes.Held;
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Calendar);
        shell.Calendar.ViewKind = CalendarViewKind.Today;
        shell.Calendar.Reload();
        Render(window);
        return new Scene(window, shell, seeded);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
    }

    private static void CompleteOnToday(Scene scene, string title)
    {
        var daily = scene.Shell.Calendar.Daily;
        daily.ScheduledRows.Concat(daily.UnscheduledRows).Single(r => r.Title == title).ToggleDoneCommand.Execute(null);
        Render(scene.Window);
    }

    private static IEnumerable<T> Visible<T>(Visual root) where T : Visual
        => root.GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);

    private static Border Toast(Window window)
        => window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "UndoToast");

    private static string PeerName(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    /// <summary>A real press and release over the control's centre.</summary>
    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.NotNull(centre);
        window.MouseDown(centre.Value, MouseButton.Left);
        window.MouseUp(centre.Value, MouseButton.Left);
        Render(window);
    }

    [AvaloniaFact]
    public void CompletingTheLastLinkedTask_ShowsTheOfferInUndosPlace_AndAClickTakesIt()
    {
        var scene = ShowToday();

        CompleteOnToday(scene, "Sketch the Spore Crawler");

        var toast = Toast(scene.Window);
        Assert.True(toast.IsEffectivelyVisible);
        Assert.Contains(Visible<TextBlock>(toast), block => block.Text == "Completed \"Sketch the Spore Crawler\".");
        var buttons = Visible<Button>(toast).Where(button => button.Name != "UndoToastDismiss").ToList();
        var action = Assert.Single(buttons);
        // Review M2: the label trims with an ellipsis, and its tooltip carries the whole text.
        var label = Assert.Single(Visible<TextBlock>(action));
        Assert.Equal("Mark \"Spore Crawler\" done", label.Text);
        Assert.Equal(TextTrimming.CharacterEllipsis, label.TextTrimming);
        Assert.Equal("Mark \"Spore Crawler\" done", ToolTip.GetTip(action));
        Assert.Equal("Mark \"Spore Crawler\" done", PeerName(action));
        Assert.DoesNotContain(Visible<Button>(toast), button => PeerName(button) == "Undo");
        Assert.Equal(ItemStatus.InProgress, scene.Crawler().Status);

        Click(scene.Window, action);

        Assert.Equal(ItemStatus.Done, scene.Crawler().Status);
        Assert.False(Toast(scene.Window).IsEffectivelyVisible);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void CompletingATaskWithNothingToOffer_ShowsNoToast()
    {
        var scene = ShowToday();

        CompleteOnToday(scene, "Draft the opening cutscene");

        Assert.False(Toast(scene.Window).IsEffectivelyVisible);
        scene.Window.Close();
    }

    /// <summary>After the offer, an ordinary undo toast shows Undo again and no offer.</summary>
    [AvaloniaFact]
    public void TheNextUndoToast_ShowsUndo_AndNoOffer()
    {
        var scene = ShowToday();
        CompleteOnToday(scene, "Sketch the Spore Crawler");

        var cutscene = scene.Shell.Calendar.Daily.UnscheduledRows.Single(r => r.Title == "Draft the opening cutscene");
        scene.Shell.Calendar.ScheduleTask(cutscene.TaskId!.Value, TestShell.DesignDate, new TimeOnly(18, 0));
        Render(scene.Window);

        var toast = Toast(scene.Window);
        Assert.True(toast.IsEffectivelyVisible);
        Assert.Contains(Visible<Button>(toast), button => PeerName(button) == "Undo");
        Assert.DoesNotContain(Visible<Button>(toast), button => (button.Content as string)?.StartsWith("Mark", StringComparison.Ordinal) == true);
        scene.Window.Close();
    }
}
