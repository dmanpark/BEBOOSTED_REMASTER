#if DEBUG
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace BeBoosted.Desktop.Tests.Seeding;

/// <summary>
/// The Slice A sample set, written through the Application services only: once into a
/// real SQLite profile with real storage (what <c>bb seed</c> leaves behind), and once into
/// the in-memory services <see cref="TestShell"/> builds (what gate captures will show).
/// </summary>
public sealed class WorkspaceSeedTests
{
    [Fact]
    public void Populate_OnTheRealStack_WritesTheSliceASample_WithStoredBytesUnderTheirNamedFolders()
    {
        var root = Path.Combine(Path.GetTempPath(), $"beboosted-seed-{Guid.NewGuid():N}");
        var paths = new DefaultAppDataPaths(root);
        try
        {
            paths.EnsureDirectoriesExist();
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddBeBoostedInfrastructure(paths);
            using (var provider = services.BuildServiceProvider())
            {
                provider.GetRequiredService<MigrationRunner>().Apply(EmbeddedMigrations.Load());
                var service = provider.GetRequiredService<ProjectService>();

                var seeded = WorkspaceSeed.Populate(service);

                var projects = provider.GetRequiredService<IProjectRepository>();
                var files = provider.GetRequiredService<IProjectFileRepository>();
                var resources = provider.GetRequiredService<IResourceRepository>();
                AssertTheSample(seeded, projects, files, resources);

                foreach (var file in new[] { seeded.Reference, seeded.Photos })
                {
                    foreach (var stored in resources.GetForFile(file.Id).Where(r => r.StoredPath is not null))
                    {
                        var absolute = service.ResolveStoredPath(stored) ?? throw new InvalidOperationException("No path.");
                        Assert.True(File.Exists(absolute), $"{stored.Title} has no bytes at {absolute}");
                        Assert.True(new FileInfo(absolute).Length > 0);
                        Assert.Equal(
                            Path.Combine(paths.ResourcesDirectory, "Physics Bridge", file.Title),
                            Path.GetDirectoryName(absolute));
                        Assert.Equal(ResourceIndexState.Indexed, stored.IndexState);
                    }
                }
            }
        }
        finally
        {
            var database = Path.Combine(root, "beboosted.db");
            if (File.Exists(database))
            {
                using var pooled = new SqliteConnectionFactory(database).Open();
                SqliteConnection.ClearPool(pooled);
            }

            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup of this run's own temp profile.
            }
        }
    }

    [Fact]
    public void Populate_OnTheTestShellServices_WritesTheSameSample()
    {
        var projects = new InMemoryProjectRepository();
        var files = new InMemoryProjectFileRepository();
        var resources = new InMemoryResourceRepository();
        var shell = TestShell.Create(projects: projects, files: files, resources: resources);

        var seeded = WorkspaceSeed.Populate(ProjectServiceOf(shell.Projects));

        AssertTheSample(seeded, projects, files, resources);
    }

    private static void AssertTheSample(
        SeededWorkspace seeded,
        IProjectRepository projects,
        IProjectFileRepository files,
        IResourceRepository resources)
    {
        Assert.Equal(
            ["Overgrome", "Physics Bridge", "Stock Bot"],
            projects.GetAll().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("Physics Bridge", seeded.PhysicsBridge.Name);
        Assert.Empty(files.GetForProject(seeded.Overgrome.Id));
        Assert.Empty(files.GetForProject(seeded.StockBot.Id));

        Assert.Equal(
            ["Lab Drive", "Photos", "Reference"],
            files.GetForProject(seeded.PhysicsBridge.Id).Select(f => f.Title).Order(StringComparer.Ordinal));

        var labDrive = files.GetById(seeded.LabDrive.Id) ?? throw new InvalidOperationException("No Lab Drive.");
        Assert.NotNull(labDrive.Drive);
        Assert.Null(labDrive.Drive.LastSyncedAt);
        Assert.Empty(resources.GetForFile(labDrive.Id));

        var photos = resources.GetForFile(seeded.Photos.Id);
        Assert.Equal(
            [("Final truss design", "final_truss_design.png"), ("Joint test", "joint_test.png")],
            photos.Select(r => (r.Title, r.OriginalFileName ?? string.Empty)).Order());
        Assert.All(photos, r => Assert.Equal(ResourceKind.Image, r.Kind));

        var reference = resources.GetForFile(seeded.Reference.Id);
        Assert.Equal(
            [
                ("Grading rubric", "rubric_physics2.pdf"),
                ("Gusset template", "gusset_template.pdf"),
                ("Lab report outline", "lab_report_outline.docx"),
                ("Spec sheet v2", "spec_sheet_v2.pdf"),
            ],
            reference.Where(r => r.Kind == ResourceKind.Document)
                .Select(r => (r.Title, r.OriginalFileName ?? string.Empty)).Order());
        Assert.Equal(
            [("Balsa supplier", "https://woodshop.example"), ("Truss calculator", "https://calc.example/truss")],
            reference.Where(r => r.Kind == ResourceKind.Link).Select(r => (r.Title, r.Url ?? string.Empty)).Order());
        var note = Assert.Single(reference, r => r.Kind == ResourceKind.Note);
        Assert.Equal("Glue cure times", note.Title);
        Assert.Equal("PVA: clamp 30 min, full cure 24 h.\nCA: sets in 10 s, brittle.", note.Content);
        Assert.Equal(7, reference.Count);

        var pinned = photos.Concat(reference).Where(r => r.PinnedAt is not null)
            .OrderBy(r => r.PinnedAt).Select(r => r.Title);
        Assert.Equal(["Final truss design", "Spec sheet v2"], pinned);
    }

    /// <summary>The <see cref="ProjectService"/> the shell's Projects view model was built with (it keeps it private).</summary>
    private static ProjectService ProjectServiceOf(BeBoosted.Desktop.ViewModels.ProjectsViewModel projects)
        => typeof(BeBoosted.Desktop.ViewModels.ProjectsViewModel)
                .GetField("_service", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.GetValue(projects) as ProjectService
            ?? throw new InvalidOperationException(
                "ProjectsViewModel no longer keeps its ProjectService in _service; update ProjectServiceOf.");
}
#endif
