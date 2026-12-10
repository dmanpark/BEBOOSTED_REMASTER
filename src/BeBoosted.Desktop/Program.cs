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

#if DEBUG
        if (SeedFolderArgument(args) is { } seedArgument)
        {
            RunSeeded(seedArgument, args);
            return;
        }
#endif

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

#if DEBUG
    private const string SeedFlag = "--seed-workspaces";

    /// <summary>
    /// The disposable profile this launch was asked to seed (<c>bb seed &lt;folder&gt;</c>), already
    /// prepared by <see cref="Seeding.SeedFolderGuard"/>; null on every ordinary launch. App
    /// populates it once migrations have run.
    /// </summary>
    internal static string? SeedFolder { get; private set; }

    /// <summary>The folder after <c>--seed-workspaces</c>, an empty string when it is missing, or null without the flag.</summary>
    private static string? SeedFolderArgument(string[] args)
    {
        var index = Array.FindIndex(args, a => string.Equals(a, SeedFlag, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return null;
        }

        return index + 1 < args.Length ? args[index + 1].Trim() : string.Empty;
    }

    /// <summary>
    /// Prepares the seed folder, points the profile at it, and starts the app there. Every
    /// refusal is a sentence on stderr and a non-zero exit, before any window or database.
    /// The folder's single-instance claim comes first: a copy already running on it holds
    /// its database open, so it must not be cleared underneath that copy.
    /// </summary>
    private static void RunSeeded(string folder, string[] args)
    {
        if (folder.Length == 0)
        {
            Console.Error.WriteLine("Usage: bb seed <folder>");
            Environment.ExitCode = 2;
            return;
        }

        string full;
        try
        {
            full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Console.Error.WriteLine($"Won't use {folder}: it isn't a usable folder path.");
            Environment.ExitCode = 1;
            return;
        }

        using var gate = SingleInstanceGate.TryAcquire(full);
        if (gate is null)
        {
            Console.Error.WriteLine($"Won't clear {full}: BeBoosted is already running on it.");
            Environment.ExitCode = 1;
            return;
        }

        var prepared = Seeding.SeedFolderGuard.Prepare(full, ProtectedSeedPaths());
        if (prepared.Refusal is { } refusal)
        {
            Console.Error.WriteLine(refusal);
            Environment.ExitCode = 1;
            return;
        }

        Environment.SetEnvironmentVariable("BEBOOSTED_DATA_DIR", prepared.Folder);
        SeedFolder = prepared.Folder;
        Console.Out.WriteLine($"Seeding a disposable profile at {prepared.Folder}");
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// The real profile (never the override), every repository checkout this launch can see,
    /// and the home folder.
    /// </summary>
    private static Seeding.SeedFolderProtection ProtectedSeedPaths()
    {
        var repositories = new[] { AppContext.BaseDirectory, Environment.CurrentDirectory }
            .Select(Seeding.SeedFolderGuard.FindRepositoryRoot)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new Seeding.SeedFolderProtection(
            DefaultAppDataPaths.PlatformDefaultRoot(),
            repositories,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }
#endif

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
