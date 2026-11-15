using Avalonia;
using Avalonia.Controls;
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
/// H4c, the owner's ruling on a squeezed Week block (option A): the controls never give way, and
/// a chip shows whole or not at all. The title trims to its 48px minimum first; then the session
/// label drops, then `Needs outcome`, then `moved`. The checkbox (or the occurrence circle) and
/// the `…` button never give way and nothing covers them. Whatever a block dropped goes in its
/// tooltip, after the time and the title. Today is Tuesday, August 11, 2026, 14:10.
/// </summary>
public sealed class WeekSqueezedBlockTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;   // Tue Aug 11
    private static readonly DateOnly Thursday = Today.AddDays(2);    // Thu Aug 13

    private const string LongTitle =
        "Practice DECA role-play for the regional qualifier, then the state finals and nationals";

    /// <summary>The three window sizes of the owner's ruling.</summary>
    public static TheoryData<double, double> Sizes => new() { { 1100, 720 }, { 1280, 800 }, { 1440, 960 } };

    /// <summary>The ruling's sizes, each with a one-hour (ordinary) and a 30-minute (short) session.</summary>
    public static TheoryData<double, double, int> SizesAndLengths => new()
    {
        { 1100, 720, 60 }, { 1280, 800, 60 }, { 1440, 960, 60 },
        { 1100, 720, 30 }, { 1280, 800, 30 }, { 1440, 960, 30 },
    };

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

    /// <summary>One thing drawn on a block's line, where it is laid out in the block.</summary>
    private sealed record OnTheLine(string What, Rect Bounds, bool IsGroupItem);

    private static CalendarBlockViewModel Model(CalendarBlockView view) => (CalendarBlockViewModel)view.DataContext!;

    private static Border BlockBorder(CalendarBlockView view) => view.FindControl<Border>("BlockBorder")!;

    private static TextBlock Title(CalendarBlockView view) => view.FindControl<TextBlock>("TitleText")!;

    private static Button Overflow(CalendarBlockView view) => view.FindControl<Button>("OutcomeButton")!;

    private static Rect BoundsIn(Visual visual, Visual relativeTo)
        => new(visual.TranslatePoint(default, relativeTo)!.Value, visual.Bounds.Size);

    private static Point CentreIn(Window window, Visual visual)
        => visual.TranslatePoint(new Point(visual.Bounds.Width / 2, visual.Bounds.Height / 2), window)!.Value;

    /// <summary>What an item of the right-hand group says: its text, or `lock` for the lock icon.</summary>
    private static string Describe(Control item)
        => item is Avalonia.Controls.Shapes.Path
            ? "lock"
            : item.GetSelfAndVisualDescendants().OfType<TextBlock>().FirstOrDefault()?.Text ?? item.GetType().Name;

    /// <summary>
    /// Everything the block draws on its line, left to right as declared: the control in the first
    /// column (checkbox, occurrence circle or proposal button), the title, each item of the
    /// right-hand group that is on show, and the `…` button.
    /// </summary>
    private static List<OnTheLine> TheLine(CalendarBlockView view)
    {
        var line = new List<OnTheLine>();
        foreach (var name in new[] { "CompleteButton", "OccurrenceDoneButton", "ProposalButton" })
        {
            var control = view.FindControl<Button>(name)!;
            if (control.IsEffectivelyVisible)
            {
                line.Add(new OnTheLine(name, BoundsIn(control, view), false));
            }
        }

        var title = Title(view);
        if (title.IsEffectivelyVisible)
        {
            line.Add(new OnTheLine("the title", BoundsIn(title, view), false));
        }

        var group = view.FindControl<StackPanel>("BlockMeta")!;
        foreach (var item in group.GetVisualChildren().OfType<Control>().Where(item => item.IsEffectivelyVisible))
        {
            line.Add(new OnTheLine(Describe(item), BoundsIn(item, view), true));
        }

        var overflow = Overflow(view);
        if (overflow.IsEffectivelyVisible)
        {
            line.Add(new OnTheLine("…", BoundsIn(overflow, view), false));
        }

        return line;
    }

    private static string Report(CalendarBlockView view, IEnumerable<OnTheLine> line)
        => $"a {view.Bounds.Width}x{view.Bounds.Height} block: "
            + string.Join("; ", line.Select(item => $"{item.What} {item.Bounds.Left:0.#}–{item.Bounds.Right:0.#}"));

    /// <summary>
    /// The owner's layout test, for one block: nothing on its line overlaps anything else there; every
    /// item of the group on show is whole and inside the block, and so is every control; the title
    /// has room, and never under 48px while a chip or label shows beside it.
    /// </summary>
    private static void AssertTheLineHolds(CalendarBlockView view, string where)
    {
        var line = TheLine(view);
        var report = $"{where}, {Report(view, line)}";
        TestContext.Current.TestOutputHelper?.WriteLine(report);

        for (var i = 0; i < line.Count; i++)
        {
            for (var j = i + 1; j < line.Count; j++)
            {
                var (a, b) = (line[i], line[j]);
                Assert.True(
                    a.Bounds.Right <= b.Bounds.Left + 0.5 || b.Bounds.Right <= a.Bounds.Left + 0.5,
                    $"{a.What} and {b.What} overlap: {report}");
            }
        }

        foreach (var item in line.Where(item => item.IsGroupItem || item.What != "the title"))
        {
            Assert.True(
                item.Bounds.Left >= 0.5 && item.Bounds.Right <= view.Bounds.Width - 0.5,
                $"{item.What} is not wholly inside the block: {report}");
        }

        var title = Assert.Single(line, item => item.What == "the title");
        Assert.True(title.Bounds.Width > 0, $"the title has no room: {report}");
        if (line.Any(item => item.IsGroupItem))
        {
            Assert.True(
                title.Bounds.Width >= CalendarBlockView.MinimumSharedTitleWidth - 0.5,
                $"the title is under 48px beside a chip: {report}");
        }
    }

    // ---- The owner's layout test ----

    /// <summary>
    /// A lone session this morning that ended with no outcome, its title long: the checkbox, the
    /// title, `Needs outcome` if it fits whole, and the `…` button, none over another. Today the chip
    /// is laid out at the width it wants whatever the row has, so at 1100x720 it covers the `…`
    /// and runs past the block's edge, and at 1280x800 it covers two thirds of the `…`.
    /// </summary>
    [AvaloniaTheory]
    [MemberData(nameof(SizesAndLengths))]
    public void ALoneElapsedSession_NothingOnItsLineOverlaps(double width, double height, int minutes)
    {
        using var scene = new Scene();
        var start = new TimeOnly(9, 0);
        var session = scene.Session(LongTitle, Today, start, start.AddMinutes(minutes));
        scene.Show(width, height);
        var view = scene.View(session, Today);

        Assert.True(Model(view).NeedsOutcome && Model(view).ShowOutcomeAction, "the premise: elapsed, with no outcome");
        Assert.DoesNotContain("crowded", BlockBorder(view).Classes);
        Assert.True(view.FindControl<Button>("CompleteButton")!.IsEffectivelyVisible, "the checkbox never gives way");
        Assert.True(Overflow(view).IsEffectivelyVisible, "the `…` never gives way on a block this wide");
        AssertTheLineHolds(view, $"{width}x{height}, {minutes} minutes");
    }

    /// <summary>
    /// A moved occurrence sharing its 45 minutes with one other session, so it is half a column
    /// wide and one line: its circle, its title and `moved` if it fits whole, none over another.
    /// Today `moved` is cut by the block's edge to about `mo` at 1100x720 and `mov` at 1280x800.
    /// </summary>
    [AvaloniaTheory]
    [MemberData(nameof(Sizes))]
    public void AMovedOccurrence_InATwoWayShortOverlap_NothingOnItsLineOverlaps(double width, double height)
    {
        using var scene = new Scene();
        var series = scene.MovedOccurrence(LongTitle, Thursday, new TimeOnly(9, 0), new TimeOnly(9, 45));
        scene.Session("Research notes", Thursday, new TimeOnly(9, 0), new TimeOnly(9, 45));
        scene.Show(width, height);
        var view = scene.View(series, Thursday);

        Assert.True(Model(view).IsMoved, "the premise: a moved occurrence");
        Assert.Contains("compact", BlockBorder(view).Classes);
        Assert.DoesNotContain("crowded", BlockBorder(view).Classes);
        Assert.True(
            view.FindControl<Button>("OccurrenceDoneButton")!.IsEffectivelyVisible, "the circle never gives way");
        AssertTheLineHolds(view, $"{width}x{height}");
    }

    /// <summary>
    /// A real click at the centre of the `…` on a lone elapsed session opens the outcome menu, at
    /// every size where the `…` shows, and opens no editor. Today at 1100x720 and 1280x800 the
    /// chip lies over the button, so the click lands on the chip, falls through to the block, and
    /// opens the session editor instead.
    /// </summary>
    [AvaloniaTheory]
    [MemberData(nameof(SizesAndLengths))]
    public void AClickOnTheOverflowOfALoneElapsedSession_OpensTheOutcomeMenu(double width, double height, int minutes)
    {
        using var scene = new Scene();
        var start = new TimeOnly(9, 0);
        var session = scene.Session(LongTitle, Today, start, start.AddMinutes(minutes));
        var window = scene.Show(width, height);
        var view = scene.View(session, Today);
        var overflow = Overflow(view);
        Assert.True(overflow.IsEffectivelyVisible, "the premise: the `…` shows on a block this wide");
        var menu = Assert.IsType<Flyout>(overflow.Flyout);

        // The morning is above the grid's first view, which opens on the afternoon.
        view.BringIntoView();
        scene.Render();
        var centre = CentreIn(window, overflow);
        Assert.True(
            window.InputHitTest(centre) is Visual hit && hit.GetSelfAndVisualAncestors().Contains(view),
            "the premise: the `…` is on screen, inside its block");

        window.MouseMove(centre);
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        scene.Render();

        try
        {
            Assert.Null(scene.Shell!.Calendar.ActiveTaskEditor);
            Assert.True(menu.IsOpen, $"a click on the `…` at {width}x{height} did not open the outcome menu");
        }
        finally
        {
            menu.Hide();
            Dispatcher.UIThread.RunJobs();
        }
    }

    // ---- The tooltip carries what was dropped ----

    /// <summary>Whether a group item with this text is on show on the block.</summary>
    private static bool Shows(CalendarBlockView view, string text)
        => view.FindControl<StackPanel>("BlockMeta")!.GetVisualChildren().OfType<Control>()
            .Any(item => item.IsEffectivelyVisible && Describe(item) == text);

    /// <summary>
    /// The block's tooltip, opened and read while it is open (closing it detaches its content,
    /// and its bindings with it), then closed; null when the block has none.
    /// </summary>
    private static (string? Text, string? Font) OpenedTip(CalendarBlockView view)
    {
        var border = BlockBorder(view);
        if (ToolTip.GetTip(border) is null)
        {
            return (null, null);
        }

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

    private static string MonoFont(Window window) => ((Avalonia.Media.FontFamily)window.FindResource("FontMono")!).Name;

    /// <summary>
    /// A lone one-hour session that ended with no outcome, at 1100x720: an ordinary card, which had no
    /// tooltip. `Needs outcome` does not fit beside a 48px title, so it drops, and the tooltip carries
    /// it, after the time and the title, in the compact tooltip's mono.
    /// </summary>
    [AvaloniaFact]
    public void ADroppedNeedsOutcome_GoesInTheTooltip()
    {
        using var scene = new Scene();
        var session = scene.Session(LongTitle, Today, new TimeOnly(9, 0), new TimeOnly(10, 0));
        var window = scene.Show(1100, 720);
        var view = scene.View(session, Today);
        var model = Model(view);
        Assert.True(model.NeedsOutcome, "the premise: elapsed, with no outcome");
        Assert.DoesNotContain("compact", BlockBorder(view).Classes);

        Assert.False(Shows(view, "Needs outcome"), "Needs outcome cannot fit whole beside the title's minimum here");
        var tip = OpenedTip(view);
        Assert.Equal($"{model.TimeText} · {model.Title} · Needs outcome", tip.Text);
        Assert.Equal(MonoFont(window), tip.Font);
    }

    /// <summary>
    /// The moved occurrence in a two-way short overlap at 1100x720: `moved` drops, and the compact
    /// card's tooltip, which read the time and the title, now reads `moved` after them.
    /// </summary>
    [AvaloniaFact]
    public void ADroppedMoved_GoesInTheTooltip()
    {
        using var scene = new Scene();
        var series = scene.MovedOccurrence(LongTitle, Thursday, new TimeOnly(9, 0), new TimeOnly(9, 45));
        scene.Session("Research notes", Thursday, new TimeOnly(9, 0), new TimeOnly(9, 45));
        var window = scene.Show(1100, 720);
        var view = scene.View(series, Thursday);
        var model = Model(view);
        Assert.True(model.IsMoved, "the premise: a moved occurrence");

        Assert.False(Shows(view, "moved"), "moved cannot fit whole beside the title's minimum here");
        var tip = OpenedTip(view);
        Assert.Equal($"{model.TimeText} · {model.Title} · moved", tip.Text);
        Assert.Equal(MonoFont(window), tip.Font);
    }

    /// <summary>
    /// A re-slot proposal (40 minutes, so a short card) at 1100x720 cannot show its long session
    /// label beside a 48px title: the label drops, and the tooltip reads it after the title.
    /// </summary>
    [AvaloniaFact]
    public void ADroppedSessionLabel_GoesInTheTooltip()
    {
        using var scene = new Scene();
        var session = scene.Session("Read 1 paper", Today, new TimeOnly(12, 30), new TimeOnly(13, 30));
        var window = scene.Show(1100, 720);
        var block = scene.Shell!.Calendar.Days.SelectMany(day => day.Blocks)
            .Single(candidate => !candidate.IsProposal && candidate.Id == session.Id);
        block.RemainingMinutes = 40;
        block.RecordNeedsMoreTimeCommand.Execute(null);
        scene.Render();

        var view = window.GetVisualDescendants().OfType<CalendarBlockView>()
            .Single(candidate => candidate.DataContext is CalendarBlockViewModel { IsProposal: true });
        var model = Model(view);
        var label = model.SessionLabel ?? string.Empty;
        Assert.StartsWith("Re-slot · 40", label, StringComparison.Ordinal); // the premise: the re-slot's label

        Assert.False(Shows(view, label), "the label cannot fit beside the title's minimum here");
        var tip = OpenedTip(view);
        Assert.Equal($"{model.TimeText} · {model.Title} · {label}", tip.Text);
        Assert.Equal(MonoFont(window), tip.Font);
    }

    /// <summary>
    /// The same lone one-hour elapsed session on a window wide enough for `Needs outcome` whole beside
    /// a 48px title: nothing dropped, an ordinary card, and no tooltip, as before.
    /// </summary>
    [AvaloniaFact]
    public void ABlockThatDroppedNothing_AndIsNotCompact_HasNoTooltip()
    {
        using var scene = new Scene();
        var session = scene.Session(LongTitle, Today, new TimeOnly(9, 0), new TimeOnly(10, 0));
        scene.Show(1920, 1080);
        var view = scene.View(session, Today);
        Assert.True(Model(view).NeedsOutcome, "the premise: elapsed, with no outcome");
        Assert.DoesNotContain("compact", BlockBorder(view).Classes);

        Assert.True(Shows(view, "Needs outcome"), "Needs outcome fits whole here");
        AssertTheLineHolds(view, "1920x1080");
        Assert.Null(ToolTip.GetTip(BlockBorder(view)));
    }

    // ---- One tip control per block, whatever it drops (fix round 1, I1) ----

    /// <summary>
    /// Opens the block's tooltip as the tooltip service does on a hover (its open property), lets the
    /// window lay out and draw, reads the text while it is open, and closes it again. Anything thrown
    /// on the way is returned instead of the text.
    /// </summary>
    private static (string? Text, Exception? Error) OpenAndCloseTip(Scene scene, CalendarBlockView view)
    {
        var border = BlockBorder(view);
        string? text = null;
        var error = Record.Exception(() =>
        {
            ToolTip.SetIsOpen(border, true);
            scene.Render();
            text = (ToolTip.GetTip(border) as TextBlock)?.Text;
            ToolTip.SetIsOpen(border, false);
            scene.Render();
        });
        return (text, error);
    }

    /// <summary>
    /// The review's case (I1). A lone 45-minute moved occurrence with a long title is a short card. At
    /// 1280x800 it keeps `moved`; the same window resized to 1100x720, with no reload, drops it; and
    /// resized back, keeps it again. Its tooltip is opened and closed in each state, and reads the
    /// compact text, then that text and ` · moved`, then the compact text: nothing throws, and nothing
    /// reaches the notice bar. Avalonia keeps the last tooltip it built for a control, with that
    /// tooltip's content still parented, so a block whose tip alternated between two controls could
    /// not show the first one again.
    /// </summary>
    [AvaloniaFact]
    public void ATipThatDropsAndTakesBackAnItem_OpensEachTime()
    {
        using var scene = new Scene();
        var series = scene.MovedOccurrence(LongTitle, Thursday, new TimeOnly(9, 0), new TimeOnly(9, 45));
        var window = scene.Show(1280, 800);
        var view = scene.View(series, Thursday);
        var model = Model(view);
        var compact = $"{model.TimeText} · {model.Title}";
        var unhandled = new List<Exception>();
        void Collect(object? sender, DispatcherUnhandledExceptionEventArgs e) => unhandled.Add(e.Exception);
        Dispatcher.UIThread.UnhandledException += Collect;
        try
        {
            Assert.Contains("compact", BlockBorder(view).Classes);
            Assert.True(Shows(view, "moved"), "the premise: at 1280x800 the occurrence keeps moved");
            var first = OpenAndCloseTip(scene, view);
            Assert.True(first.Error is null, $"the first open threw: {first.Error}");
            Assert.Equal(compact, first.Text);

            window.Width = 1100;
            window.Height = 720;
            scene.Render();
            Assert.Same(view, scene.View(series, Thursday)); // the same card: a resize reloads nothing
            Assert.False(Shows(view, "moved"), "the premise: at 1100x720 the occurrence drops moved");
            var second = OpenAndCloseTip(scene, view);
            Assert.True(second.Error is null, $"the second open threw: {second.Error}");
            Assert.Equal($"{compact} · moved", second.Text);

            window.Width = 1280;
            window.Height = 800;
            scene.Render();
            Assert.Same(view, scene.View(series, Thursday));
            Assert.True(Shows(view, "moved"), "the premise: back at 1280x800 the occurrence keeps moved");
            var third = OpenAndCloseTip(scene, view);
            Assert.True(third.Error is null, $"the third open threw: {third.Error}");
            Assert.Equal(compact, third.Text);
        }
        finally
        {
            Dispatcher.UIThread.UnhandledException -= Collect;
        }

        Assert.Empty(unhandled);
        Assert.Null(scene.Shell!.Failures.Message);
    }

    // ---- A title shorter than 48px keeps only its own width (fix round 1, M1) ----

    /// <summary>
    /// A lone 45-minute moved occurrence titled "Run", at 1100x720. Its row is 84px. The title is never
    /// trimmed, so it holds back only its own width (about 22px), not the 48px minimum a long title
    /// keeps, and `moved` (49px) stays beside it: whole, inside the block, over nothing, with the
    /// title whole too. Held to a flat 48px, `moved` would drop here (48 + 49 > 84).
    /// </summary>
    [AvaloniaFact]
    public void AShortTitle_KeepsOnlyItsOwnWidth_SoMovedStaysBesideIt()
    {
        using var scene = new Scene();
        var series = scene.MovedOccurrence("Run", Thursday, new TimeOnly(9, 0), new TimeOnly(9, 45));
        scene.Show(1100, 720);
        var view = scene.View(series, Thursday);
        Assert.True(Model(view).IsMoved, "the premise: a moved occurrence");
        Assert.True(
            view.FindControl<DockPanel>("TitleRow")!.Bounds.Width < CalendarBlockView.MinimumSharedTitleWidth + 49,
            "the premise: the row is too narrow for moved beside a 48px title");

        var line = TheLine(view);
        var report = Report(view, line);
        Assert.True(Shows(view, "moved"), $"moved stays beside a short title: {report}");
        var title = Title(view);
        Assert.False(title.TextLayout.TextLines[0].HasCollapsed, $"the short title is whole: {report}");
        for (var i = 0; i < line.Count; i++)
        {
            for (var j = i + 1; j < line.Count; j++)
            {
                Assert.True(
                    line[i].Bounds.Right <= line[j].Bounds.Left + 0.5 || line[j].Bounds.Right <= line[i].Bounds.Left + 0.5,
                    $"{line[i].What} and {line[j].What} overlap: {report}");
            }
        }

        var moved = Assert.Single(line, item => item.What == "moved");
        Assert.True(
            moved.Bounds.Left >= 0.5 && moved.Bounds.Right <= view.Bounds.Width - 0.5,
            $"moved is not wholly inside the block: {report}");
    }

    // ---- The order of giving way ----

    /// <summary>The three items that give way, in that order, at their widths here (each with its 6px margin).</summary>
    private static readonly double[] Items = [60, 102, 49];

    /// <summary>
    /// The order of giving way, at row widths chosen to cross each threshold. No block can wear all
    /// three items (a session label is a proposal's, `Needs outcome` a one-off session's, `moved` a
    /// repeating occurrence's), so this is the rule itself: a session label of 60px, `Needs outcome`
    /// at 102 and `moved` at 49, beside a title whose minimum is 48. A pixel under each threshold the
    /// next item drops: the label first, `Needs outcome` next, `moved` last. Under the title's own
    /// minimum everything has dropped, and the title has what there is.
    /// </summary>
    [Theory]
    [InlineData(259, false, false, false)] // 48 + 60 + 102 + 49: everything fits
    [InlineData(258, true, false, false)]
    [InlineData(199, true, false, false)]  // 48 + 102 + 49
    [InlineData(198, true, true, false)]
    [InlineData(97, true, true, false)]    // 48 + 49
    [InlineData(96, true, true, true)]
    [InlineData(30, true, true, true)]
    public void TheOrderOfGivingWay_TheLabel_ThenNeedsOutcome_ThenMoved(
        double room, bool label, bool needsOutcome, bool moved)
    {
        var dropped = CalendarBlockView.GiveWay(room, titleMinimum: 48, keptWidth: 0, Items);

        Assert.Equal(new[] { label, needsOutcome, moved }, dropped);
    }

    /// <summary>
    /// Whatever the room, the title keeps its 48px while anything of the group shows, and putting back
    /// the last item dropped would take the title under its minimum. That is all it checks: an earlier
    /// item can drop although it would fit once a later one has gone (at 160px the label drops, and
    /// 48 + 60 + 49 would fit without `Needs outcome`), because the ruled order drops it first.
    /// </summary>
    [Fact]
    public void TheTitleKeeps48px_WhileAnythingShows_AndNothingDropsThatFits()
    {
        for (var room = 0; room <= 300; room++)
        {
            var dropped = CalendarBlockView.GiveWay(room, titleMinimum: 48, keptWidth: 0, Items);
            var shown = Items.Where((_, i) => !dropped[i]).Sum();
            if (shown > 0)
            {
                Assert.True(room - shown >= 48, $"at {room}px the title has {room - shown}px beside what shows");
            }

            var lastDropped = Array.LastIndexOf(dropped, true);
            if (lastDropped >= 0)
            {
                Assert.True(
                    room - shown - Items[lastDropped] < 48,
                    $"at {room}px item {lastDropped} dropped although it fitted beside a 48px title");
            }
        }
    }

    /// <summary>
    /// An item the block does not offer (width 0) is never counted as dropped, so it never reaches the
    /// tooltip; and what never gives way in the group (the lock, 17px with its margin) still takes its
    /// room from the title before any item does.
    /// </summary>
    [Fact]
    public void AnItemNotOffered_NeverDrops_AndTheLockKeepsItsRoom()
    {
        Assert.Equal(new[] { false, true, false }, CalendarBlockView.GiveWay(60, 48, 0, [0, 102, 0]));
        Assert.Equal(new[] { false, false, false }, CalendarBlockView.GiveWay(114, 48, 17, [0, 0, 49]));
        Assert.Equal(new[] { false, false, true }, CalendarBlockView.GiveWay(113, 48, 17, [0, 0, 49]));
    }
}
