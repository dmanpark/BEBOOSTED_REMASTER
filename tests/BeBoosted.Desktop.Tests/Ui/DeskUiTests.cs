using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Ai;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The Desk as the window renders it: how it opens from a focused row or block, where focus
/// goes, what Escape and Tab do, and that it fits the smallest window. Design date: Tuesday
/// 11 August 2026, the clock at 14:10, so a 14:00–15:30 session is under way.
/// </summary>
public sealed class DeskUiTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;
    private static readonly DateOnly Monday = Today.AddDays(-1);

    private const string Stopped = "Stopped at ch. 10; Rochester's first appearance — note the fire motif.";

    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    private sealed record Scene(
        MainWindow Window, ShellViewModel Shell, CalendarBlock Session, CalendarBlock Other, InMemoryTaskRepository Tasks);

    /// <summary>
    /// "Jane Eyre 11–20" this afternoon in Schoolwork, after Monday's session left a note; two
    /// Files, one holding the cited chapter notes; a second, unrelated session beside it.
    /// </summary>
    private static Scene Show(CalendarViewKind view, int width = 1440, int height = 960, bool openFile = false)
    {
        var clock = new FakeClock(Today);
        var now = clock.Now;
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var projects = new InMemoryProjectRepository();
        var files = new InMemoryProjectFileRepository();
        var resources = new InMemoryResourceRepository();
        var provenance = new InMemoryAiProvenanceRepository();
        projects.Files = files;
        files.Resources = resources;

        var project = Project.Create("Schoolwork", "#C2803F", now);
        projects.Add(project);
        var readingNotes = ProjectFile.Create(project.Id, "Reading notes", null, now);
        var essay = ProjectFile.Create(project.Id, "Essay prep", null, now);
        files.Add(readingNotes);
        files.Add(essay);
        var cited = Resource.CreateNote(
            readingNotes.Id, "Jane Eyre — Ch. 9–12 notes",
            "Thornfield, the fire, and the bed curtains. Bertha's laugh recurs; Jane reads it as Grace Poole.",
            now);
        resources.Add(cited);
        resources.Add(Resource.CreateLink(readingNotes.Id, "Study guide", "https://example.org/jane-eyre", now.AddMinutes(1)));
        resources.Add(Resource.CreateNote(essay.Id, "Thesis ideas", "Fire as passion and as danger.", now));
        var record = AiProvenance.Create(AiOperationKind.TaskExtraction, [cited.Id], now);
        provenance.Add(record);

        var task = TaskItem.Create(
            "Read Jane Eyre 1–20", now, estimatedDuration: TimeSpan.FromMinutes(180),
            projectId: project.Id, provenanceId: record.Id);
        tasks.Add(task);
        var monday = CalendarBlock.CreateTaskSession(
            task.Id, Monday, new TimeOnly(9, 0), new TimeOnly(10, 30), now, title: "Jane Eyre 1–10");
        var session = CalendarBlock.CreateTaskSession(
            task.Id, Today, new TimeOnly(14, 0), new TimeOnly(15, 30), now, title: "Jane Eyre 11–20");
        blocks.Add(monday);
        blocks.Add(session);
        var otherTask = TaskItem.Create("Stats problem set", now, estimatedDuration: TimeSpan.FromMinutes(60));
        tasks.Add(otherTask);
        var other = CalendarBlock.CreateTaskSession(
            otherTask.Id, Today, new TimeOnly(16, 0), new TimeOnly(17, 0), now);
        blocks.Add(other);

        var shell = TestShell.Create(
            tasks: tasks, blocks: blocks, projects: projects, files: files, resources: resources,
            provenance: provenance);
        shell.Calendar.ViewKind = view;
        shell.Calendar.RecordOutcome(monday.Id, BlockOutcome.Done, null, Stopped);
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        Render(window);
        if (openFile)
        {
            shell.OpenDesk(session.Id, Today);
            var desk = shell.ActiveDesk!;
            desk.OpenCitedCommand.Execute(desk.Cited.Single());
            Render(window);
        }

        return new Scene(window, shell, session, other, tasks);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    private static IInputElement? Focused(Window window) => window.FocusManager?.GetFocusedElement();

    private static Border RowView(Window window, CalendarBlock session)
        => window.GetVisualDescendants().OfType<Border>()
            .Single(border => border.Classes.Contains("dailyRow") && border.IsEffectivelyVisible
                && border.DataContext is DailyRowViewModel row && row.BlockId == session.Id);

    private static CalendarBlockView BlockView(Window window, CalendarBlock session)
        => window.GetVisualDescendants().OfType<CalendarBlockView>()
            .Single(view => view.DataContext is CalendarBlockViewModel { IsProposal: false } block
                && block.Id == session.Id);

    private static DeskView DeskView(Window window)
        => window.GetVisualDescendants().OfType<DeskView>().Single();

    private static void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        var physical = key switch
        {
            Key.D => PhysicalKey.D,
            Key.Tab => PhysicalKey.Tab,
            Key.Escape => PhysicalKey.Escape,
            _ => PhysicalKey.None,
        };
        window.KeyPress(key, modifiers, physical, key == Key.D ? "d" : null);
        Render(window);
    }

    private static bool IsInside(Visual ancestor, IInputElement? element)
        => element is Visual visual && (ReferenceEquals(visual, ancestor) || ancestor.IsVisualAncestorOf(visual));

    // ---- Opening ----

    [AvaloniaFact]
    public void ATaskLinkedToAnItem_ShowsItsAttachedCardsFirstInMaterials_KindInMono_AboveTheCitedRow()
    {
        var scene = Show(CalendarViewKind.Today);
        var sections = TestShell.SectionServiceOf(scene.Shell);
        var projects = TestShell.ProjectServiceOf(scene.Shell);
        var task = scene.Tasks.GetById(scene.Session.TaskId!.Value)!;
        var projectId = task.ProjectId!.Value;
        var essay = projects.GetFiles(projectId).Single(f => f.Title == "Essay prep");
        var thesis = projects.GetResources(essay.Id).Single();
        var tracker = sections.CreateSection(projectId, BeBoosted.Domain.Projects.Sections.SectionKind.Tracker, "Chapters", null);
        var item = sections.CreateItem(tracker.Id, "Chapters 11 to 20");
        sections.AttachCard(item.Id, thesis.Id);
        task.LinkItem(item.Id, task.ModifiedAt);
        scene.Tasks.Update(task);

        scene.Shell.OpenDesk(scene.Session.Id, Today);
        Render(scene.Window);

        var desk = DeskView(scene.Window);
        var attached = Assert.Single(
            desk.GetVisualDescendants().OfType<ItemsControl>(), c => c.Name == "DeskAttachedCards");
        Assert.True(attached.IsEffectivelyVisible);
        var row = Assert.Single(
            attached.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "Open Thesis ideas");
        var texts = row.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).ToList();
        Assert.Equal(["NOTE", "Thesis ideas"], texts.Select(t => t.Text));
        Assert.Contains("IBM Plex Mono", texts[0].FontFamily.ToString(), StringComparison.Ordinal);
        Assert.True(texts[0].FontSize >= 11);
        var cited = Assert.Single(
            desk.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Jane Eyre — Ch. 9–12 notes");
        Assert.True(
            row.TranslatePoint(default, scene.Window)!.Value.Y < cited.TranslatePoint(default, scene.Window)!.Value.Y);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void D_OnAFocusedTodaySessionRow_OpensItsDesk_WithFocusOnTheBottomBarsCheckbox()
    {
        var scene = Show(CalendarViewKind.Today);
        var row = RowView(scene.Window, scene.Session);
        row.Focus();
        Render(scene.Window);

        Press(scene.Window, Key.D);

        Assert.Equal(scene.Session.Id, scene.Shell.ActiveDesk?.BlockId);
        var desk = DeskView(scene.Window);
        Assert.True(desk.IsEffectivelyVisible);
        Assert.Equal("Desk — Jane Eyre 11–20", AutomationProperties.GetName(desk));
        Assert.Equal("DeskDoneButton", (Focused(scene.Window) as Control)?.Name);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void D_OnAFocusedWeekBlock_OpensItsDesk()
    {
        var scene = Show(CalendarViewKind.Week);
        BlockView(scene.Window, scene.Session).Focus();
        Render(scene.Window);

        Press(scene.Window, Key.D);

        Assert.Equal(scene.Session.Id, scene.Shell.ActiveDesk?.BlockId);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void D_DoesNothingWhileATextBoxHasFocus_OrWithAModifier_OrOnAControlInsideTheRow()
    {
        var scene = Show(CalendarViewKind.Today);
        var composer = scene.Window.GetVisualDescendants().OfType<TextBox>().First(box => box.IsEffectivelyVisible);
        composer.Focus();
        Render(scene.Window);

        Press(scene.Window, Key.D);
        Assert.Null(scene.Shell.ActiveDesk);

        var row = RowView(scene.Window, scene.Session);
        row.Focus();
        Render(scene.Window);
        Press(scene.Window, Key.D, RawInputModifiers.Control);
        Assert.Null(scene.Shell.ActiveDesk);

        var checkbox = row.GetVisualDescendants().OfType<Button>().First(button => button.IsEffectivelyVisible);
        checkbox.Focus();
        Render(scene.Window);
        Press(scene.Window, Key.D);
        Assert.Null(scene.Shell.ActiveDesk);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheRowsQuietAction_AndTheBlocksFlyoutItem_AreNamedForTheSession_AndOpenTheDesk()
    {
        var today = Show(CalendarViewKind.Today);
        var action = RowView(today.Window, today.Session).GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == "Open desk for Jane Eyre 11–20");
        action.Command!.Execute(null);
        Render(today.Window);
        Assert.Equal(today.Session.Id, today.Shell.ActiveDesk?.BlockId);
        today.Window.Close();

        var week = Show(CalendarViewKind.Week);
        var block = BlockView(week.Window, week.Session);
        var flyout = Assert.IsAssignableFrom<Avalonia.Controls.Primitives.FlyoutBase>(
            block.FindControl<Border>("BlockBorder")!.ContextFlyout);
        flyout.ShowAt(block);
        Render(week.Window);
        var item = week.Window.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == "Open desk for Jane Eyre 11–20");
        item.Command!.Execute(null);
        flyout.Hide();
        Render(week.Window);
        Assert.Equal(week.Session.Id, week.Shell.ActiveDesk?.BlockId);
        week.Window.Close();
    }

    // ---- Closing and focus ----

    [AvaloniaFact]
    public void Escape_ClosesTheDesk_AndGivesFocusBackToTheRowThatOpenedIt()
    {
        var scene = Show(CalendarViewKind.Today);
        RowView(scene.Window, scene.Session).Focus();
        Render(scene.Window);
        Press(scene.Window, Key.D);

        Press(scene.Window, Key.Escape);

        Assert.Null(scene.Shell.ActiveDesk);
        Assert.Same(RowView(scene.Window, scene.Session), Focused(scene.Window));
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ClosingAfterTheOpeningRowHasGone_DoesNotThrow_AndLeavesFocusOnALiveElement()
    {
        var scene = Show(CalendarViewKind.Today);
        RowView(scene.Window, scene.Session).Focus();
        Render(scene.Window);
        Press(scene.Window, Key.D);
        scene.Shell.ActiveDesk!.ToggleDoneCommand.Execute(null); // the row moves to the collapsed Completed list
        Render(scene.Window);

        Press(scene.Window, Key.Escape);

        Assert.Null(scene.Shell.ActiveDesk);
        var focused = Assert.IsAssignableFrom<Control>(Focused(scene.Window));
        Assert.True(focused.IsEffectivelyVisible && focused.IsAttachedToVisualTree());
        Assert.True(
            focused.FindAncestorOfType<CalendarView>(includeSelf: true) is not null,
            $"focus should land in the list, but was {focused.Name ?? focused.GetType().Name}");
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void AnEditorOpenOverTheDesk_IsDrawnAboveIt_AndEscapeClosesItFirst()
    {
        var scene = Show(CalendarViewKind.Today);
        scene.Shell.OpenDesk(scene.Session.Id, Today);
        Render(scene.Window);
        scene.Shell.Calendar.OpenTaskEditorForBlock(scene.Session.Id, Today);
        Render(scene.Window);

        var scrim = scene.Window.FindControl<Border>("TaskModalScrim")!;
        var deskHost = DeskView(scene.Window).GetVisualParent()!;
        var siblings = scrim.GetVisualParent()!.GetVisualChildren().ToList();
        Assert.True(siblings.IndexOf(scrim) > siblings.IndexOf(deskHost), "the editor must sit above the Desk");

        Press(scene.Window, Key.Escape);
        Assert.Null(scene.Shell.Calendar.ActiveTaskEditor);
        Assert.NotNull(scene.Shell.ActiveDesk);

        Press(scene.Window, Key.Escape);
        Assert.Null(scene.Shell.ActiveDesk);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void Tab_AndShiftTab_WrapWithinTheDesk()
    {
        var scene = Show(CalendarViewKind.Today, openFile: true);
        Render(scene.Window);
        var desk = DeskView(scene.Window);
        Assert.True(IsInside(desk, Focused(scene.Window)), "opening moves focus into the Desk");

        for (var i = 0; i < 30; i++)
        {
            Press(scene.Window, Key.Tab);
            Assert.True(
                IsInside(desk, Focused(scene.Window)),
                $"Tab {i} left the Desk for {(Focused(scene.Window) as Control)?.Name ?? Focused(scene.Window)?.GetType().Name}");
        }

        for (var i = 0; i < 30; i++)
        {
            Press(scene.Window, Key.Tab, RawInputModifiers.Shift);
            Assert.True(
                IsInside(desk, Focused(scene.Window)),
                $"Shift+Tab {i} left the Desk for {(Focused(scene.Window) as Control)?.Name ?? Focused(scene.Window)?.GetType().Name}");
        }

        scene.Window.Close();
    }

    // ---- Fix round 1: what the Desk shows of a refusal, and where focus goes ----

    [AvaloniaFact]
    public void ARefusedRecordOnTheDesk_ShowsTheCalendarsNoticeOnTheDesk_UntilTheToastExpires()
    {
        var scene = Show(CalendarViewKind.Today);
        scene.Shell.OpenDesk(scene.Session.Id, Today);
        Render(scene.Window);
        var desk = scene.Shell.ActiveDesk!;
        scene.Tasks.Delete(scene.Session.TaskId!.Value); // gone behind the Desk's back

        desk.ToggleDoneCommand.Execute(null);
        Render(scene.Window);

        var notice = DeskView(scene.Window).GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Name == "DeskCalendarNotice");
        Assert.True(notice.IsEffectivelyVisible, "the refusal must be visible on the Desk");
        Assert.Equal("That session's task no longer exists.", notice.Text);

        scene.Shell.Calendar.ExpireUndoToast(); // the calendar's 10-second window ends
        Render(scene.Window);

        Assert.False(notice.IsEffectivelyVisible);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ClickingTheInboxRailButton_WithTheDeskOpen_ClosesTheDesk()
    {
        var scene = Show(CalendarViewKind.Today);
        scene.Shell.OpenDesk(scene.Session.Id, Today);
        Render(scene.Window);
        var toggle = scene.Window.FindControl<Control>("InboxRailToggle")!;
        var centre = toggle.TranslatePoint(new Point(toggle.Bounds.Width / 2, toggle.Bounds.Height / 2), scene.Window)!.Value;

        scene.Window.MouseDown(centre, MouseButton.Left);
        scene.Window.MouseUp(centre, MouseButton.Left);
        Render(scene.Window);

        Assert.False(scene.Shell.IsDeskActive);
        Assert.True(scene.Shell.IsInboxOpen);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void OpenInProjects_LeavesFocusOnALiveControlInProjects()
    {
        var scene = Show(CalendarViewKind.Today, openFile: true);
        var button = DeskView(scene.Window).GetVisualDescendants().OfType<Button>()
            .Single(b => b.Content as string == "Open in Projects");
        button.Focus();
        Render(scene.Window);

        button.Command!.Execute(null);
        Render(scene.Window);

        Assert.True(scene.Shell.IsProjectsActive);
        var focused = Assert.IsAssignableFrom<Control>(Focused(scene.Window));
        Assert.True(focused.IsEffectivelyVisible && focused.IsAttachedToVisualTree());
        Assert.NotNull(focused.FindAncestorOfType<ProjectsView>(includeSelf: true));
        scene.Window.Close();
    }

    /// <summary>
    /// Show in folder on the Desk is for a mirrored item with no Open only: in the File being
    /// read, the link keeps its one Open, the note has no action, and nothing shows in a folder.
    /// </summary>
    [AvaloniaFact]
    public void TheReadingColumn_ANoteAndALink_AreUnchanged_AndOfferNoShowInFolder()
    {
        var scene = Show(CalendarViewKind.Today, openFile: true);
        var desk = DeskView(scene.Window);
        var visible = desk.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();

        Assert.Equal(
            ["Jane Eyre — Ch. 9–12 notes", "Study guide"],
            scene.Shell.ActiveDesk?.OpenFile?.Resources.Select(r => r.Title));
        Assert.DoesNotContain(visible, b => b.Content is "Show in folder");
        var open = Assert.Single(visible, b => b.DataContext is DeskResourceViewModel);
        Assert.Equal("Open", open.Content);
        Assert.Equal("Open Study guide", AutomationProperties.GetName(open));
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void RecordingFromTheOutcomeFlyout_MovesFocusToTheWhereIStoppedField()
    {
        var scene = Show(CalendarViewKind.Today);
        scene.Shell.OpenDesk(scene.Session.Id, Today);
        Render(scene.Window);
        var more = DeskView(scene.Window).GetVisualDescendants().OfType<Button>()
            .Single(b => AutomationProperties.GetName(b) == "Record outcome for Jane Eyre 11–20");
        more.Focus();
        more.Flyout!.ShowAt(more);
        Render(scene.Window);
        var didntHappen = scene.Window.GetVisualDescendants().OfType<Button>()
            .Single(b => b.Content as string == "Didn't happen" && b.IsEffectivelyVisible);
        var centre = didntHappen.TranslatePoint(
            new Point(didntHappen.Bounds.Width / 2, didntHappen.Bounds.Height / 2), scene.Window)!.Value;

        scene.Window.MouseDown(centre, MouseButton.Left);
        scene.Window.MouseUp(centre, MouseButton.Left);
        Render(scene.Window);

        Assert.Equal(BlockOutcome.DidntHappen, scene.Shell.ActiveDesk?.Outcome);
        Assert.False(more.IsEffectivelyVisible);
        Assert.Equal("DeskHandoffField", (Focused(scene.Window) as Control)?.Name);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void EscapeAfterARecordOnTheDesk_FocusesTheRebuiltRowForTheSameSession()
    {
        var scene = Show(CalendarViewKind.Today);
        var original = RowView(scene.Window, scene.Session);
        var originalRow = (DailyRowViewModel)original.DataContext!;
        original.Focus();
        Render(scene.Window);
        Press(scene.Window, Key.D);
        scene.Shell.ActiveDesk!.ToggleDoneCommand.Execute(null); // the list rebuilds; the row is done
        scene.Shell.Calendar.Daily.IsCompletedExpanded = true;   // ...and still on screen, under Completed
        Render(scene.Window);

        Press(scene.Window, Key.Escape);

        var focused = Assert.IsAssignableFrom<Border>(Focused(scene.Window));
        var row = Assert.IsType<DailyRowViewModel>(focused.DataContext);
        Assert.Contains("dailyRow", focused.Classes);
        Assert.NotSame(originalRow, row);
        Assert.Equal(scene.Session.Id, row.BlockId);
        Assert.Equal(Today, row.Date);
        Assert.True(row.IsDone);
        scene.Window.Close();
    }

    // ---- Layout ----

    [AvaloniaFact]
    public void At1100x720_TheDeskFitsWithoutHorizontalScroll_ItsLeftColumnHolds380_AndTheCitedRowLeadsTheFolios()
    {
        using var culture = new EnglishCulture();
        var scene = Show(CalendarViewKind.Today, 1100, 720, openFile: true);
        var desk = DeskView(scene.Window);
        var deskRight = desk.TranslatePoint(new Point(desk.Bounds.Width, 0), scene.Window)!.Value.X;

        Assert.True(deskRight <= scene.Window.ClientSize.Width + 0.5, $"the Desk ends at {deskRight}");
        foreach (var control in desk.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible))
        {
            var right = control.TranslatePoint(new Point(control.Bounds.Width, 0), scene.Window)!.Value.X;
            Assert.True(
                right <= deskRight + 0.5,
                $"{control.GetType().Name} '{control.Name}' reaches {right}, past the Desk's {deskRight}");
        }

        foreach (var scroller in desk.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.IsEffectivelyVisible))
        {
            Assert.True(scroller.Extent.Width <= scroller.Viewport.Width + 0.5, "a Desk scroller scrolls sideways");
        }

        var left = desk.FindControl<Border>("DeskLeftColumn")!;
        Assert.True(left.Bounds.Width >= 380, $"the left column is {left.Bounds.Width}px");
        var citedChip = desk.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Text == "cited" && text.IsEffectivelyVisible);
        var firstFolio = desk.GetVisualDescendants().OfType<Button>()
            .First(button => button.Classes.Contains("folio") && button.IsEffectivelyVisible);
        Assert.True(
            citedChip.TranslatePoint(default, desk)!.Value.Y < firstFolio.TranslatePoint(default, desk)!.Value.Y,
            "the cited resource must come before the folios");
        Assert.Equal(2, desk.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("folio")));
        Assert.Contains(
            desk.GetVisualDescendants().OfType<TextBlock>(),
            text => text.IsEffectivelyVisible && text.Text == "Thornfield, the fire, and the bed curtains. "
                + "Bertha's laugh recurs; Jane reads it as Grace Poole.");
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheNowDot_SitsOnTheRuledStrip_InsideTheSession_AndTheStripNamesItsEnds()
    {
        using var culture = new EnglishCulture();
        var scene = Show(CalendarViewKind.Today);
        scene.Shell.OpenDesk(scene.Session.Id, Today);
        Render(scene.Window);
        var desk = DeskView(scene.Window);

        var dot = desk.GetVisualDescendants().OfType<Ellipse>().Single(e => e.Name == "NowDot");
        Assert.True(dot.IsEffectivelyVisible);
        var texts = desk.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text).ToList();
        Assert.Contains("2:00 PM", texts);
        Assert.Contains("3:30 PM", texts);
        Assert.Contains("2:10 PM", texts);

        scene.Shell.CloseDesk();
        scene.Shell.OpenDesk(scene.Other.Id, Today); // 16:00, still ahead of 14:10
        Render(scene.Window);
        Assert.False(DeskView(scene.Window).GetVisualDescendants().OfType<Ellipse>()
            .Single(e => e.Name == "NowDot").IsEffectivelyVisible);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheFolioStyle_StillDressesTheProjectsShelf_FromTheSharedStyles()
    {
        var scene = Show(CalendarViewKind.Today);
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        scene.Shell.Projects.OpenProject(scene.Shell.Projects.Projects.Single().Project.Id);
        Render(scene.Window);

        var folio = scene.Window.GetVisualDescendants().OfType<Button>()
            .First(button => button.Classes.Contains("folio") && button.IsEffectivelyVisible);
        Assert.True(double.IsNaN(folio.Height));
        Assert.Equal(new Thickness(0), folio.BorderThickness);
        scene.Window.Close();
    }

    // ---- Reference captures (opt-in) ----

    [AvaloniaFact]
    public void CaptureDeskReferenceScreens()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);
        using var culture = new EnglishCulture();

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800), (1100, 720) })
        {
            var scene = Show(CalendarViewKind.Today, width, height, openFile: true);
            var frame = scene.Window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(System.IO.Path.Combine(directory!, $"desk-{width}x{height}.png"), new PngBitmapEncoderOptions());
            scene.Window.Close();
        }
    }
}
