using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure;
using BeBoosted.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace BeBoosted.Desktop.Tests.Composition;

/// <summary>
/// The project sort through the container the app actually builds. <see cref="PlanningService"/>
/// reaches <see cref="ProjectSortService"/> through an OPTIONAL constructor parameter, so a
/// missing registration is not a validation error: the container passes null and every draft
/// silently ignores the week's tier. Only a behavioural assertion on a real draft catches that.
/// The run lives in its own temporary profile; it never touches the user's library.
/// </summary>
public sealed class ProjectSortCompositionTests
{
    private sealed class TemporaryPaths : IAppDataPaths, IDisposable
    {
        public TemporaryPaths()
        {
            DataDirectory = Path.Combine(Path.GetTempPath(), $"beboosted-projectsort-di-{Guid.NewGuid():N}");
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
            // Only this run's pool, keyed on the connection string the app's own factory builds.
            using (var pooled = new SqliteConnectionFactory(Path.Combine(DataDirectory, "beboosted.db")).Open())
            {
                SqliteConnection.ClearPool(pooled);
            }

            try
            {
                Directory.Delete(DataDirectory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Best-effort cleanup of a temp directory; never fail a test over it.
            }
        }
    }

    [Fact]
    public void ProductionComposition_PlansWithTheWeeksProjectTier()
    {
        using var paths = new TemporaryPaths();
        using var provider = new ServiceCollection()
            .AddLogging()
            .AddBeBoostedInfrastructure(paths)
            .BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateOnBuild = true,
                ValidateScopes = true,
            });
        var applied = provider.GetRequiredService<MigrationRunner>().Apply(EmbeddedMigrations.Load());
        Assert.Contains(applied, migration => migration.Version == 17);

        var clock = provider.GetRequiredService<IClock>();
        // Next week: every slot lies in the future whatever the wall clock reads.
        var week = PlanningPeriod.ForWeek(clock.Today.AddDays(7));
        var projects = provider.GetRequiredService<IProjectRepository>();
        var deca = Project.Create("DECA", ProjectPalette.ColorFor(0), clock.Now);
        var thesis = Project.Create("Thesis", ProjectPalette.ColorFor(1), clock.Now);
        projects.Add(deca);
        projects.Add(thesis);
        var tasks = provider.GetRequiredService<ITaskRepository>();
        // Without a tier the earlier deadline would go first.
        tasks.Add(TaskItem.Create(
            "Thesis §2.1", clock.Now, estimatedDuration: TimeSpan.FromMinutes(60),
            deadline: week.Anchor.AddDays(1), projectId: thesis.Id));
        var decaTask = TaskItem.Create(
            "DECA slides", clock.Now, estimatedDuration: TimeSpan.FromMinutes(60),
            deadline: week.Anchor.AddDays(4), projectId: deca.Id);
        tasks.Add(decaTask);

        var sort = provider.GetRequiredService<ProjectSortService>();
        var session = sort.StartIncrementalSession(week, [thesis.Id, deca.Id]);
        Assert.NotNull(session);
        Assert.Equal((deca.Id, thesis.Id), session.CurrentComparison);
        session.Record(ComparisonResult.LeftWins);
        sort.Complete(session);

        var draft = provider.GetRequiredService<PlanningService>().CreateDraft(week);

        var first = draft.Proposal.Blocks
            .OrderBy(block => block.Date).ThenBy(block => block.StartTime)
            .First();
        Assert.Equal(decaTask.Id, first.TaskId);
        Assert.Equal("DECA protected this week", first.Why.Priority);
    }
}
