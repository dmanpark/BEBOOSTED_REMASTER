using Avalonia;
using Avalonia.Media;
using BeBoosted.Desktop.Services;
using BeBoosted.Infrastructure.Storage;

namespace BeBoosted.Desktop;

internal static class Program
{
    // Most Avalonia and third-party APIs must not be used before AppMain runs.
    // FailureBackstop.Install() is the one deliberate exception: it only subscribes to
    // Dispatcher.UIThread.UnhandledException, TaskScheduler.UnobservedTaskException and
    // AppDomain.CurrentDomain.UnhandledException, none of which need the platform to be
    // set up yet. A scratch probe against this exact Avalonia version confirmed
    // subscribing to Dispatcher.UIThread pre-setup does not throw, and that the handler
    // survives platform setup and still fires afterward — it is the same singleton
    // Dispatcher instance throughout, not one that setup replaces.
    [STAThread]
    public static void Main(string[] args)
    {
        FailureBackstop.Install();

        // Before Avalonia starts, so a refused launch never opens a window or the database.
        // CreateDefault only reads an environment variable; it touches no files.
        using var gate = SingleInstanceGate.TryAcquire(DefaultAppDataPaths.CreateDefault().DataDirectory);
        if (gate is null)
        {
            RunningInstance.BringToFront();
            return;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .With(new FontManagerOptions
            {
                DefaultFamilyName = "avares://BeBoosted/Assets/Fonts/InstrumentSans#Instrument Sans",
            })
            .LogToTrace();
}
