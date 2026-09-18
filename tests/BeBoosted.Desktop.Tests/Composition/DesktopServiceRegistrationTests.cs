using BeBoosted.Application.Abstractions;
using BeBoosted.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace BeBoosted.Desktop.Tests.Composition;

/// <summary>
/// The production container, validated. <see cref="INoticeSink"/> is registered as a
/// factory pointing at the same <see cref="FailureNotice"/> singleton the shell binds
/// directly — if that ever regresses to two separate registrations, a guarded view
/// model would report into an object the shell is not bound to, and nothing routes
/// through the guard yet (Task 7) to catch it any other way.
/// </summary>
public sealed class DesktopServiceRegistrationTests
{
    private sealed class TemporaryPaths : IAppDataPaths, IDisposable
    {
        public TemporaryPaths()
        {
            DataDirectory = Path.Combine(Path.GetTempPath(), $"beboosted-desktop-di-{Guid.NewGuid():N}");
            LogsDirectory = Path.Combine(DataDirectory, "logs");
            ResourcesDirectory = Path.Combine(DataDirectory, "resources");
            Directory.CreateDirectory(DataDirectory);
            Directory.CreateDirectory(LogsDirectory);
            Directory.CreateDirectory(ResourcesDirectory);
        }

        public string DataDirectory { get; }

        public string LogsDirectory { get; }

        public string ResourcesDirectory { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(DataDirectory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void INoticeSink_ResolvesToTheSameInstanceAsFailureNotice()
    {
        using var paths = new TemporaryPaths();
        var services = new ServiceCollection();
        App.AddDesktopServices(services, paths);
        using var provider = services.BuildServiceProvider();

        Assert.Same(provider.GetRequiredService<INoticeSink>(), provider.GetRequiredService<FailureNotice>());
    }

    /// <summary>
    /// Pins <see cref="App.DesktopFailureBridge"/> itself: that its Report forwards into
    /// the same container-resolved FailureNotice singleton the shell binds to, rather
    /// than, say, a private instance of its own. It does NOT pin the one call site that
    /// wires the bridge in — deleting FailureBackstop.AttachUi(...) from
    /// <see cref="App.OnFrameworkInitializationCompleted"/> still leaves this test, and
    /// every other test in the suite, green: nothing exercises
    /// OnFrameworkInitializationCompleted itself, since it needs a real classic desktop
    /// lifetime. This is the seam available for the bridge class; the call site remains
    /// unpinned.
    /// </summary>
    [Fact]
    public void DesktopFailureBridge_Report_ReachesTheResolvedFailureNoticeSingleton()
    {
        using var paths = new TemporaryPaths();
        var services = new ServiceCollection();
        App.AddDesktopServices(services, paths);
        using var provider = services.BuildServiceProvider();

        var bridge = new App.DesktopFailureBridge(provider);
        bridge.Report("Something went wrong.");

        Assert.Equal("Something went wrong.", provider.GetRequiredService<FailureNotice>().Message);
    }
}
