using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace BeBoosted.Desktop.Tests.Composition;

/// <summary>
/// Linking a folder through the container the app actually builds. The folder check fails
/// closed: a <see cref="ProjectService"/> that never received the app's data directory refuses
/// every folder with the same sentence a bad pick gets, so a registration that drops that
/// optional argument would look like a run of unreadable folders. Only the real graph shows it
/// still arrives.
///
/// The data directory comes from <c>BEBOOSTED_DATA_DIR</c>, as the app reads it at launch, set
/// to a throwaway directory for the moment the paths are read; nothing here touches the real
/// profile.
/// </summary>
public sealed class FolderLinkCompositionTests
{
    private const string PartOfTheData =
        "That folder is part of BeBoosted's own data, so it can't be linked.";
    private const string ContainsTheData =
        "That folder contains BeBoosted's own data, so it can't be linked. Pick a folder inside it.";

    [Fact]
    public void ProductionComposition_LinksAFolderOutsideTheDataDirectory_AndRefusesTheDataOrAFolderHoldingIt()
    {
        var dataDirectory = Path.Combine(Path.GetTempPath(), $"beboosted-folderlink-di-{Guid.NewGuid():N}");
        var outside = Path.Combine(Path.GetTempPath(), $"beboosted-folderlink-outside-{Guid.NewGuid():N}");
        var databasePath = Path.Combine(dataDirectory, "beboosted.db");
        Directory.CreateDirectory(outside);
        try
        {
            var paths = PathsFromTheEnvironment(dataDirectory);
            Assert.Equal(dataDirectory, paths.DataDirectory);
            paths.EnsureDirectoriesExist();

            var services = new ServiceCollection();
            App.AddDesktopServices(services, paths);
            using (var provider = services.BuildServiceProvider(
                new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }))
            {
                provider.GetRequiredService<MigrationRunner>().Apply(EmbeddedMigrations.Load());
                var service = provider.GetRequiredService<ProjectService>();
                var project = service.CreateProject("Biology");

                var linked = service.CreateLinkedFile(project.Id, "Biology 101", LinkedSourceKind.Folder, outside);
                Assert.Equal(outside, linked.Folder?.Root);

                // The data directory, a folder inside it, its parent, and its drive's root: each
                // refused with its own sentence, before anything in it is read.
                var refusals = new (string Root, string Sentence)[]
                {
                    (paths.DataDirectory, PartOfTheData),
                    (paths.ResourcesDirectory, PartOfTheData),
                    (Path.GetDirectoryName(paths.DataDirectory)!, ContainsTheData),
                    (Path.GetPathRoot(paths.DataDirectory)!, ContainsTheData),
                };
                foreach (var (root, sentence) in refusals)
                {
                    var refused = Assert.Throws<DomainException>(
                        () => service.CreateLinkedFile(project.Id, "Refused", LinkedSourceKind.Folder, root));
                    Assert.Equal(sentence, refused.Message);
                }

                Assert.Equal(
                    [linked.Id],
                    provider.GetRequiredService<IProjectFileRepository>().GetForProject(project.Id).Select(file => file.Id));
            }
        }
        finally
        {
            // Only this run's pool, by the connection string the app's own factory builds.
            if (File.Exists(databasePath))
            {
                using var pooled = new SqliteConnectionFactory(databasePath).Open();
                SqliteConnection.ClearPool(pooled);
            }

            DeleteQuietly(dataDirectory);
            DeleteQuietly(outside);
        }
    }

    /// <summary>
    /// The paths exactly as launch reads them, with <c>BEBOOSTED_DATA_DIR</c> pointing at
    /// <paramref name="dataDirectory"/> only while they are read. No other test reads the
    /// variable, and the previous value is put back either way.
    /// </summary>
    private static DefaultAppDataPaths PathsFromTheEnvironment(string dataDirectory)
    {
        const string Variable = "BEBOOSTED_DATA_DIR";
        var previous = Environment.GetEnvironmentVariable(Variable);
        Environment.SetEnvironmentVariable(Variable, dataDirectory);
        try
        {
            return DefaultAppDataPaths.CreateDefault();
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, previous);
        }
    }

    private static void DeleteQuietly(string directory)
    {
        try
        {
            // Only this run's own directories, named above and never a configured root.
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of a temp directory; never fail a test over it.
        }
    }
}
