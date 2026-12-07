#if DEBUG
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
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
                var sections = provider.GetRequiredService<SectionService>();

                var seeded = WorkspaceSeed.Populate(
                    service, sections, provider.GetRequiredService<CalendarService>());

                var projects = provider.GetRequiredService<IProjectRepository>();
                var files = provider.GetRequiredService<IProjectFileRepository>();
                var resources = provider.GetRequiredService<IResourceRepository>();
                var areas = provider.GetRequiredService<IAreaRepository>();
                var groups = provider.GetRequiredService<IResourceGroupRepository>();
                var today = DateOnly.FromDateTime(seeded.PhysicsBridge.CreatedAt.Date);
                AssertTheSample(seeded, projects, files, resources, areas, groups, today);
                AssertTheSections(
                    seeded, sections, provider.GetRequiredService<ITaskRepository>(),
                    provider.GetRequiredService<ISessionOutcomeLedger>(), today);
                AssertTheSliceDSample(seeded, sections, files, resources, provider.GetRequiredService<ITaskRepository>(), today);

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
        var areas = new InMemoryAreaRepository();
        var groups = new InMemoryResourceGroupRepository();
        var tasks = new InMemoryTaskRepository();
        var ledger = new InMemorySessionOutcomeLedger();
        var shell = TestShell.Create(
            projects: projects, files: files, resources: resources, areas: areas, groups: groups,
            tasks: tasks, outcomeLedger: ledger);

        var seeded = TestShell.SeedWorkspaces(shell);

        AssertTheSample(seeded, projects, files, resources, areas, groups, TestShell.DesignDate);
        AssertTheSections(seeded, TestShell.SectionServiceOf(shell), tasks, ledger, TestShell.DesignDate);
        AssertTheSliceDSample(seeded, TestShell.SectionServiceOf(shell), files, resources, tasks, TestShell.DesignDate);
    }

    private static void AssertTheSample(
        SeededWorkspace seeded,
        IProjectRepository projects,
        IProjectFileRepository files,
        IResourceRepository resources,
        IAreaRepository areas,
        IResourceGroupRepository groups,
        DateOnly today)
    {
        Assert.Equal(
            ["Econ Unit 4 Review", "Overgrome", "Physics Bridge", "Science Notes", "Stock Bot"],
            projects.GetAll().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Equal("Physics Bridge", seeded.PhysicsBridge.Name);
        Assert.Empty(files.GetForProject(seeded.StockBot.Id));
        Assert.Empty(files.GetForProject(seeded.EconReview.Id));

        AssertTheAreasAndStatuses(seeded, projects, areas, today);
        AssertTheBroadProject(seeded, files, resources, groups);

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

    /// <summary>
    /// Slice C: Physics Bridge's Tracker "Materials" (Qty), Overgrome's Trackers "Areas" and
    /// "Mobs" (HP), six tasks with three linked to items, and Done outcomes across the two weeks
    /// before the seed clock's today, plus one Didn't happen that evidence leaves out.
    /// </summary>
    private static void AssertTheSections(
        SeededWorkspace seeded, SectionService sections, ITaskRepository tasks, ISessionOutcomeLedger ledger,
        DateOnly today)
    {
        Assert.Equal(
            [("Materials", SectionKind.Tracker, "Qty")],
            sections.GetSections(seeded.PhysicsBridge.Id).Where(s => s.Kind == SectionKind.Tracker)
                .Select(s => (s.Title, s.Kind, s.NumberLabel)));
        Assert.Equal(
            [("Areas", SectionKind.Tracker, (string?)null), ("Mobs", SectionKind.Tracker, "HP")],
            sections.GetSections(seeded.Overgrome.Id).Where(s => s.Kind == SectionKind.Tracker)
                .Select(s => (s.Title, s.Kind, s.NumberLabel)));
        Assert.Equal(seeded.Materials.Id, sections.GetSections(seeded.PhysicsBridge.Id)[0].Id);

        Assert.Equal(
            [
                ("Balsa strips", ItemStatus.InProgress, (double?)24),
                ("Wood glue", ItemStatus.Done, 1),
                ("Gusset plates", ItemStatus.InProgress, 16),
                ("Pins", ItemStatus.Planned, 40),
            ],
            sections.GetItems(seeded.Materials.Id).Select(i => (i.Title, i.Status, i.Number)));
        Assert.Equal(
            ["Fungal Caves", "Spore Fields", "Hollow Stump"],
            sections.GetItems(seeded.Areas.Id).Select(i => i.Title));
        Assert.Equal(
            [
                ("Spore Crawler", ItemStatus.InProgress, (double?)40),
                ("Mycelium Knight", ItemStatus.Planned, 220),
                ("Puffcap", ItemStatus.Done, 12),
            ],
            sections.GetItems(seeded.Mobs.Id).Select(i => (i.Title, i.Status, i.Number)));

        var all = tasks.GetAll();
        Assert.Equal(6, all.Count);
        var itemTitles = new[] { seeded.Materials, seeded.Areas, seeded.Mobs }
            .SelectMany(section => sections.GetItems(section.Id))
            .ToDictionary(item => item.Id, item => item.Title);
        Assert.Equal(
            [
                ("Cut balsa strips", "Balsa strips"),
                ("Glue the gussets", "Gusset plates"),
                ("Sketch the Spore Crawler", "Spore Crawler"),
            ],
            all.Where(t => t.SectionItemId is not null && itemTitles.ContainsKey(t.SectionItemId.Value))
                .Select(t => (t.Title, itemTitles[t.SectionItemId!.Value]))
                .OrderBy(pair => pair.Title, StringComparer.Ordinal));

        var balsa = sections.GetItems(seeded.Materials.Id)[0];
        var evidence = sections.GetEvidence(balsa.Id);
        Assert.Equal((3, 195, (DateOnly?)today.AddDays(-3)), (evidence.Sessions, evidence.Minutes, evidence.LastWorked));
        var crawler = sections.GetItems(seeded.Mobs.Id)[0];
        Assert.Equal(today.AddDays(-2), sections.GetLastWorked(seeded.Mobs.Id)[crawler.Id]);

        var rows = ledger.GetBetween(today.AddDays(-14), today.AddDays(-1));
        Assert.Equal(10, rows.Count(r => r.Outcome == BlockOutcome.Done));
        Assert.Equal(1, rows.Count(r => r.Outcome == BlockOutcome.DidntHappen));
        Assert.Equal(11, all.Sum(t => ledger.GetForTask(t.Id).Count));
    }

    /// <summary>
    /// Slice D: Physics Bridge's Sequence "Build procedure" (8 steps, 3 done, one with spec text
    /// and the open lab-report task linked, one with the Gusset template card attached) and Log
    /// "Load tests" (Failure load, kg, 4 entries, one note); Overgrome's Writing "Story", its Note
    /// in an ordinary File, and two concept-art cards attached to a Mobs item; Stock Bot's Tracker
    /// "Indicators" and Log "Backtests" (Sharpe, no unit).
    /// </summary>
    private static void AssertTheSliceDSample(
        SeededWorkspace seeded, SectionService sections, IProjectFileRepository files, IResourceRepository resources,
        ITaskRepository tasks, DateOnly today)
    {
        var sliceD = seeded.SliceD ?? throw new InvalidOperationException("The seed stopped at Slice C.");
        Assert.Equal(
            [
                ("Materials", SectionKind.Tracker), ("Build procedure", SectionKind.Sequence),
                ("Load tests", SectionKind.Log),
            ],
            sections.GetSections(seeded.PhysicsBridge.Id).Select(s => (s.Title, s.Kind)));
        Assert.Equal(
            [("Areas", SectionKind.Tracker), ("Mobs", SectionKind.Tracker), ("Story", SectionKind.Writing)],
            sections.GetSections(seeded.Overgrome.Id).Select(s => (s.Title, s.Kind)));
        Assert.Equal(
            [("Indicators", SectionKind.Tracker), ("Backtests", SectionKind.Log)],
            sections.GetSections(seeded.StockBot.Id).Select(s => (s.Title, s.Kind)));

        // Build procedure: 8 steps, the first 3 done, one with spec text and a linked open task,
        // one with a card from the project's own Board.
        var procedure = Section(sections, seeded.PhysicsBridge, "Build procedure");
        Assert.Equal(sliceD.BuildProcedure.Id, procedure.Id);
        var steps = sections.GetItems(procedure.Id);
        Assert.Equal(8, steps.Count);
        Assert.Equal(
            [true, true, true, false, false, false, false, false],
            steps.Select(step => step.Status == ItemStatus.Done));
        var specced = Assert.Single(steps, step => step.Spec is not null);
        var linked = Assert.Single(tasks.GetAll(), task => task.SectionItemId == specced.Id);
        Assert.False(linked.IsCompleted);
        Assert.Equal(seeded.PhysicsBridge.Id, linked.ProjectId);
        var withCard = Assert.Single(steps, step => sections.GetAttachedCards(step.Id).Count > 0);
        var card = Assert.Single(sections.GetAttachedCards(withCard.Id));
        Assert.Equal(seeded.PhysicsBridge.Id, files.GetById(card.FileId)?.ProjectId);

        // Load tests: Failure load in kg, higher is better, 4 entries on distinct recent dates, one note.
        var loadTests = Section(sections, seeded.PhysicsBridge, "Load tests");
        Assert.Equal(("Failure load", "kg", true), (loadTests.NumberLabel, loadTests.ResultUnit, loadTests.HigherIsBetter));
        Assert.Equal(sliceD.LoadTests.Id, loadTests.Id);
        var loads = sections.GetLogEntries(loadTests.Id);
        Assert.Equal(4, loads.Count);
        Assert.Equal(4, loads.Select(e => e.LoggedOn).Distinct().Count());
        Assert.All(loads, e => Assert.InRange(e.LoggedOn, today.AddDays(-35), today));
        Assert.All(loads, e => Assert.NotNull(e.Result));
        Assert.Single(loads, e => e.Note is not null);

        // Story: a Writing section whose Note holds placeholder prose in an ordinary File.
        var story = Section(sections, seeded.Overgrome, "Story");
        Assert.Equal(sliceD.Story.Id, story.Id);
        var note = resources.GetById(story.NoteResourceId ?? throw new InvalidOperationException("No note."))
            ?? throw new InvalidOperationException("The Note is gone.");
        Assert.Equal(ResourceKind.Note, note.Kind);
        Assert.False(string.IsNullOrWhiteSpace(note.Content));
        var noteFile = files.GetById(note.FileId) ?? throw new InvalidOperationException("No File.");
        Assert.Equal(seeded.Overgrome.Id, noteFile.ProjectId);
        Assert.False(noteFile.IsLinked);

        // Overgrome's concept art: image cards, two of them attached to one Mobs item.
        var art = files.GetForProject(seeded.Overgrome.Id)
            .SelectMany(f => resources.GetForFile(f.Id))
            .Where(r => r.Kind == ResourceKind.Image)
            .ToList();
        Assert.True(art.Count >= 2);
        Assert.All(art, r => Assert.Equal(sliceD.ConceptArt.Id, r.FileId));
        var mobs = sections.GetItems(seeded.Mobs.Id);
        var mobWithCards = Assert.Single(mobs, mob => sections.GetAttachedCards(mob.Id).Count > 0);
        var attached = sections.GetAttachedCards(mobWithCards.Id);
        Assert.Equal(2, attached.Count);
        Assert.All(attached, a => Assert.Contains(art, r => r.Id == a.Id));

        // Stock Bot: a couple of indicators, and Backtests in Sharpe with no unit.
        var indicators = Section(sections, seeded.StockBot, "Indicators");
        Assert.Equal(sliceD.Indicators.Id, indicators.Id);
        Assert.InRange(sections.GetItems(indicators.Id).Count, 2, 4);
        var backtests = Section(sections, seeded.StockBot, "Backtests");
        Assert.Equal(sliceD.Backtests.Id, backtests.Id);
        Assert.Equal(("Sharpe", (string?)null), (backtests.NumberLabel, backtests.ResultUnit));
        Assert.InRange(sections.GetLogEntries(backtests.Id).Count, 2, 3);
    }

    private static ProjectSection Section(SectionService sections, Project project, string title)
        => Assert.Single(sections.GetSections(project.Id), s => s.Title == title);

    /// <summary>
    /// Slice B: School first, then Personal; each sample project in its area with its status.
    /// Physics Bridge's target is the seed clock's today plus 11 days.
    /// </summary>
    private static void AssertTheAreasAndStatuses(
        SeededWorkspace seeded, IProjectRepository projects, IAreaRepository areas, DateOnly today)
    {
        Assert.Equal(["School", "Personal"], areas.GetAll().Select(a => a.Name));
        Assert.Equal(seeded.School.Id, areas.GetAll()[0].Id);
        Assert.Equal(seeded.Personal.Id, areas.GetAll()[1].Id);

        var byName = projects.GetAll().ToDictionary(p => p.Name);
        Assert.Equal(
            (seeded.School.Id, ProjectStatus.Active, today.AddDays(11)),
            (byName["Physics Bridge"].AreaId, byName["Physics Bridge"].Status, byName["Physics Bridge"].TargetDate));
        Assert.Equal(
            (seeded.School.Id, ProjectStatus.Done, (DateOnly?)null),
            (byName["Econ Unit 4 Review"].AreaId, byName["Econ Unit 4 Review"].Status, byName["Econ Unit 4 Review"].TargetDate));
        Assert.Equal(
            (seeded.Personal.Id, ProjectStatus.Active),
            (byName["Overgrome"].AreaId, byName["Overgrome"].Status));
        Assert.Equal(
            (seeded.Personal.Id, ProjectStatus.Paused),
            (byName["Stock Bot"].AreaId, byName["Stock Bot"].Status));
        Assert.Equal(
            ((AreaId?)null, ProjectStatus.Active),
            (byName["Science Notes"].AreaId, byName["Science Notes"].Status));
    }

    /// <summary>
    /// The synthetic broad project Slice B's move captures split: one mixed File, its
    /// documents, a note and links spread over two groups and loose cards.
    /// </summary>
    private static void AssertTheBroadProject(
        SeededWorkspace seeded, IProjectFileRepository files, IResourceRepository resources,
        IResourceGroupRepository groups)
    {
        var file = Assert.Single(files.GetForProject(seeded.ScienceNotes.Id));
        Assert.Equal("Class Notes", file.Title);
        Assert.Equal(seeded.ClassNotes.Id, file.Id);

        var groupTitles = groups.GetForFile(file.Id).ToDictionary(g => g.Id, g => g.Title);
        Assert.Equal(["Biology", "Chemistry"], groupTitles.Values.Order(StringComparer.Ordinal));

        var cards = resources.GetForFile(file.Id)
            .Select(r => (
                r.Title,
                r.Kind,
                Group: r.GroupId is { } id ? groupTitles[id] : string.Empty))
            .OrderBy(c => c.Title, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(
            [
                ("Cell structure", ResourceKind.Document, "Biology"),
                ("Course syllabus", ResourceKind.Document, string.Empty),
                ("Molar mass reminders", ResourceKind.Note, "Chemistry"),
                ("Periodic table", ResourceKind.Link, string.Empty),
                ("Protein folding", ResourceKind.Link, "Biology"),
                ("Titration lab", ResourceKind.Document, "Chemistry"),
            ],
            cards);
    }
}
#endif
