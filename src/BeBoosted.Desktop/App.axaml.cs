using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Drive;
using BeBoosted.Application.Linked;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Platform;
using BeBoosted.Desktop.Services;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Infrastructure;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace BeBoosted.Desktop;

public partial class App : Avalonia.Application
{
    private ServiceProvider? _services;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = DefaultAppDataPaths.CreateDefault();
            if (DataRootStartup.Prepare(paths) is { } dataRootFailure)
            {
                // No data root means no log file and no database: nothing below can run.
                desktop.MainWindow = new StartupErrorWindow(dataRootFailure.Title, dataRootFailure.Detail);
                base.OnFrameworkInitializationCompleted();
                return;
            }

            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Information()
                .WriteTo.File(
                    Path.Combine(paths.LogsDirectory, "beboosted-.log"),
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: 14)
                .WriteTo.Debug()
                .CreateLogger();

            var services = new ServiceCollection();
            AddDesktopServices(services, paths);
            _services = services.BuildServiceProvider();

            desktop.Exit += (_, _) =>
            {
                _services.Dispose();
                Log.CloseAndFlush();
            };

            try
            {
                _services.GetRequiredService<MigrationRunner>().Apply(EmbeddedMigrations.Load());
            }
            catch (Exception exception)
            {
                Log.Fatal(exception, "Local database could not be opened or migrated");
                desktop.MainWindow = new StartupErrorWindow(
                    "BeBoosted could not open its local data.",
                    $"The database at {paths.DataDirectory} could not be opened or upgraded.\n\n{exception.Message}");
                base.OnFrameworkInitializationCompleted();
                return;
            }

#if DEBUG
            if (Program.SeedFolder is { } seedFolder)
            {
                try
                {
                    Seeding.WorkspaceSeed.Populate(
                        _services.GetRequiredService<ProjectService>(),
                        _services.GetRequiredService<SectionService>(),
                        _services.GetRequiredService<CalendarService>());
                    Log.Information("Seeded the sample workspaces into {Folder}", seedFolder);
                }
                catch (Exception exception)
                {
                    Log.Fatal(exception, "The sample workspaces could not be seeded into {Folder}", seedFolder);
                    desktop.MainWindow = new StartupErrorWindow(
                        "bb seed could not write the sample workspaces.",
                        $"Seeding {seedFolder} failed part-way. Run bb seed again to clear it and retry.\n\n{exception.Message}");
                    base.OnFrameworkInitializationCompleted();
                    return;
                }
            }
#endif

            try
            {
                // Ordering, the gate between the two steps, and the reason for both live
                // in ResourceLayoutStartup, where a test can reach them. What stays here
                // is reporting: the pass is cosmetic bookkeeping and must never keep the
                // app from starting, so a failure is caught and logged, not surfaced.
                var layout = _services.GetRequiredService<ResourceLayoutStartup>().Run();
                if (layout.Backfill.Claimed > 0)
                {
                    Log.Information(
                        "Backfilled folder segments for {Count} projects and Files",
                        layout.Backfill.Claimed);
                }

                foreach (var failure in layout.Backfill.Failures)
                {
                    Log.Warning(failure.Error, "Could not claim a folder segment for {Entity}", failure.Entity);
                }

                if (layout.ReconcileDeferred)
                {
                    // Deliberately global and, against a deterministic fault, indefinite:
                    // the sweep stays held back on every launch until every row is claimed.
                    // Its work is postponed rather than lost, and a rename still reconciles
                    // the project it touches, so this trades a cosmetic delay for the
                    // irreversible relocation a sweep over unclaimed rows would perform.
                    Log.Warning(
                        "{Count} projects or Files still hold no folder segment; deferring the "
                        + "resource layout reconcile, which would otherwise move their documents "
                        + "into the resources root",
                        layout.Backfill.Skipped);
                }
                else if (layout.Moved > 0)
                {
                    Log.Information("Moved {Count} stored resources into named folders", layout.Moved);
                }
            }
            catch (Exception exception)
            {
                // Layout is cosmetic: every resource still resolves through its recorded
                // path, so a failure here must never stop the app from starting.
                Log.Warning(exception, "Resource folder layout could not be reconciled");
            }

            var window = new MainWindow
            {
                DataContext = _services.GetRequiredService<ShellViewModel>(),
            };
            _services.GetRequiredService<WindowStateService>().Attach(window);
            desktop.MainWindow = window;

            // Only from here does the shell exist for a transient message to land in,
            // or a genuine "the app is running" state for a fatal dialog to interrupt.
            // The two early-return failures above never reach this line.
            FailureBackstop.AttachUi(new DesktopFailureBridge(_services));
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Forwards the backstop into the running shell: a transient message through the
    /// same <see cref="FailureNotice"/> singleton the guard already reports into, and a
    /// fatal dialog shown explicitly — never by repurposing the (already-started) main
    /// window the way the two startup failures above do. Internal, not private: nothing
    /// exercises <see cref="OnFrameworkInitializationCompleted"/> itself (it needs a real
    /// classic desktop lifetime), so this is the only seam a test has to confirm Report
    /// actually reaches the container's resolved FailureNotice — see
    /// DesktopServiceRegistrationTests.
    /// </summary>
    internal sealed class DesktopFailureBridge : FailureBackstop.INoticeSinkBridge
    {
        private readonly ServiceProvider _services;

        public DesktopFailureBridge(ServiceProvider services) => _services = services;

        public void Report(string message) => _services.GetRequiredService<FailureNotice>().Report(message);

        public void ShowFatal(string title, string detail)
        {
            // Best effort: a corrupted-state exception, or one from a thread with no
            // Avalonia dispatcher at all, may leave nothing able to show a window. Check
            // rather than throw-and-let-Fatal's-catch-swallow-it, so the common case
            // does not depend on exception handling to behave.
            if (!Dispatcher.UIThread.CheckAccess())
            {
                return;
            }

            // Show(), not ShowDialog(): Fatal() terminates right after this call
            // returns, so nothing here may wait on the user.
            new StartupErrorWindow(title, detail).Show();
        }
    }

    /// <summary>
    /// The full Desktop DI graph: infrastructure plus every Desktop-only registration.
    /// Extracted out of <see cref="OnFrameworkInitializationCompleted"/> — which nothing
    /// in the test suite calls — so a test can build the same container and check
    /// wiring that only shows up at resolution time, such as <see cref="INoticeSink"/>
    /// and <see cref="FailureNotice"/> resolving to one shared instance.
    /// </summary>
    internal static void AddDesktopServices(IServiceCollection services, IAppDataPaths paths)
    {
        services.AddLogging(builder => builder.AddSerilog());
        services.AddBeBoostedInfrastructure(paths);
        services.AddSingleton<IKeymapService, DefaultKeymapService>();
        services.AddSingleton<IFileRevealService, DefaultFileRevealService>();
        services.AddSingleton<WindowStateService>();
        services.AddSingleton<FailureNotice>();
        services.AddSingleton<INoticeSink>(sp => sp.GetRequiredService<FailureNotice>());
        services.AddSingleton<CalendarViewModel>();
        services.AddSingleton<InboxViewModel>();
        services.AddSingleton<ChatViewModel>();
        services.AddSingleton(sp => new DriveServices(
            sp.GetRequiredService<DriveConnection>(),
            sp.GetRequiredService<IDriveClient>(),
            sp.GetRequiredService<DriveSyncService>(),
            sp.GetRequiredService<FolderSyncService>()));
        services.AddSingleton<ProjectsViewModel>();
        services.AddSingleton(sp => new DeskSources(
            sp.GetRequiredService<CalendarService>(),
            sp.GetRequiredService<ITaskRepository>(),
            sp.GetRequiredService<IProjectRepository>(),
            sp.GetRequiredService<IProjectFileRepository>(),
            sp.GetRequiredService<IResourceRepository>(),
            sp.GetRequiredService<IAiProvenanceRepository>(),
            sp.GetRequiredService<ProjectService>(),
            sp.GetRequiredService<IFileRevealService>(),
            sp.GetRequiredService<SectionService>()));
        services.AddSingleton<DriveSettingsViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<ShellViewModel>();
    }
}
