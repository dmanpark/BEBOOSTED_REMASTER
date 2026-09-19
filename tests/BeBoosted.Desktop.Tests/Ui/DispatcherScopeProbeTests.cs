using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// Avalonia documents Dispatcher.UnhandledException as covering delegates run through
/// Invoke/InvokeAsync. Most of this app's unguarded call sites are reached from
/// synchronous routed input handlers instead, and whether those travel the same path
/// is undocumented. This probe answers it rather than assuming.
/// </summary>
public sealed class DispatcherScopeProbeTests
{
    [AvaloniaFact]
    public void APostedDelegatesThrow_ReachesTheDispatcherHook()
    {
        Exception? seen = null;
        void Handler(object? _, DispatcherUnhandledExceptionEventArgs e)
        {
            seen = e.Exception;
            e.Handled = true;
        }

        Dispatcher.UIThread.UnhandledException += Handler;
        try
        {
            Dispatcher.UIThread.Post(() => throw new InvalidOperationException("posted"));
            Dispatcher.UIThread.RunJobs();
        }
        finally
        {
            Dispatcher.UIThread.UnhandledException -= Handler;
        }

        Assert.NotNull(seen);
        Assert.Equal("posted", seen!.Message);
    }

    [AvaloniaFact]
    public void AnInputHandlersThrow_EitherReachesTheHookOrEscapes()
    {
        var window = new Window { Width = 400, Height = 300 };
        var button = new Button { Content = "throw" };
        button.Click += (_, _) => throw new InvalidOperationException("from input");
        window.Content = button;
        window.Show();
        // A layout pass is required before the button has real bounds; without it, a
        // hardcoded point can miss the control entirely and the click never fires.
        window.CaptureRenderedFrame();
        // Button is window's direct content, so its Bounds are already window-relative.
        var buttonCenter = new Avalonia.Point(
            button.Bounds.X + button.Bounds.Width / 2, button.Bounds.Y + button.Bounds.Height / 2);

        Exception? seen = null;
        void Handler(object? _, DispatcherUnhandledExceptionEventArgs e)
        {
            seen = e.Exception;
            e.Handled = true;
        }

        Dispatcher.UIThread.UnhandledException += Handler;
        Exception? escaped = null;
        try
        {
            window.MouseDown(buttonCenter, MouseButton.Left);
            window.MouseUp(buttonCenter, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        catch (Exception error)
        {
            escaped = error;
        }
        finally
        {
            Dispatcher.UIThread.UnhandledException -= Handler;
        }

        // Whole-branch review, minor 4. This used to assert `seen is not null || escaped
        // is not null` — true whichever way the measurement came out, so nothing in the
        // suite defended the answer. The spec leans on one specific branch of it ("Result:
        // input-handler exceptions reach the dispatcher hook"), and the backstop's whole
        // continue-on-input-failure behaviour rests on that property, so it is pinned:
        // the dispatcher hook saw it, and it did not escape past the input pipeline. If
        // Avalonia ever routes these somewhere else, this goes red and the spec's claim —
        // and the backstop's — has to be rewritten rather than quietly becoming false.
        Assert.NotNull(seen);
        Assert.Null(escaped);

        // Not just "an exception arrived" — the deliberate one from the Click handler.
        Assert.Equal("from input", (seen ?? escaped)!.Message);
    }
}
