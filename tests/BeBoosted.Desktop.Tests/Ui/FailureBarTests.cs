using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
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
        // Two, not one: the notice text is grammar-sensitive ("1 previous session needs an
        // outcome." vs "N previous sessions need an outcome."), and the third test's search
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
    /// The bar's only prior distinction from the header directly beneath it was a 1px
    /// grey rule — same cream fill as that header (and the window itself), no accent,
    /// body-weight text: it read as chrome, not a notice. The app already has an error
    /// colour (<c>BrushAccentUmber</c>: invalid session/task fields in
    /// SessionEditorView and WholeTaskEditorView); this pins the bar as a place that
    /// colour now reaches too — a background that actually differs from the surrounding
    /// cream chrome, plus the umber accent — without dictating exactly which edge
    /// carries it, so a restyle within that shape does not have to fight this test.
    /// </summary>
    [AvaloniaFact]
    public void AReportedFailure_UsesTheAppsErrorAccent_NotTheSurroundingChrome()
    {
        var (window, shell) = Show();

        shell.Failures.Report("Something went wrong.");
        window.CaptureRenderedFrame();

        var bar = (Border)Bar(window)!;
        Assert.NotEqual(Token("BrushWorkbenchCream"), Painted(bar.Background));
        Assert.Equal(Token("BrushAccentUmber"), Painted(bar.BorderBrush));
    }

    /// <summary>The colour behind a palette token, so tests name the token, not a hex.</summary>
    private static Color Token(string key)
    {
        Assert.True(
            Avalonia.Application.Current!.TryFindResource(key, ThemeVariant.Light, out var value),
            $"no such palette token: {key}");
        return Assert.IsAssignableFrom<ISolidColorBrush>(value).Color;
    }

    private static Color Painted(IBrush? brush)
        => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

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

    /// <summary>
    /// The Priority Sort is a full-screen surface with an opaque background, and both
    /// guarded sites on it (<c>PrioritySortViewModel</c>'s <c>Finish</c> and
    /// <c>BuildPlanNow</c>) report into this bar. Rendered as a later sibling of the bar
    /// it painted straight over it: <c>IsEffectivelyVisible</c> stayed true, the message
    /// was set, and the user saw nothing at all — a failed save on the last comparison
    /// gave no message, dead choose buttons, and a lost session.
    ///
    /// Presence in the tree is therefore not what this pins. Opacity plus geometry is:
    /// the sort's fill is checked to be fully opaque (so anything under it is gone), and
    /// its rectangle must not reach the bar's — the bar is a row above it, exactly as it
    /// is above every section, with the sort shifted down as a unit.
    /// </summary>
    [AvaloniaFact]
    public void AFailureDuringAPrioritySort_IsNotPaintedOverByTheSortSurface()
    {
        var (window, shell) = Show();

        shell.StartPrioritySortCommand.Execute(null);
        window.CaptureRenderedFrame();
        Assert.True(shell.IsSortActive, "the probe needs a sort actually open to mean anything");

        shell.Failures.Report("That didn't save.");
        window.CaptureRenderedFrame();

        var bar = Bar(window);
        Assert.NotNull(bar);
        Assert.True(bar!.IsEffectivelyVisible);
        var sort = window.GetVisualDescendants().OfType<PrioritySortView>().Single();
        Assert.True(sort.IsEffectivelyVisible);

        var barRect = new Rect(bar.TranslatePoint(default, window)!.Value, bar.Bounds.Size);
        var sortRect = new Rect(sort.TranslatePoint(default, window)!.Value, sort.Bounds.Size);

        Assert.True(barRect.Height > 0);
        Assert.Equal(byte.MaxValue, Painted(sort.Background).A); // opaque: it hides what it covers
        Assert.False(sortRect.Intersects(barRect));
        Assert.True(sortRect.Top >= barRect.Bottom);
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
    /// without raising <c>PropertyChanged</c>. A one-shot timer restarted only when
    /// <c>Message</c> actually changes would still fire, and clear the bar, at the
    /// *original* deadline — dismissing a still-ongoing problem too early instead of
    /// honoring the extended window. The fix is a timer that runs for as long as a
    /// message is showing (started when one appears, stopped only when it is gone)
    /// rather than one bound to a single report's deadline; this asserts exactly that
    /// lifecycle, with no real waiting required.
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
    /// The binding side of expiry: once <see cref="FailureNotice.Message"/> is cleared
    /// (here, by calling <see cref="FailureNotice.Tick"/> directly with an advanced
    /// timestamp), the bar must actually leave the visual tree. This proves only that
    /// half — that the binding reacts once <c>Tick</c> is called — not that anything
    /// in the window actually calls <c>Tick</c> on a real clock; that end-to-end claim
    /// belongs to <see cref="ABackdatedReport_ExpiresOnItsNextTick"/>. <c>Tick</c>'s own
    /// elapsed-time decision (given enough elapsed time it clears, otherwise it does
    /// not) is Task 3's concern.
    /// </summary>
    [AvaloniaFact]
    public void TickingPastTheDisplayWindow_HidesTheBar()
    {
        var (window, shell) = Show();

        shell.Failures.Report("Something went wrong.");
        window.CaptureRenderedFrame();
        Assert.True(Bar(window) is { IsEffectivelyVisible: true });

        shell.Failures.Tick(DateTimeOffset.Now.AddSeconds(FailureNotice.DisplaySeconds + 1));
        window.CaptureRenderedFrame();

        Assert.False(shell.Failures.HasMessage);
        Assert.True(Bar(window) is null or { IsEffectivelyVisible: false });
    }

    /// <summary>
    /// Proves the window's own timer handler actually fires on real elapsed time and
    /// passes a real clock into <see cref="FailureNotice.Tick"/> — something neither
    /// <see cref="TheFadeTimer_RunsOnlyWhileAMessageIsShowing"/> (reads only
    /// <c>IsEnabled</c>) nor <see cref="TickingPastTheDisplayWindow_HidesTheBar"/>
    /// (calls <c>Tick</c> itself, never the timer) can witness. Backdating
    /// <c>_shownAt</c> through the internal <see cref="FailureNotice.Report(string,
    /// DateTimeOffset)"/> overload starts the timer with the deadline already in the
    /// past, so the only irreducible real wait is one timer interval — not
    /// <c>DisplaySeconds</c>. This goes red if the handler stops calling <c>Tick</c>,
    /// red if the interval regresses toward <c>DisplaySeconds</c>, and red against the
    /// old one-shot shape (whose fixed interval would not have fired yet).
    ///
    /// The wait is a bounded poll, not a fixed sleep: one fixed 1200 ms against a 1000 ms
    /// timer is only 200 ms of slack, which is what made this fail once inside a full
    /// suite run and pass alone. Polling keeps every assertion — the loop exits on the
    /// tick, and the assertions below still have to hold when it does — while removing
    /// the race. It still goes red on a regression: nothing ticks, the poll runs out, and
    /// <c>HasMessage</c> is still true at the end.
    /// </summary>
    [AvaloniaFact]
    public async Task ABackdatedReport_ExpiresOnItsNextTick()
    {
        var (window, shell) = Show();

        shell.Failures.Report("x", DateTimeOffset.Now.AddSeconds(-20)); // starts the timer, already expired
        window.CaptureRenderedFrame();
        Assert.True(shell.Failures.HasMessage);

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (shell.Failures.HasMessage && DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
        }

        window.CaptureRenderedFrame();

        Assert.False(shell.Failures.HasMessage);
        Assert.True(Bar(window) is null or { IsEffectivelyVisible: false });
    }

    /// <summary>
    /// A periodic tick must not clear a message before its window is up — the
    /// historical bug in an earlier commit was the opposite of a stuck bar: the
    /// handler called <see cref="FailureNotice.Clear"/> unconditionally, without
    /// consulting <c>_shownAt</c>, so any tick dismissed the message regardless of
    /// how recently it was shown. This waits one real interval, well short of
    /// <see cref="FailureNotice.DisplaySeconds"/>, and asserts the message survives.
    /// </summary>
    [AvaloniaFact]
    public async Task APeriodicTick_DoesNotClearAnUnexpiredMessage()
    {
        var (window, shell) = Show();

        shell.Failures.Report("Something went wrong.");
        window.CaptureRenderedFrame();

        await Task.Delay(TimeSpan.FromMilliseconds(1200), TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();

        Assert.True(shell.Failures.HasMessage);
        Assert.True(Bar(window) is { IsEffectivelyVisible: true });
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
