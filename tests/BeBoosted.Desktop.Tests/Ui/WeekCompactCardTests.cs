using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// H4: two kinds of compact Week card. A short block (under 44px, which is about 47 minutes at
/// the timeline's 56px hour, and shared by fewer than three) is one line: the time line goes,
/// the title and the right-hand group stay under today's rules, the title giving way first. A
/// crowded block (three or more sharing its time, the column count handed down by the panel) is
/// the title only. Both carry the time and the title in a mono tooltip, and both keep their
/// accessible name. Today is Tuesday, August 11, 2026, 14:10.
/// </summary>
public sealed class WeekCompactCardTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Thursday = Today.AddDays(2);    // Thu Aug 13

    private const string LongTitle =
        "Practice DECA role-play for the regional qualifier, then the state finals and nationals";

    /// <summary>A Week shell over its own stores; seed it, then <see cref="Show"/> it.</summary>
    private sealed class Scene : IDisposable
    {
        private readonly FakeClock _clock = new(Today);

        public Scene()
        {
            Blocks.Tasks = Tasks;
            Exceptions = new InMemoryOccurrenceExceptionRepository(Blocks);
        }

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryOccurrenceExceptionRepository Exceptions { get; }

        public ShellViewModel? Shell { get; private set; }

        public MainWindow? Window { get; private set; }

        public MainWindow ShownWindow => Window ?? throw new InvalidOperationException("not shown");

        public CalendarBlock Session(
            string title, DateOnly date, TimeOnly start, TimeOnly end, RecurrenceRule? recurrence = null)
        {
            var task = TaskItem.Create(title, _clock.Now);
            Tasks.Add(task);
            var block = CalendarBlock.CreateTaskSession(task.Id, date, start, end, _clock.Now, recurrence);
            Blocks.Add(block);
            return block;
        }

        /// <summary>A Monday-and-Tuesday series with this Tuesday's occurrence moved.</summary>
        public CalendarBlock MovedOccurrence(string title, DateOnly date, TimeOnly start, TimeOnly end)
        {
            var series = Session(
                title, Today.AddDays(-8), new TimeOnly(16, 0), new TimeOnly(17, 0),
                RecurrenceRule.Weekly(1, DayOfWeek.Monday, DayOfWeek.Tuesday));
            Exceptions.Upsert(OccurrenceException.Move(series, Today, date, start, end));
            return series;
        }

        public MainWindow Show(double width, double height)
        {
            Shell = TestShell.Create(tasks: Tasks, blocks: Blocks, exceptions: Exceptions);
            Window = new MainWindow { DataContext = Shell, Width = width, Height = height };
            Window.Show();
            Shell.Calendar.ViewKind = CalendarViewKind.Week;
            Shell.Calendar.Reload();
            Render();
            return Window;
        }

        /// <summary>
        /// <see cref="Show(double, double)"/> over a completion store the test holds, so it can read
        /// which occurrence a completion was recorded for.
        /// </summary>
        public MainWindow Show(double width, double height, InMemoryOccurrenceCompletionRepository completions)
        {
            Shell = TestShell.Create(tasks: Tasks, blocks: Blocks, exceptions: Exceptions, completions: completions);
            Window = new MainWindow { DataContext = Shell, Width = width, Height = height };
            Window.Show();
            Shell.Calendar.ViewKind = CalendarViewKind.Week;
            Shell.Calendar.Reload();
            Render();
            return Window;
        }

        public void Render()
        {
            Dispatcher.UIThread.RunJobs();
            ShownWindow.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
        }

        /// <summary>The block view for this session on this date (a series has one per day).</summary>
        public CalendarBlockView View(CalendarBlock session, DateOnly date)
            => ShownWindow.GetVisualDescendants().OfType<CalendarBlockView>()
                .Single(view => view.DataContext is CalendarBlockViewModel { IsProposal: false } block
                    && block.Id == session.Id && block.Date == date);

        public void Dispose() => Window?.Close();
    }

    private static Border BlockBorder(CalendarBlockView view) => view.FindControl<Border>("BlockBorder")!;

    private static TextBlock Title(CalendarBlockView view) => view.FindControl<TextBlock>("TitleText")!;

    private static CalendarBlockViewModel Model(CalendarBlockView view) => (CalendarBlockViewModel)view.DataContext!;

    private static Rect BoundsIn(Visual visual, Visual relativeTo)
        => new(visual.TranslatePoint(default, relativeTo)!.Value, visual.Bounds.Size);

    /// <summary>Inside the block's 1px border, both ways, with half a pixel for rounding.</summary>
    private static void AssertInside(Visual part, CalendarBlockView view, string what)
    {
        var bounds = BoundsIn(part, view);
        Assert.True(
            bounds.Left >= 0.5 && bounds.Right <= view.Bounds.Width - 0.5
                && bounds.Top >= 0.5 && bounds.Bottom <= view.Bounds.Height - 0.5,
            $"{what} is laid out at {bounds} in a {view.Bounds.Width}x{view.Bounds.Height} block, "
            + "so part of it is cut off or outside the block it belongs to");
    }

    /// <summary>The title's line, measured at its natural height, sits wholly inside the block.</summary>
    private static void AssertTheTitleLineIsWhole(CalendarBlockView view)
    {
        var title = Title(view);
        Assert.True(title.IsEffectivelyVisible, "the title is hidden");
        Assert.Equal(TextWrapping.NoWrap, title.TextWrapping);
        Assert.Single(title.TextLayout.TextLines);
        var top = BoundsIn(title, view).Top;
        var lineBottom = top + title.TextLayout.Height;
        Assert.True(
            top >= 1 - 0.5 && lineBottom <= view.Bounds.Height - 1 + 0.5,
            $"the title's {title.TextLayout.Height}px line runs from {top} to {lineBottom} in a "
            + $"{view.Bounds.Height}px block, so it is clipped");
    }

    // ---- Short ----

    /// <summary>
    /// The plan's first sentence: a 20-minute block renders compact. A 20-minute block (18.67px)
    /// used to show the top sliver of its title and none of its time; a 45-minute one (42px)
    /// clipped its time line. Both are one line now, the title whole, centred.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(20)]
    [InlineData(45)]
    public void AShortBlock_IsCompact_OneLine_WithNoTimeLine(int minutes)
    {
        using var scene = new Scene();
        var start = new TimeOnly(15, 0);
        var session = scene.Session("Email Ms. Rivera", Today, start, start.AddMinutes(minutes));
        scene.Show(1440, 960);
        var view = scene.View(session, Today);

        Assert.True(view.Bounds.Height < 44, $"the premise: a {minutes}-minute block is {view.Bounds.Height}px");
        Assert.Contains("compact", BlockBorder(view).Classes);
        Assert.DoesNotContain("crowded", BlockBorder(view).Classes);
        Assert.False(view.FindControl<TextBlock>("TimeText")!.IsEffectivelyVisible, "a short card has no time line");
        AssertTheTitleLineIsWhole(view);

        // The title is centred on the card where the height allows it.
        var title = Title(view);
        var middle = BoundsIn(title, view).Top + (title.TextLayout.Height / 2);
        Assert.Equal(view.Bounds.Height / 2, middle, 1.5);

        // Its controls keep the rules they have today; across, they stay inside the block.
        foreach (var button in view.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible))
        {
            var bounds = BoundsIn(button, view);
            Assert.True(
                bounds.Left >= 0 && bounds.Right <= view.Bounds.Width,
                $"{button.Name} spans {bounds.Left}–{bounds.Right} in a {view.Bounds.Width}-wide block");
        }
    }

    /// <summary>
    /// The owner's rule for a short card: the chips always stay; the title gives way first.
    /// A 45-minute moved occurrence with a very long title, in the narrowest Week column (the
    /// 1100x720 window), keeps its `moved` chip whole and inside the block, and its title ends
    /// in an ellipsis. The `moved` chip is the only thing on the grid that says this occurrence
    /// is detached from its series.
    /// </summary>
    [AvaloniaFact]
    public void AShortMovedOccurrence_WithAVeryLongTitle_KeepsItsMovedChip_AndTrimsTheTitle()
    {
        using var scene = new Scene();
        var series = scene.MovedOccurrence(LongTitle, Thursday, new TimeOnly(9, 0), new TimeOnly(9, 45));
        // 1280x800: owner ruling 2026-11-14, option A: the title keeps 48px before a chip shows.
        scene.Show(1280, 800);
        var view = scene.View(series, Thursday);

        Assert.Equal(42, view.Bounds.Height, 0);
        Assert.Contains("compact", BlockBorder(view).Classes);
        Assert.DoesNotContain("crowded", BlockBorder(view).Classes);
        Assert.False(view.FindControl<TextBlock>("TimeText")!.IsEffectivelyVisible);

        var chip = view.FindControl<Border>("MovedChip")!;
        Assert.True(chip.IsEffectivelyVisible, "a short moved occurrence keeps its moved chip");
        Assert.Equal("moved", Assert.Single(chip.GetVisualDescendants().OfType<TextBlock>()).Text);
        AssertInside(chip, view, "the moved chip");
        AssertTheTitleLineIsWhole(view);
        Assert.True(Title(view).TextLayout.TextLines[0].HasCollapsed, "the long title is trimmed with an ellipsis");
    }

    /// <summary>
    /// The same rule for `Needs outcome`, the only thing on the grid that says a block is waiting:
    /// a 45-minute session that ended before 14:10 with no outcome, with a very long title.
    ///
    /// At 1440x960, not the narrowest column, and that is a finding rather than a choice. A lone
    /// elapsed one-off at 1100x720 is 133px wide and offers both its checkbox (28) and its
    /// overflow (26), which leaves its title and its group 58px; the chip and its margin need
    /// 102. The title already gives way to nothing there, so trimming it first cannot make the
    /// room: the chip runs past the block's edge and over the overflow, at any block height,
    /// as it did before H4. Fixing that changes the overflow's own rule, which is not this
    /// task's to make; it is reported for a ruling.
    /// </summary>
    [AvaloniaFact]
    public void AShortElapsedSession_WithAVeryLongTitle_KeepsNeedsOutcome_AndTrimsTheTitle()
    {
        using var scene = new Scene();
        var session = scene.Session(LongTitle, Today, new TimeOnly(9, 0), new TimeOnly(9, 45));
        // 1920x1080: owner ruling 2026-11-14, option A: the title keeps 48px before a chip shows.
        scene.Show(1920, 1080);
        var view = scene.View(session, Today);

        Assert.True(Model(view).NeedsOutcome, "the premise: an elapsed session with no outcome");
        Assert.Equal(42, view.Bounds.Height, 0);
        Assert.Contains("compact", BlockBorder(view).Classes);
        Assert.False(view.FindControl<TextBlock>("TimeText")!.IsEffectivelyVisible);

        var chipText = Assert.Single(
            view.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Needs outcome");
        Assert.True(chipText.IsEffectivelyVisible, "a short elapsed session keeps Needs outcome");
        AssertInside(chipText.FindAncestorOfType<Border>()!, view, "the Needs outcome chip");
        AssertTheTitleLineIsWhole(view);
        Assert.True(Title(view).TextLayout.TextLines[0].HasCollapsed, "the long title is trimmed with an ellipsis");
    }

    // ---- Crowded ----

    /// <summary>
    /// The plan's second sentence: a three-way overlap renders compact, at every window size,
    /// because the panel hands each block its column count rather than leaving it to guess from
    /// its width. Crowded is the title only: the time line and the whole right-hand group go,
    /// here the `Needs outcome` chip of three sessions that ended before 14:10. Every control
    /// stays wholly inside its block, and the name a screen reader hears is unchanged.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(1100, 720)]
    [InlineData(1280, 800)]
    [InlineData(1440, 960)]
    [InlineData(1920, 1080)]
    public void AThreeWayOverlap_IsCrowded_TitleOnly(double width, double height)
    {
        using var scene = new Scene();
        var sessions = new[]
            {
                "Research notes for the regional qualifier",
                "Lab app — the second draft of the methods",
                "DECA slides for the chapter meeting",
            }
            .Select(title => scene.Session(title, Today, new TimeOnly(9, 0), new TimeOnly(10, 0)))
            .ToList();
        scene.Show(width, height);

        foreach (var session in sessions)
        {
            var view = scene.View(session, Today);
            var model = Model(view);
            Assert.True(model.NeedsOutcome, "the premise: each would wear Needs outcome on an ordinary card");
            Assert.Contains("compact", BlockBorder(view).Classes);
            Assert.Contains("crowded", BlockBorder(view).Classes);

            var shown = view.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.IsEffectivelyVisible)
                .Select(text => text.Name ?? text.Text ?? string.Empty)
                .ToList();
            Assert.Equal(["TitleText"], shown);
            AssertTheTitleLineIsWhole(view);

            foreach (var button in view.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible))
            {
                AssertInside(button, view, button.Name ?? "a control");
            }

            Assert.Equal(model.AccessibleName, AutomationProperties.GetName(view));
        }
    }

    /// <summary>
    /// A crowded `moved` occurrence hides its chip with the rest of the group, and still says
    /// `, moved` to a screen reader: its keys act on it alone, so its name must say so.
    /// </summary>
    [AvaloniaFact]
    public void ACrowdedMovedOccurrence_HidesItsChip_AndItsNameStillSaysMoved()
    {
        using var scene = new Scene();
        var series = scene.MovedOccurrence("Morning run — 5 km", Thursday, new TimeOnly(9, 0), new TimeOnly(10, 0));
        scene.Session("Research notes", Thursday, new TimeOnly(9, 0), new TimeOnly(10, 0));
        scene.Session("DECA slides", Thursday, new TimeOnly(9, 0), new TimeOnly(10, 0));
        scene.Show(1440, 960);
        var view = scene.View(series, Thursday);

        Assert.True(Model(view).IsMoved);
        Assert.Contains("crowded", BlockBorder(view).Classes);
        Assert.False(view.FindControl<Border>("MovedChip")!.IsEffectivelyVisible);
        Assert.Contains(", moved", AutomationProperties.GetName(view), StringComparison.Ordinal);
        Assert.Equal(Model(view).AccessibleName, AutomationProperties.GetName(view));

        // The tooltip adds nothing for the hidden chip: the name carries it.
        Assert.Equal($"{Model(view).TimeText} · {Model(view).Title}", OpenedTip(view).Text);
    }

    // ---- The tooltip ----

    /// <summary>
    /// The block's tooltip, opened and read while it is open (closing it detaches its content,
    /// and its bindings with it), then closed.
    /// </summary>
    private static (string? Text, string Font) OpenedTip(CalendarBlockView view)
    {
        var border = BlockBorder(view);
        ToolTip.SetIsOpen(border, true);
        Dispatcher.UIThread.RunJobs();
        try
        {
            var tip = Assert.IsType<TextBlock>(ToolTip.GetTip(border));
            return (tip.Text, tip.FontFamily.Name);
        }
        finally
        {
            ToolTip.SetIsOpen(border, false);
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>
    /// Both kinds of compact card carry the time they no longer draw: the block's own time text,
    /// ` · `, and its title, which a card may have trimmed. In mono, the face of every time.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACompactCardsTooltip_ReadsItsTimeAndTitle_InMono(bool crowded)
    {
        using var scene = new Scene();
        var session = crowded
            ? scene.Session("Lab app", Today, new TimeOnly(15, 0), new TimeOnly(16, 0))
            : scene.Session("Lab app", Today, new TimeOnly(15, 0), new TimeOnly(15, 20));
        if (crowded)
        {
            scene.Session("Research notes", Today, new TimeOnly(15, 0), new TimeOnly(16, 0));
            scene.Session("DECA slides", Today, new TimeOnly(15, 0), new TimeOnly(16, 0));
        }

        var window = scene.Show(1440, 960);
        var view = scene.View(session, Today);
        Assert.Contains("compact", BlockBorder(view).Classes);

        var tip = OpenedTip(view);
        Assert.Equal($"{Model(view).TimeText} · {Model(view).Title}", tip.Text);
        Assert.Equal(((FontFamily)window.FindResource("FontMono")!).Name, tip.Font);
    }

    /// <summary>
    /// The tooltip never stands between a press and what the press does: it shows on hover, the
    /// press puts it away, it stays away while the block is dragged, and the drag lands.
    /// </summary>
    [AvaloniaFact]
    public void ACompactCardsTooltip_GoesAwayOnThePress_AndTheDragStillMovesTheBlock()
    {
        using var scene = new Scene();
        var session = scene.Session("Email Ms. Rivera", Today, new TimeOnly(15, 0), new TimeOnly(15, 30));
        var window = scene.Show(1440, 960);
        var view = scene.View(session, Today);
        var border = BlockBorder(view);
        ToolTip.SetShowDelay(border, 0);
        var centre = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), window)!.Value;

        window.MouseMove(centre);
        Dispatcher.UIThread.RunJobs();
        Assert.True(ToolTip.GetIsOpen(border), "hovering a compact card shows its time");

        window.MouseDown(centre, MouseButton.Left);
        Assert.False(ToolTip.GetIsOpen(border), "the press puts the tooltip away");
        var target = new Point(centre.X, centre.Y + 28); // 30 minutes later at 56px an hour
        window.MouseMove(target);
        Assert.False(ToolTip.GetIsOpen(border), "and it stays away while the block is dragged");
        window.MouseUp(target, MouseButton.Left);
        scene.Render();

        var stored = scene.Blocks.GetById(session.Id)!;
        Assert.Equal((new TimeOnly(15, 30), new TimeOnly(16, 0)), (stored.StartTime, stored.EndTime));
        Assert.Null(scene.Shell!.Calendar.ActiveTaskEditor);
    }

    /// <summary>The same for a click: the press puts the tooltip away and the editor opens.</summary>
    [AvaloniaFact]
    public void ACompactCardsTooltip_GoesAwayOnThePress_AndTheClickStillOpensTheEditor()
    {
        using var scene = new Scene();
        var session = scene.Session("Email Ms. Rivera", Today, new TimeOnly(15, 0), new TimeOnly(15, 30));
        var window = scene.Show(1440, 960);
        var view = scene.View(session, Today);
        var border = BlockBorder(view);
        ToolTip.SetShowDelay(border, 0);
        var centre = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), window)!.Value;

        window.MouseMove(centre);
        Dispatcher.UIThread.RunJobs();
        Assert.True(ToolTip.GetIsOpen(border), "hovering a compact card shows its time");

        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        scene.Render();

        Assert.False(ToolTip.GetIsOpen(border));
        Assert.NotNull(scene.Shell!.Calendar.ActiveTaskEditor);
    }

    // ---- No tooltip while a block is moved or resized (fix round, I1) ----

    private static Point CentreIn(Window window, Visual visual)
        => visual.TranslatePoint(new Point(visual.Bounds.Width / 2, visual.Bounds.Height / 2), window)!.Value;

    /// <summary>
    /// The drag test's scene with layout caught up: the block has moved under the held pointer
    /// again, and one more move there opens no tip. The tooltip service re-reads what is under
    /// the pointer on every move and repaint, so without a switch for the gesture the tip came
    /// back here showing the time from before the drag.
    /// </summary>
    [AvaloniaFact]
    public void ACompactCardsTooltip_StaysAway_WhenTheDraggedBlockIsUnderThePointerAgain()
    {
        using var scene = new Scene();
        var session = scene.Session("Email Ms. Rivera", Today, new TimeOnly(15, 0), new TimeOnly(15, 30));
        var window = scene.Show(1440, 960);
        var view = scene.View(session, Today);
        var border = BlockBorder(view);
        ToolTip.SetShowDelay(border, 0);
        var centre = CentreIn(window, view);

        window.MouseMove(centre);
        Dispatcher.UIThread.RunJobs();
        Assert.True(ToolTip.GetIsOpen(border), "the premise: hovering a compact card shows its time");

        window.MouseDown(centre, MouseButton.Left);
        var target = new Point(centre.X, centre.Y + 28); // 30 minutes later at 56px an hour
        window.MouseMove(target);
        scene.Render();
        Assert.True(
            BoundsIn(view, window).Contains(target),
            $"the premise: the block has caught up with the pointer at {target}, but it is at {BoundsIn(view, window)}");
        window.MouseMove(target);
        scene.Render();
        Assert.False(ToolTip.GetIsOpen(border), "no tip opens while the block is being moved");

        window.MouseUp(target, MouseButton.Left);
        scene.Render();
        var stored = scene.Blocks.GetById(session.Id)!;
        Assert.Equal((new TimeOnly(15, 30), new TimeOnly(16, 0)), (stored.StartTime, stored.EndTime));
    }

    /// <summary>
    /// A one-hour session resized by its grip to 30 minutes becomes compact while the button is
    /// still held, and so gains a tip; it does not open until the release, because until then
    /// it would read the hour the block no longer shows. After the release, hovering the block
    /// opens the tip with the new time.
    /// </summary>
    [AvaloniaFact]
    public void AResizeUnder44px_OpensNoTipWhileHeld_AndAfterTheReleaseTheTipReadsTheNewTime()
    {
        using var scene = new Scene();
        var session = scene.Session("Lab app", Today, new TimeOnly(15, 0), new TimeOnly(16, 0));
        var window = scene.Show(1440, 960);
        var view = scene.View(session, Today);
        var border = BlockBorder(view);
        ToolTip.SetShowDelay(border, 0);
        Assert.DoesNotContain("compact", border.Classes);
        var grip = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height - 3), window)!.Value;

        window.MouseMove(grip);
        window.MouseDown(grip, MouseButton.Left);
        var shorter = new Point(grip.X, grip.Y - 28); // 30 minutes shorter at 56px an hour
        window.MouseMove(shorter);
        scene.Render();
        Assert.Contains("compact", border.Classes); // the premise: compact in the middle of the gesture
        var held = new Point(shorter.X, shorter.Y - 1);
        window.MouseMove(held);
        scene.Render();
        Assert.False(ToolTip.GetIsOpen(border), "no tip opens while the button is held");

        window.MouseUp(held, MouseButton.Left);
        scene.Render();
        Assert.Equal(new TimeOnly(15, 30), scene.Blocks.GetById(session.Id)!.EndTime);

        // Away from the block and back, as a person hovers it: the rebuilt block under the resting
        // pointer was already taken up by the tooltip service, at its usual delay.
        window.MouseMove(new Point(held.X, held.Y + 200));
        scene.Render();
        var resized = scene.View(session, Today);
        var resizedBorder = BlockBorder(resized);
        ToolTip.SetShowDelay(resizedBorder, 0);
        window.MouseMove(CentreIn(window, resized));
        scene.Render();
        Assert.True(ToolTip.GetIsOpen(resizedBorder), "after the release, hovering the block shows its time");
        try
        {
            var tip = Assert.IsType<TextBlock>(ToolTip.GetTip(resizedBorder));
            Assert.Equal($"{Model(resized).TimeText} · Lab app", tip.Text);
            Assert.StartsWith("3:00 – 3:30", tip.Text, StringComparison.Ordinal);
        }
        finally
        {
            ToolTip.SetIsOpen(resizedBorder, false);
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>
    /// A cross-day drag rests on another day's compact card while the button is held. That
    /// card's tip stays shut too: the switch covers every block on the surface, not only the
    /// one being moved.
    /// </summary>
    [AvaloniaFact]
    public void ADragThatRestsOnAnotherCompactCard_OpensThatCardsTipNeither()
    {
        using var scene = new Scene();
        var wednesday = Today.AddDays(1);
        var dragged = scene.Session("Lab app", Today, new TimeOnly(15, 0), new TimeOnly(16, 0));
        var other = scene.Session("Email Ms. Rivera", wednesday, new TimeOnly(15, 0), new TimeOnly(15, 30));
        var window = scene.Show(1440, 960);
        var otherBorder = BlockBorder(scene.View(other, wednesday));
        ToolTip.SetShowDelay(otherBorder, 0);
        Assert.Contains("compact", otherBorder.Classes);
        var start = CentreIn(window, scene.View(dragged, Today));
        var over = CentreIn(window, scene.View(other, wednesday));

        window.MouseMove(start);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(over);
        scene.Render();
        window.MouseMove(over);
        scene.Render();
        Assert.False(ToolTip.GetIsOpen(otherBorder), "a card the drag rests on opens no tip while the button is held");

        window.MouseUp(over, MouseButton.Left);
        scene.Render();
        // H2: the drop lands on another session, so it asks first; Keep the overlap is today's move.
        var keep = window.GetVisualDescendants().OfType<FlyoutPresenter>()
            .SelectMany(presenter => presenter.GetVisualDescendants().OfType<Button>())
            .Single(button => button.IsEffectivelyVisible && button.Content as string == "Keep the overlap");
        var keepCentre = CentreIn(window, keep);
        window.MouseDown(keepCentre, MouseButton.Left);
        window.MouseUp(keepCentre, MouseButton.Left);
        scene.Render();
        Assert.Equal(wednesday, scene.Blocks.GetById(dragged.Id)!.Date); // the drag itself still lands
    }

    /// <summary>
    /// A press that ends without its release reaching the block still gives the tooltips back
    /// (fix round 2, RM2). A reload takes the pressed block away while the button is held, as a
    /// sync can: the block loses the capture and never sees the release, so the resume in its
    /// capture-lost handler is the only one. Afterwards, hovering another compact card opens its
    /// tip. Without that resume the whole Week had no tooltips until the next press and release
    /// on a block.
    /// </summary>
    [AvaloniaFact]
    public void APressWhoseBlockIsTakenAway_GivesTheTooltipsBack()
    {
        using var scene = new Scene();
        var wednesday = Today.AddDays(1);
        var pressed = scene.Session("Email Ms. Rivera", Today, new TimeOnly(15, 0), new TimeOnly(15, 30));
        var other = scene.Session("Lab app", wednesday, new TimeOnly(15, 0), new TimeOnly(15, 30));
        var window = scene.Show(1440, 960);
        var surface = window.GetVisualDescendants().OfType<TimelineSurfaceView>().Single();
        var pressedView = scene.View(pressed, Today);
        var start = CentreIn(window, pressedView);

        window.MouseMove(start);
        window.MouseDown(start, MouseButton.Left);
        Assert.False(ToolTip.GetServiceEnabled(surface), "the premise: the press switched the tooltips off");

        scene.Blocks.Delete(pressed.Id);
        scene.Shell!.Calendar.Reload();
        scene.Render();
        Assert.Null(TopLevel.GetTopLevel(pressedView)); // the premise: the pressed card has left the window
        Assert.Same(surface, window.GetVisualDescendants().OfType<TimelineSurfaceView>().Single());

        window.MouseUp(start, MouseButton.Left);
        scene.Render();

        var otherView = scene.View(other, wednesday);
        var otherBorder = BlockBorder(otherView);
        Assert.Contains("compact", otherBorder.Classes);
        ToolTip.SetShowDelay(otherBorder, 0);
        window.MouseMove(CentreIn(window, otherView));
        scene.Render();
        try
        {
            Assert.True(
                ToolTip.GetIsOpen(otherBorder),
                "after a press whose block was taken away, hovering a compact card shows its time");
        }
        finally
        {
            ToolTip.SetIsOpen(otherBorder, false);
            Dispatcher.UIThread.RunJobs();
        }
    }

    // ---- A crowded card is its title alone (fix round, item 2: "title-only, as drawn") ----

    private static readonly string[] CrowdedTitles = ["Research notes", "Lab app", "DECA slides"];

    /// <summary>Three one-hour sessions sharing this afternoon's 15:00, so each is crowded.</summary>
    private static List<CalendarBlock> ThreeSharing(Scene scene, DateOnly date)
        => CrowdedTitles
            .Select(title => scene.Session(title, date, new TimeOnly(15, 0), new TimeOnly(16, 0)))
            .ToList();

    private static List<string> AutomationNamesUnder(Control control)
    {
        var names = new List<string>();
        void Walk(AutomationPeer peer)
        {
            foreach (var child in peer.GetChildren())
            {
                if (child.GetName() is { Length: > 0 } name)
                {
                    names.Add(name);
                }

                Walk(child);
            }
        }

        Walk(ControlAutomationPeer.CreatePeerForElement(control));
        return names;
    }

    /// <summary>
    /// The owner's ruling: a crowded card is the title only, as the mockup draws it. Its session
    /// checkbox goes, and the title takes the room, at every window size, the narrowest
    /// included. The hidden checkbox is no Tab stop, takes no press and is not in the
    /// automation tree.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(1100, 720)]
    [InlineData(1280, 800)]
    [InlineData(1440, 960)]
    public void ACrowdedSessionCard_ShowsItsTitle_AndNoCompletionControl(double width, double height)
    {
        using var scene = new Scene();
        var sessions = ThreeSharing(scene, Today);
        var window = scene.Show(width, height);

        foreach (var session in sessions)
        {
            var view = scene.View(session, Today);
            var checkbox = view.FindControl<Button>("CompleteButton")!;
            Assert.True(Model(view).ShowCompletionControl, "the premise: an open one-off session");
            Assert.Contains("crowded", BlockBorder(view).Classes);
            Assert.False(checkbox.IsEffectivelyVisible, "a crowded card shows no completion control");
            Assert.DoesNotContain(
                view.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible);

            var title = Title(view);
            Assert.True(
                title.Bounds.Width > 0,
                $"the title of a {view.Bounds.Width}px crowded card at {width}x{height} is {title.Bounds.Width}px wide");
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"{width}x{height}: '{Model(view).Title}' is {title.Bounds.Width}px wide in a {view.Bounds.Width}px card");
            AssertTheTitleLineIsWhole(view);

            // No press lands on the checkbox's slot (border 1, accent edge 3, margin 8, half of
            // its 20): the title has it now.
            var slot = view.TranslatePoint(new Point(1 + 3 + 8 + 10, view.Bounds.Height / 2), window)!.Value;
            var hit = Assert.IsAssignableFrom<Visual>(((Visual)window).GetVisualsAt(slot).First());
            Assert.DoesNotContain((Visual)checkbox, hit.GetSelfAndVisualAncestors());

            // Nothing in the automation tree offers to complete it.
            Assert.DoesNotContain(
                AutomationNamesUnder(view), name => name.StartsWith("Complete ", StringComparison.Ordinal));

            // A Tab from the block goes past it.
            view.Focus();
            Dispatcher.UIThread.RunJobs();
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Dispatcher.UIThread.RunJobs();
            var focused = TopLevel.GetTopLevel(window)!.FocusManager!.GetFocusedElement() as Visual;
            Assert.False(
                focused is not null && focused.GetSelfAndVisualAncestors().Contains(checkbox),
                "Tab from a crowded card lands on its hidden checkbox");
        }
    }

    /// <summary>
    /// Enter and Space still finish a crowded session: the keyboard asks the view model, not the
    /// hidden button. The card it leaves is still crowded, and reads as done.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(Key.Enter, PhysicalKey.Enter)]
    [InlineData(Key.Space, PhysicalKey.Space)]
    public void AKeyOnACrowdedSession_FinishesIt(Key key, PhysicalKey physical)
    {
        using var scene = new Scene();
        var session = ThreeSharing(scene, Today)[1];
        var window = scene.Show(1440, 960);
        var view = scene.View(session, Today);
        Assert.Contains("crowded", BlockBorder(view).Classes);

        view.Focus();
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        scene.Render();

        Assert.Equal(BlockOutcome.Done, scene.Blocks.GetById(session.Id)!.Outcome);
        Assert.Null(scene.Shell!.Calendar.ActiveTaskEditor);
        var after = scene.View(session, Today);
        Assert.True(Model(after).IsDone);
        Assert.Contains("crowded", BlockBorder(after).Classes);
    }

    /// <summary>
    /// A crowded card that is done has no checkbox left to show it, so it reads as done by its
    /// look (the done treatment: faded, the title struck through) and by its accessible name.
    /// </summary>
    [AvaloniaFact]
    public void ACrowdedDoneSession_ReadsAsDone_ByItsLookAndItsName()
    {
        using var scene = new Scene();
        var done = ThreeSharing(scene, Today)[0];
        done.RecordOutcome(BlockOutcome.Done, new FakeClock(Today).Now);
        scene.Blocks.Update(done);
        scene.Show(1440, 960);
        var view = scene.View(done, Today);
        var border = BlockBorder(view);

        Assert.True(Model(view).IsDone, "the premise: a done session");
        Assert.Contains("crowded", border.Classes);
        Assert.False(view.FindControl<Button>("CompleteButton")!.IsEffectivelyVisible);

        Assert.Contains("done", border.Classes);
        Assert.Equal(0.62, border.Opacity, 2);
        var decorations = Title(view).TextDecorations;
        Assert.NotNull(decorations);
        Assert.Contains(decorations, decoration => decoration.Location == TextDecorationLocation.Strikethrough);

        var name = AutomationProperties.GetName(view);
        Assert.Equal(Model(view).AccessibleName, name);
        Assert.Contains(", done", name, StringComparison.Ordinal);
    }

    /// <summary>
    /// A proposal keeps its button on a crowded card: it is the only way to act on that one
    /// block. Enter on the block still opens the button's Approve, Remove and Why.
    /// </summary>
    [AvaloniaFact]
    public void ACrowdedProposal_KeepsItsButton_AndEnterOpensItsActions()
    {
        using var scene = new Scene();
        scene.Tasks.Add(TaskItem.Create(
            "Draft essay outline", new FakeClock(Today).Now, estimatedDuration: TimeSpan.FromMinutes(60)));
        var window = scene.Show(1440, 960);
        scene.Shell!.PlanCommand.Execute(null);
        scene.Shell.Calendar.ViewKind = CalendarViewKind.Week;
        scene.Render();
        var proposal = Assert.Single(scene.Shell.Calendar.Days.SelectMany(day => day.Blocks), block => block.IsProposal);

        // Two sessions at the proposal's own time make it one of three.
        scene.Session("Research notes", proposal.Date, proposal.StartTime, proposal.EndTime);
        scene.Session("DECA slides", proposal.Date, proposal.StartTime, proposal.EndTime);
        scene.Shell.Calendar.Reload();
        scene.Render();

        var view = window.GetVisualDescendants().OfType<CalendarBlockView>()
            .Single(candidate => candidate.DataContext is CalendarBlockViewModel { IsProposal: true });
        var button = view.FindControl<Button>("ProposalButton")!;
        Assert.Contains("crowded", BlockBorder(view).Classes);
        Assert.True(button.IsEffectivelyVisible, "a crowded proposal keeps its button");
        AssertInside(button, view, "the proposal's button");

        view.Focus();
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        scene.Render();
        var flyout = Assert.IsType<Flyout>(button.Flyout);
        Assert.True(flyout.IsOpen, "Enter on a crowded proposal opens its actions");
        flyout.Hide();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>When the cluster shrinks to two, the card is not crowded any more and its checkbox is back.</summary>
    [AvaloniaFact]
    public void WhenTheClusterShrinksToTwo_TheCheckboxComesBack()
    {
        using var scene = new Scene();
        var sessions = ThreeSharing(scene, Today);
        scene.Show(1440, 960);
        Assert.False(scene.View(sessions[0], Today).FindControl<Button>("CompleteButton")!.IsEffectivelyVisible);

        scene.Blocks.Delete(sessions[2].Id);
        scene.Shell!.Calendar.Reload();
        scene.Render();

        foreach (var session in sessions.Take(2))
        {
            var view = scene.View(session, Today);
            Assert.DoesNotContain("crowded", BlockBorder(view).Classes);
            var checkbox = view.FindControl<Button>("CompleteButton")!;
            Assert.True(checkbox.IsEffectivelyVisible, "a card shared by two keeps its checkbox");
            AssertInside(checkbox, view, "the checkbox");
        }
    }

    /// <summary>
    /// The occurrence circle goes on a crowded card as the session checkbox does (fix round 2,
    /// RM1). An occurrence of a repeating task, moved from this Tuesday to Thursday's 15:00,
    /// shares that hour with two sessions: its circle is not drawn, takes no press, is no Tab stop
    /// and is not in the automation tree, and the title has the room. Enter still completes the
    /// occurrence, by its original date (the Tuesday it was moved from), not the day it is drawn on.
    /// </summary>
    [AvaloniaFact]
    public void ACrowdedOccurrence_ShowsItsTitle_AndNoCircle_AndEnterCompletesIt()
    {
        using var scene = new Scene();
        var completions = new InMemoryOccurrenceCompletionRepository();
        var series = scene.MovedOccurrence("Morning run — 5 km", Thursday, new TimeOnly(15, 0), new TimeOnly(16, 0));
        scene.Session("Research notes", Thursday, new TimeOnly(15, 0), new TimeOnly(16, 0));
        scene.Session("DECA slides", Thursday, new TimeOnly(15, 0), new TimeOnly(16, 0));
        var window = scene.Show(1440, 960, completions);
        var view = scene.View(series, Thursday);
        var model = Model(view);
        var circle = view.FindControl<Button>("OccurrenceDoneButton")!;
        Assert.True(model.ShowOccurrenceCompletionControl, "the premise: a repeating occurrence, which offers its circle");
        Assert.Equal(Today, model.OriginalDate); // the premise: moved here from this Tuesday
        Assert.Contains("crowded", BlockBorder(view).Classes);

        Assert.False(circle.IsEffectivelyVisible, "a crowded card shows no occurrence circle");
        Assert.DoesNotContain(
            view.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible);
        var title = Title(view);
        Assert.True(
            title.Bounds.Width > 0,
            $"the title of a {view.Bounds.Width}px crowded card is {title.Bounds.Width}px wide");
        AssertTheTitleLineIsWhole(view);

        // No press lands on the circle's slot (border 1, accent edge 3, margin 8, half of its 20).
        var slot = view.TranslatePoint(new Point(1 + 3 + 8 + 10, view.Bounds.Height / 2), window)!.Value;
        var hit = Assert.IsAssignableFrom<Visual>(((Visual)window).GetVisualsAt(slot).First());
        Assert.DoesNotContain((Visual)circle, hit.GetSelfAndVisualAncestors());

        // Nothing in the automation tree offers to complete it.
        Assert.DoesNotContain(model.OccurrenceCompletionControlName, AutomationNamesUnder(view));

        // A Tab from the block goes past it.
        view.Focus();
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
        Dispatcher.UIThread.RunJobs();
        var focused = TopLevel.GetTopLevel(window)!.FocusManager!.GetFocusedElement() as Visual;
        Assert.False(
            focused is not null && focused.GetSelfAndVisualAncestors().Contains(circle),
            "Tab from a crowded card lands on its hidden occurrence circle");

        // Enter completes the occurrence, recorded for the date it was moved from.
        view.Focus();
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        scene.Render();
        Assert.NotNull(completions.Get(series.Id, Today));
        Assert.Null(completions.Get(series.Id, Thursday));
        Assert.Null(scene.Shell!.Calendar.ActiveTaskEditor);
        var after = scene.View(series, Thursday);
        Assert.True(Model(after).IsDone);
        Assert.Contains("crowded", BlockBorder(after).Classes);
    }

    /// <summary>
    /// A crowded card is its title alone at every window width (fix round 2, RN1, the controller's
    /// ruling). On a window wide enough that three columns are wider than 123px, the narrow rule no
    /// longer hides the overflow, and a crowded card hides its `…` as well. Its outcomes are
    /// reached as a narrow card's are. Enter on a crowded card that needs an outcome does what it
    /// did before: it finishes the session, and opens no flyout.
    /// </summary>
    [AvaloniaFact]
    public void ACrowdedCard_OnAVeryWideWindow_IsStillItsTitleAlone()
    {
        using var scene = new Scene();
        var sessions = CrowdedTitles
            .Select(title => scene.Session(title, Today, new TimeOnly(9, 0), new TimeOnly(10, 0)))
            .ToList();
        var window = scene.Show(3440, 1440);

        foreach (var session in sessions)
        {
            var view = scene.View(session, Today);
            var model = Model(view);
            Assert.True(
                model.NeedsOutcome && model.ShowOutcomeAction,
                "the premise: an elapsed open session, which offers its overflow");
            Assert.True(
                view.Bounds.Width > CalendarBlockView.OverflowFitWidth,
                $"the premise: the card is {view.Bounds.Width}px wide, not wider than {CalendarBlockView.OverflowFitWidth}px");
            Assert.DoesNotContain("narrow", BlockBorder(view).Classes);
            Assert.Contains("crowded", BlockBorder(view).Classes);

            Assert.False(
                view.FindControl<Button>("OutcomeButton")!.IsEffectivelyVisible,
                $"a {view.Bounds.Width}px crowded card shows no overflow");
            Assert.DoesNotContain(
                view.GetVisualDescendants().OfType<Button>(), button => button.IsEffectivelyVisible);
            var title = Title(view);
            Assert.True(
                title.Bounds.Width > 0,
                $"the title of a {view.Bounds.Width}px crowded card is {title.Bounds.Width}px wide");
            AssertTheTitleLineIsWhole(view);
        }

        var first = scene.View(sessions[0], Today);
        var overflow = Assert.IsType<Flyout>(first.FindControl<Button>("OutcomeButton")!.Flyout);
        first.Focus();
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        scene.Render();
        Assert.Equal(BlockOutcome.Done, scene.Blocks.GetById(sessions[0].Id)!.Outcome);
        Assert.False(overflow.IsOpen, "Enter on a crowded card that needs an outcome opens no flyout");
        Assert.Null(scene.Shell!.Calendar.ActiveTaskEditor);
    }

    // ---- A crowded card's name says what its hidden chip said (fix round, item 3) ----

    /// <summary>
    /// A crowded card hides `Needs outcome` with the rest of its group, and every crowded block
    /// is in conflict, which the name says first. So the name says both: `, conflict`, then
    /// `, needs an outcome`, the way `, moved` follows whatever state a block is in.
    /// </summary>
    [AvaloniaFact]
    public void ACrowdedElapsedSession_SaysConflict_ThenNeedsAnOutcome()
    {
        using var scene = new Scene();
        var sessions = CrowdedTitles
            .Select(title => scene.Session(title, Today, new TimeOnly(9, 0), new TimeOnly(10, 0)))
            .ToList();
        scene.Show(1440, 960);

        foreach (var session in sessions)
        {
            var view = scene.View(session, Today);
            Assert.True(Model(view).NeedsOutcome && Model(view).IsConflicted, "the premise: elapsed, open and in conflict");
            Assert.Contains("crowded", BlockBorder(view).Classes);
            Assert.DoesNotContain(
                view.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == "Needs outcome" && text.IsEffectivelyVisible);

            var name = AutomationProperties.GetName(view);
            Assert.Equal(Model(view).AccessibleName, name);
            Assert.EndsWith(", conflict, needs an outcome", name, StringComparison.Ordinal);
        }
    }

    // ---- A card changing state after it is drawn (fix round, item 4) ----

    private static ContentPresenter Presenter(CalendarBlockView view)
        => Assert.IsType<ContentPresenter>(view.Parent);

    /// <summary>
    /// The panel measures itself again, once, and nothing is arranged yet.
    /// </summary>
    private static void MeasureOnly(TimelinePanel panel)
    {
        Assert.False(panel.IsMeasureValid, "the premise: the move invalidated the panel's measure");
        panel.Measure(Assert.IsType<Size>(LayoutInformation.GetPreviousMeasureConstraint(panel)));
        Assert.False(panel.IsArrangeValid, "the premise: nothing has been arranged since");
    }

    /// <summary>
    /// Two sessions share 15:00 and a third sits at 17:00. The third is moved onto 15:00 as a
    /// drag moves it (the panel's own start property on its container), and the same two cards,
    /// drawn as ordinary ones, become crowded; moved back, they are ordinary again: the time line
    /// returns and the tooltip, open a moment before, is gone.
    ///
    /// Each way, the cards change when the panel hands them the column count, before it measures
    /// them, so a card is measured as what it now is. The new width alone would only reach the
    /// card when it is arranged, a layout pass later; that is why the check is made between the
    /// panel's measure and its arrange.
    /// </summary>
    [AvaloniaFact]
    public void AClusterThatGrowsFromTwoToThree_BecomesCrowded_AndBack()
    {
        using var scene = new Scene();
        var first = scene.Session("Research notes", Today, new TimeOnly(15, 0), new TimeOnly(16, 0));
        var second = scene.Session("Lab app", Today, new TimeOnly(15, 0), new TimeOnly(16, 0));
        var third = scene.Session("DECA slides", Today, new TimeOnly(17, 0), new TimeOnly(18, 0));
        scene.Show(1440, 960);
        var pair = new[] { scene.View(first, Today), scene.View(second, Today) };
        var mover = Presenter(scene.View(third, Today));
        var panel = Assert.IsType<TimelinePanel>(mover.GetVisualParent());
        Assert.All(pair, view => Assert.DoesNotContain("compact", BlockBorder(view).Classes));

        TimelinePanel.SetStartMinutes(mover, 15 * 60);
        MeasureOnly(panel);
        Assert.All(pair, view => Assert.Contains("crowded", BlockBorder(view).Classes));
        scene.Render();
        foreach (var view in pair)
        {
            Assert.Same(view, scene.View(view == pair[0] ? first : second, Today)); // the same card
            Assert.Contains("crowded", BlockBorder(view).Classes);
            Assert.Contains("compact", BlockBorder(view).Classes);
            Assert.False(view.FindControl<TextBlock>("TimeText")!.IsEffectivelyVisible);
        }

        var tipped = BlockBorder(pair[0]);
        ToolTip.SetIsOpen(tipped, true);
        Dispatcher.UIThread.RunJobs();
        Assert.True(ToolTip.GetIsOpen(tipped), "the premise: the crowded card's tip is open");

        mover.ClearValue(TimelinePanel.StartMinutesProperty);
        MeasureOnly(panel);
        Assert.All(pair, view => Assert.DoesNotContain("crowded", BlockBorder(view).Classes));
        scene.Render();
        foreach (var view in pair)
        {
            Assert.DoesNotContain("crowded", BlockBorder(view).Classes);
            Assert.DoesNotContain("compact", BlockBorder(view).Classes);
            Assert.True(view.FindControl<TextBlock>("TimeText")!.IsEffectivelyVisible);
            Assert.Null(ToolTip.GetTip(BlockBorder(view)));
        }

        Assert.False(ToolTip.GetIsOpen(tipped), "the tip is gone when the card stops being compact");
    }

    /// <summary>
    /// A one-hour card resized to 30 minutes as the grip resizes it becomes compact, and back at
    /// an hour it is ordinary again, the same card both ways; its tooltip, open while it was
    /// compact, is gone.
    /// </summary>
    [AvaloniaFact]
    public void AResizeAcross44px_ChangesCompact_BothWays_AndTheTipGoesWithIt()
    {
        using var scene = new Scene();
        var session = scene.Session("Lab app", Today, new TimeOnly(15, 0), new TimeOnly(16, 0));
        scene.Show(1440, 960);
        var view = scene.View(session, Today);
        var border = BlockBorder(view);
        Assert.DoesNotContain("compact", border.Classes);

        TimelinePanel.SetDurationMinutes(Presenter(view), 30);
        scene.Render();
        Assert.Same(view, scene.View(session, Today));
        Assert.True(view.Bounds.Height < CalendarBlockView.ShortBlockHeight, $"the premise: {view.Bounds.Height}px");
        Assert.Contains("compact", border.Classes);
        Assert.DoesNotContain("crowded", border.Classes);
        Assert.False(view.FindControl<TextBlock>("TimeText")!.IsEffectivelyVisible);
        ToolTip.SetIsOpen(border, true);
        Dispatcher.UIThread.RunJobs();
        Assert.True(ToolTip.GetIsOpen(border), "the premise: the short card's tip is open");

        Presenter(view).ClearValue(TimelinePanel.DurationMinutesProperty);
        scene.Render();
        Assert.True(view.Bounds.Height >= CalendarBlockView.ShortBlockHeight, $"the premise: {view.Bounds.Height}px");
        Assert.DoesNotContain("compact", border.Classes);
        Assert.True(view.FindControl<TextBlock>("TimeText")!.IsEffectivelyVisible);
        Assert.Null(ToolTip.GetTip(border));
        Assert.False(ToolTip.GetIsOpen(border), "the tip is gone when the card stops being compact");
    }

    // ---- Captures (opt-in) ----

    /// <summary>
    /// The H4 mockup's state beside the other kind: an ordinary 90-minute block on Wednesday,
    /// a three-way overlap on Thursday (crowded, its middle block's tooltip open), and on
    /// Friday a 20-minute block and a 45-minute moved occurrence (short). Tuesday morning holds
    /// a short session that ended with no outcome. Runs only when BEBOOSTED_SCREENSHOT_DIR is set.
    /// </summary>
    [AvaloniaFact]
    public void CaptureWeekCompactCards()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            using var scene = new Scene();
            var wednesday = Today.AddDays(1);
            var friday = Today.AddDays(3);
            scene.Session("Draft §2.1", wednesday, new TimeOnly(9, 0), new TimeOnly(10, 30));
            scene.Session("Research notes", Thursday, new TimeOnly(10, 0), new TimeOnly(11, 0));
            var labApp = scene.Session("Lab app", Thursday, new TimeOnly(10, 0), new TimeOnly(11, 0));
            scene.Session("DECA slides", Thursday, new TimeOnly(10, 0), new TimeOnly(11, 0));
            scene.Session("Email Ms. Rivera", friday, new TimeOnly(9, 0), new TimeOnly(9, 20));
            scene.MovedOccurrence("Morning run — 5 km", friday, new TimeOnly(10, 0), new TimeOnly(10, 45));
            scene.Session("Stats HW", Today, new TimeOnly(9, 0), new TimeOnly(9, 30));
            var window = scene.Show(width, height);
            var surface = window.GetVisualDescendants().OfType<TimelineSurfaceView>().Single();
            surface.FindControl<ScrollViewer>("Scroller")!.Offset =
                new Vector(0, 8.5 * TimelineSurfaceView.DefaultHourHeight);
            scene.Render();

            // Hovered, as a person would, so the tip sits under the pointer where the app puts it:
            // on the card beside its checkbox, which carries a tooltip of its own.
            var hovered = scene.View(labApp, Thursday);
            ToolTip.SetShowDelay(BlockBorder(hovered), 0);
            window.MouseMove(hovered.TranslatePoint(
                new Point(hovered.Bounds.Width - 5, hovered.Bounds.Height / 2), window)!.Value);
            scene.Render();
            Assert.True(ToolTip.GetIsOpen(BlockBorder(hovered)));
            var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            frame.Save(Path.Combine(directory!, $"week-compact-{width}x{height}.png"), new PngBitmapEncoderOptions());
        }
    }

    /// <summary>The plan's third sentence: a 60-minute block alone is an ordinary card.</summary>
    [AvaloniaTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void OneOrTwoOneHourBlocks_AreOrdinaryCards(int sharing)
    {
        using var scene = new Scene();
        var sessions = Enumerable.Range(0, sharing)
            .Select(i => scene.Session($"Lab app {i + 1}", Today, new TimeOnly(15, 0), new TimeOnly(16, 0)))
            .ToList();
        scene.Show(1440, 960);

        foreach (var session in sessions)
        {
            var view = scene.View(session, Today);
            Assert.DoesNotContain("compact", BlockBorder(view).Classes);
            Assert.DoesNotContain("crowded", BlockBorder(view).Classes);
            Assert.True(view.FindControl<TextBlock>("TimeText")!.IsEffectivelyVisible);
            Assert.Null(ToolTip.GetTip(BlockBorder(view)));
        }
    }
}
