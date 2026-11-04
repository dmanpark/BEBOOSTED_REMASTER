using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Drive;
using BeBoosted.Infrastructure.Ai;
using BeBoosted.Infrastructure.Drive;
using Microsoft.Extensions.DependencyInjection;

namespace BeBoosted.Desktop.Tests.Composition;

public sealed class DriveRegistrationTests
{
    private sealed class TemporaryPaths : IAppDataPaths, IDisposable
    {
        public TemporaryPaths()
        {
            DataDirectory = Path.Combine(Path.GetTempPath(), $"beboosted-drive-di-{Guid.NewGuid():N}");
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

    private static ServiceProvider Build(TemporaryPaths paths)
    {
        var services = new ServiceCollection();
        App.AddDesktopServices(services, paths);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    [Fact]
    public void SharedHttpClient_StillHasOllamasTimeout()
    {
        using var paths = new TemporaryPaths();
        using var provider = Build(paths);

        Assert.Equal(OllamaCaptureModel.RequestTimeout, provider.GetRequiredService<HttpClient>().Timeout);
    }

    [Fact]
    public void DriveServices_Resolve()
    {
        using var paths = new TemporaryPaths();
        using var provider = Build(paths);

        Assert.NotNull(provider.GetRequiredService<GoogleDriveHttp>());
        Assert.NotNull(provider.GetRequiredService<GoogleOAuth>());
        Assert.NotNull(provider.GetRequiredService<DriveConnection>());
        Assert.IsType<GoogleDriveClient>(provider.GetRequiredService<IDriveClient>());
        Assert.IsType<GoogleDriveAuthorizer>(provider.GetRequiredService<IDriveAuthorizer>());
        Assert.NotNull(provider.GetRequiredService<DriveConnectionService>());
        Assert.Same(provider.GetRequiredService<DriveSyncService>(), provider.GetRequiredService<DriveSyncService>());
    }
}
