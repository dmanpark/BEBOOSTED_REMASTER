using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Calendar;

namespace BeBoosted.Desktop.Tests.Ui;

public sealed class FailureBarTests
{
    private static (MainWindow Window, ShellViewModel Shell) Show()
    {
        // The third test asserts a failure does not disturb the review notice, which
        // requires the review notice to be rendering. TestShell.Create() alone seeds no
        // elapsed unresolved block, so seed some here the way FeatureScreenshotCaptureTests
        // does: one-off sessions a few days before TestShell.DesignDate with no outcome.
        //
        // Two, not one: the notice text is grammar-sensitive ("1 previous block needs an
        // outcome." vs "N previous blocks need an outcome."), and the third test's search
        // string is "need an outcome" (no "s"). That substring only occurs in the plural
        // phrasing, so a single seeded block would leave the review notice rendering a
        // string the test's own search can never match, regardless of this bar's
        // implementation. Seeding two keeps the fixed assertion text and the seed both
        // truthful.
        var clock = new FakeClock(TestShell.DesignDate);
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        foreach (var (title, daysAgo) in new[] { ("Vocab review", 3), ("Reading response", 2) })
        {
            var overdueTask = BeBoosted.Domain.Tasks.TaskItem.Create(title, clock.Now);
            tasks.Add(overdueTask);
            blocks.Add(CalendarBlock.CreateTaskSession(
                overdueTask.Id, TestShell.DesignDate.AddDays(-daysAgo), new TimeOnly(16, 0), new TimeOnly(17, 0),
                clock.Now)); // stays incomplete -> overdue -> review notice
        }

        var shell = TestShell.Create(tasks: tasks, blocks: blocks);
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        window.CaptureRenderedFrame();
        return (window, shell);
    }

    private static Control? Bar(MainWindow window)
        => window.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(c => c.Name == "FailureBar");

    [AvaloniaFact]
    public void TheBarIsAbsentUntilSomethingFails()
    {
        var (window, _) = Show();

        Assert.True(Bar(window) is null or { IsEffectivelyVisible: false });
    }

    [AvaloniaFact]
    public void AReportedFailure_RendersItsMessage()
    {
        var (window, shell) = Show();

        shell.Failures.Report("That session was already removed.");
        window.CaptureRenderedFrame();

        var bar = Bar(window);
        Assert.NotNull(bar);
        Assert.True(bar!.IsEffectivelyVisible);
        Assert.Contains(
            window.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "That session was already removed.");
    }

    /// <summary>
    /// The review notice is the calendar's persistent chrome. A transient failure must
    /// not dismiss it, hide it, or re-derive it — it is a sibling row above the whole
    /// section, not an overlay across the top of it.
    /// </summary>
    [AvaloniaFact]
    public void AFailure_DoesNotDisturbTheReviewNotice()
    {
        var (window, shell) = Show();

        static TextBlock? ReviewText(MainWindow w)
            => w.GetVisualDescendants().OfType<TextBlock>()
                .FirstOrDefault(t => t.IsEffectivelyVisible
                    && t.Text is not null
                    && t.Text.Contains("need an outcome", StringComparison.Ordinal));

        var before = ReviewText(window);
        Assert.NotNull(before);

        shell.Failures.Report("Something went wrong.");
        window.CaptureRenderedFrame();

        var during = ReviewText(window);
        Assert.NotNull(during);
        Assert.Equal(before!.Text, during!.Text);
    }

    /// <summary>
    /// A bounds-intersection check is a weak pin here: the calendar header sits above
    /// the review notice and is taller than the bar, so an overlay at the top of the
    /// section row would cover the header, miss the notice, and still read as
    /// non-intersecting. Displacement catches any overlay placement regardless of
    /// relative heights, because a true sibling row is the only shape that always
    /// pushes the section down by exactly the bar's own height.
    /// </summary>
    [AvaloniaFact]
    public void AFailure_DisplacesTheSectionRatherThanOverlappingIt()
    {
        var (window, shell) = Show();

        var host = window.GetVisualDescendants().OfType<ContentControl>()
            .First(c => c.Content == shell.CurrentSection);
        var before = host.TranslatePoint(default, window)!.Value.Y;

        shell.Failures.Report("Something went wrong.");
        window.CaptureRenderedFrame();

        var bar = Bar(window)!;
        var barRect = new Rect(bar.TranslatePoint(default, window)!.Value, bar.Bounds.Size);
        var after = host.TranslatePoint(default, window)!.Value.Y;

        Assert.True(barRect.Height > 0);
        Assert.Equal(before + barRect.Height, after, 1);
        Assert.True(barRect.Bottom <= after);
    }

    [AvaloniaFact]
    public void NavigatingAway_ClearsTheFailure()
    {
        var (window, shell) = Show();

        shell.Failures.Report("Something went wrong.");
        window.CaptureRenderedFrame();
        Assert.True(shell.Failures.HasMessage);

        shell.NavigateCommand.Execute(AppSection.Projects);
        window.CaptureRenderedFrame();

        Assert.False(shell.Failures.HasMessage);
        Assert.True(Bar(window) is null or { IsEffectivelyVisible: false });
    }

    /// <summary>
    /// A transient bar that never clears is not transient — but a one-shot timer keyed
    /// to the first report is the wrong shape, because an identical repeated
    /// <c>Report()</c> moves <see cref="FailureNotice"/>'s internal deadline forward
    /// without raising <c>PropertyChanged</c>. A one-shot timer would fire once, find
    /// the notice not yet expired, and never be asked again — leaving the message on
    /// screen forever. The fix is a timer that runs for as long as a message is
    /// showing (started when one appears, stopped only when it is gone) rather than
    /// one bound to a single report's deadline; this asserts exactly that lifecycle,
    /// with no real waiting required.
    /// </summary>
    [AvaloniaFact]
    public void TheFadeTimer_RunsOnlyWhileAMessageIsShowing()
    {
        var (window, shell) = Show();

        Assert.False(window.IsFailureBarTimerRunning);

        shell.Failures.Report("Something went wrong.");
        window.CaptureRenderedFrame();
        Assert.True(window.IsFailureBarTimerRunning);

        shell.Failures.Clear();
        window.CaptureRenderedFrame();
        Assert.False(window.IsFailureBarTimerRunning);
    }

    /// <summary>
    /// The wiring side of expiry: something must actually call
    /// <see cref="FailureNotice.Tick"/> while a message is showing and the bar must
    /// disappear once it does. <c>Tick</c>'s own clearing logic (given enough elapsed
    /// time it clears the message, otherwise it does not) is Task 3's concern, so this
    /// drives it directly with an advanced timestamp instead of waiting out
    /// <c>DisplaySeconds</c> for real.
    /// </summary>
    [AvaloniaFact]
    public void TickingPastTheDisplayWindow_HidesTheBar()
    {
        var (window, shell) = Show();

        shell.Failures.Report("Something went wrong.");
        window.CaptureRenderedFrame();
        Assert.NotNull(Bar(window));
        Assert.True(Bar(window)!.IsEffectivelyVisible);

        shell.Failures.Tick(DateTimeOffset.Now.AddSeconds(FailureNotice.DisplaySeconds + 1));
        window.CaptureRenderedFrame();

        Assert.False(shell.Failures.HasMessage);
        Assert.True(Bar(window) is null or { IsEffectivelyVisible: false });
    }

    /// <summary>
    /// The timer shape fixed by <see cref="TheFadeTimer_RunsOnlyWhileAMessageIsShowing"/>
    /// only matters end to end if a real identical repeat actually pushes the display
    /// window out from the repeat rather than leaving it anchored to the first report.
    /// A one-shot timer restarted only when <c>Message</c>'s value actually changes
    /// would miss this, because an identical repeat raises no <c>PropertyChanged</c>
    /// (<see cref="FailureNotice.Report(string)"/>) — it would still fire, and clear
    /// the bar, at the *original* deadline. This checks a point that lies strictly
    /// between the two possible deadlines: past the first report's own window, but
    /// short of the repeat's, so only a wiring that truly re-evaluates the (moved)
    /// deadline keeps the message up there.
    /// </summary>
    [AvaloniaFact]
    public async Task AnIdenticalRepeat_ExtendsTheDisplayWindowFromTheRepeatNotTheFirstReport()
    {
        var ct = TestContext.Current.CancellationToken;

        // Polls in short slices instead of one long Task.Delay so the checkpoints below
        // land close to their computed targets (typically within ~100ms) regardless of
        // how much real wall-clock time the delays themselves end up taking on a loaded
        // machine -- the targets are computed from measured timestamps, not assumed
        // offsets, so only this residual polling slack can push a check past its target.
        async Task WaitUntil(DateTimeOffset target)
        {
            while (DateTimeOffset.Now < target)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), ct);
                Dispatcher.UIThread.RunJobs();
            }
        }

        var (window, shell) = Show();

        var firstReportAt = DateTimeOffset.Now;
        shell.Failures.Report("Something went wrong.");
        window.CaptureRenderedFrame();

        // Partway through the first report's own window (well short of DisplaySeconds).
        await WaitUntil(firstReportAt.AddSeconds(5));
        var repeatAt = DateTimeOffset.Now;
        shell.Failures.Report("Something went wrong."); // identical text: no PropertyChanged
        window.CaptureRenderedFrame();

        // Strictly between the two possible deadlines: past the first report's own
        // window (firstReportAt + 8s), short of the repeat's (repeatAt + 8s). Only a
        // wiring that truly re-evaluates the (moved) deadline keeps the message up
        // here -- one anchored to the first report alone would have cleared it already.
        var firstDeadline = firstReportAt.AddSeconds(FailureNotice.DisplaySeconds);
        var repeatDeadline = repeatAt.AddSeconds(FailureNotice.DisplaySeconds);
        var midpoint = firstDeadline + TimeSpan.FromTicks((repeatDeadline - firstDeadline).Ticks / 2);
        await WaitUntil(midpoint);
        window.CaptureRenderedFrame();
        Assert.True(shell.Failures.HasMessage);
        Assert.NotNull(Bar(window));

        // Comfortably past the repeat's own deadline. Transient still means transient
        // -- it must fade eventually, not persist forever.
        await WaitUntil(repeatDeadline.AddSeconds(2));
        window.CaptureRenderedFrame();
        Assert.False(shell.Failures.HasMessage);
        Assert.True(Bar(window) is null or { IsEffectivelyVisible: false });
    }

    /// <summary>
    /// A transient message that only shows up as a strip of pixels is invisible to
    /// anyone not looking at that strip: it needs an accessible name carrying the
    /// actual text, and a live-region setting so assistive tech announces it without
    /// the user having to go looking for it.
    /// </summary>
    [AvaloniaFact]
    public void AReportedFailure_AnnouncesItselfToAssistiveTech()
    {
        var (window, shell) = Show();

        shell.Failures.Report("That session was already removed.");
        window.CaptureRenderedFrame();

        var bar = Bar(window)!;
        Assert.Equal("That session was already removed.", AutomationProperties.GetName(bar));
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(bar));
    }
}
