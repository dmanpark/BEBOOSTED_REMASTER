using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
        scene.Show(1100, 720);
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
        scene.Show(1440, 960);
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
