using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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
}
