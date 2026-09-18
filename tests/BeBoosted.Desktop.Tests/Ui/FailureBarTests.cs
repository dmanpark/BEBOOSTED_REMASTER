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
    /// A transient bar that never clears is not transient. <see cref="FailureNotice"/>
    /// exposes <c>DisplaySeconds</c> so its window can be honoured by whatever drives
    /// it; this proves the shell actually drives it, with a real timer rather than a
    /// faked clock, the same way the calendar's own undo toast does.
    /// </summary>
    [AvaloniaFact]
    public async Task AFailure_FadesAfterItsDisplayWindow()
    {
        var (window, shell) = Show();

        shell.Failures.Report("Something went wrong.");
        window.CaptureRenderedFrame();
        Assert.True(shell.Failures.HasMessage);

        await Task.Delay(
            TimeSpan.FromSeconds(FailureNotice.DisplaySeconds + 1), TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();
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
