using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace BeBoosted.Desktop.Tests.Support;

/// <summary>
/// The seam <see cref="HeadlessClicks"/> opens, read where Avalonia reads it: a window's own
/// platform settings, which the click count asks at every press. Inside the scope the mouse's
/// double-click time is 10 s; before and after it, the headless default of 500 ms. If an Avalonia
/// update moves the seam, the helper throws, and this test fails with it.
/// </summary>
public sealed class HeadlessClicksTests
{
    private static TimeSpan? DoubleClickTime(Window window) => window.GetPlatformSettings()?.GetDoubleTapTime(PointerType.Mouse);

    [AvaloniaFact]
    public void InsideTheScope_AWindowsDoubleClickTimeIs10Seconds_AndOutsideIt500Milliseconds()
    {
        var window = new Window { Width = 200, Height = 200 };
        window.Show();
        try
        {
            Assert.Equal(TimeSpan.FromMilliseconds(500), DoubleClickTime(window));

            using (HeadlessClicks.LongDoubleClickWindow())
            {
                Assert.Equal(TimeSpan.FromSeconds(10), DoubleClickTime(window));
            }

            Assert.Equal(TimeSpan.FromMilliseconds(500), DoubleClickTime(window));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// The re-review's M1, end to end: the click count reads the time the scope widens. Two real
    /// presses at one spot, 600 ms apart on a real clock (headless stamps each press from a
    /// stopwatch when it is sent), are two single clicks outside the scope and a double click inside
    /// it. Each pair is at its own spot, so the two pairs never join.
    /// </summary>
    [AvaloniaFact]
    public void TwoPressesAtOneSpot600MillisecondsApart_AreADoubleClickInsideTheScope_AndTwoClicksOutsideIt()
    {
        var counts = new List<int>();
        var target = new Border { Background = Brushes.Transparent };
        target.PointerPressed += (_, e) => counts.Add(e.ClickCount);
        var window = new Window { Width = 200, Height = 200, Content = target };
        window.Show();
        try
        {
            window.CaptureRenderedFrame();

            PressTwice600MillisecondsApart(window, new Point(50, 100));
            Assert.Equal([1, 1], counts);

            counts.Clear();
            using (HeadlessClicks.LongDoubleClickWindow())
            {
                PressTwice600MillisecondsApart(window, new Point(150, 100));
            }

            Assert.Equal([1, 2], counts);
        }
        finally
        {
            window.Close();
        }
    }

    private static void PressTwice600MillisecondsApart(Window window, Point point)
    {
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Thread.Sleep(TimeSpan.FromMilliseconds(600));
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }
}
