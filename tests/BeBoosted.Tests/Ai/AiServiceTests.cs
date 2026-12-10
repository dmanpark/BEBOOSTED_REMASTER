using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Settings;
using BeBoosted.Domain.Ai;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Ai;
using BeBoosted.Infrastructure.Calendar;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Infrastructure.Settings;
using BeBoosted.Infrastructure.Tasks;
using BeBoosted.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Ai;

public sealed class AiServiceTests : IDisposable
{
    private sealed class FixedClock : IClock
    {
        public DateTimeOffset Now { get; set; } = new(2026, 8, 11, 14, 0, 0, TimeSpan.FromHours(-7));

        public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);
    }

    private sealed class TestPaths : IAppDataPaths
    {
        public TestPaths() => DataDirectory = Path.Combine(Path.GetTempPath(), $"bb-ai-{Guid.NewGuid():N}");

        public string DataDirectory { get; }

        public string LogsDirectory => Path.Combine(DataDirectory, "logs");

        public string ResourcesDirectory => Path.Combine(DataDirectory, "resources");
    }

    private readonly TempDatabase _database = new();
    private readonly FixedClock _clock = new();
    private readonly SqliteTaskRepository _tasks;
    private readonly SqliteResourceRepository _resources;
    private readonly SqliteResourceGroupRepository _groups;
    private readonly SqliteAiProvenanceRepository _provenance;
    private readonly SqliteSettingsStore _settings;
    private readonly AiPermissionSettings _permissions;
    private readonly AiService _service;
    private readonly ProjectService _projectService;
    private readonly Project _project;
    private readonly ProjectFile _file;

    public AiServiceTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _tasks = new SqliteTaskRepository(_database.Factory);
        _resources = new SqliteResourceRepository(_database.Factory);
        _groups = new SqliteResourceGroupRepository(_database.Factory);
        _provenance = new SqliteAiProvenanceRepository(_database.Factory);
        _settings = new SqliteSettingsStore(_database.Factory);
        _permissions = new AiPermissionSettings(_settings);
        var projects = new SqliteProjectRepository(_database.Factory);
        var files = new SqliteProjectFileRepository(_database.Factory);
        var provider = new LocalHeuristicAiProvider(_resources, projects);
        _service = new AiService(provider, _provenance, _tasks, _permissions, _clock);
        var storage = new LocalResourceStorage(new TestPaths());
        _projectService = new ProjectService(
            projects, files, _resources, storage,
            new SqliteProjectMutations(_database.Factory),
            new SimpleLocalIndexer(_resources, storage, _clock),
            _tasks, new SqliteCalendarBlockRepository(_database.Factory),
            new SqliteOccurrenceCompletionRepository(_database.Factory),
            new SqliteOccurrenceExceptionRepository(_database.Factory), _clock,
            _groups, new SqliteAreaRepository(_database.Factory),
            new SqliteProjectSectionRepository(_database.Factory), _service);

        _project = _projectService.CreateProject("College Admissions");
        _file = _projectService.CreateFile(_project.Id, "Metric Proof", null);
    }

    private AiContext Context() => new(_project.Id, _clock.Today);

    [Fact]
    public async Task ReviewFirstIsTheDefault_NothingIsAddedWithoutApproval()
    {
        var outcome = await _service.ExtractTasksAsync("Draft the essay outline before Sunday", Context(), TestContext.Current.CancellationToken);

        Assert.False(outcome.AddedAutomatically);
        Assert.Single(outcome.Drafts);
        Assert.Empty(_tasks.GetAll());
    }

    [Fact]
    public async Task AcceptDrafts_CreatesAiTasksWithSharedProvenance()
    {
        var outcome = await _service.ExtractTasksAsync(
            "Draft the essay outline. Also email the recommendation request.", Context(), TestContext.Current.CancellationToken);
        var added = _service.AcceptDrafts(outcome.Drafts);

        Assert.Equal(2, added.Count);
        var persisted = _tasks.GetAll();
        Assert.All(persisted, task => Assert.Equal(TaskOrigin.Ai, task.Origin));
        Assert.All(persisted, task => Assert.NotNull(task.ProvenanceId));
        Assert.Single(persisted.Select(t => t.ProvenanceId).Distinct());
        Assert.NotNull(_provenance.GetById(persisted[0].ProvenanceId!.Value));
    }

    [Fact]
    public async Task AutoAddPermission_AddsImmediately_ButKeepsOriginAndProvenance()
    {
        _permissions.TaskCapture = TaskCapturePermission.AddAutomatically;

        var outcome = await _service.ExtractTasksAsync("Review the economics chapter", Context(), TestContext.Current.CancellationToken);

        Assert.True(outcome.AddedAutomatically);
        var task = Assert.Single(_tasks.GetAll());
        Assert.Equal(TaskOrigin.Ai, task.Origin);
        Assert.NotNull(task.ProvenanceId);
    }

    [Fact]
    public async Task AskProject_PersistsAnswerWithExactCitations()
    {
        var note = _projectService.AddNote(_file.Id, "Leadership metrics", "Led three DECA teams.");

        var outcome = await _service.AskProjectAsync(_project.Id, "What leadership metrics do I have?", TestContext.Current.CancellationToken);

        var citation = Assert.Single(outcome.Citations);
        Assert.Equal(note.Id, citation.Id);
        var stored = Assert.Single(_provenance.GetAnswersForProject(_project.Id));
        Assert.Equal(outcome.Answer.Id, stored.Id);
        var record = _provenance.GetById(stored.ProvenanceId)!;
        Assert.Equal(AiOperationKind.ProjectAnswer, record.Operation);
        Assert.Equal([note.Id], record.SourceResourceIds);
        Assert.False(record.NeedsReview);
    }

    [Fact]
    public async Task EditingACitedNote_FlagsTheAnswerNeedsReview()
    {
        var note = _projectService.AddNote(_file.Id, "Leadership metrics", "Led three DECA teams.");
        await _service.AskProjectAsync(_project.Id, "What leadership metrics do I have?", TestContext.Current.CancellationToken);

        _projectService.UpdateNote(note.Id, "Completely different content now.");

        var derivations = _service.GetDerivations(note.Id);
        var derivation = Assert.Single(derivations);
        Assert.StartsWith("Cited in", derivation.Title, StringComparison.Ordinal);
        Assert.True(derivation.NeedsReview);
    }

    [Fact]
    public async Task DeletingACitedResource_FlagsDerivedItems()
    {
        var note = _projectService.AddNote(_file.Id, "Leadership metrics", "Led three DECA teams.");
        var outcome = await _service.AskProjectAsync(_project.Id, "What leadership metrics do I have?", TestContext.Current.CancellationToken);

        _projectService.DeleteResource(note.Id);

        var record = _provenance.GetById(outcome.Answer.ProvenanceId)!;
        Assert.True(record.NeedsReview);
    }

    /// <summary>
    /// A File takes every resource it held with it, so every answer derived from any of
    /// them must be flagged. Two separately cited notes catch a loop that invalidates
    /// only the first.
    /// </summary>
    [Fact]
    public async Task DeletingAFile_FlagsDerivedItemsOfEveryResourceItHeld()
    {
        _projectService.AddNote(_file.Id, "Leadership metrics", "Led three DECA teams.");
        _projectService.AddNote(_file.Id, "Robotics awards", "Won regional robotics championship.");
        var leadership = await _service.AskProjectAsync(
            _project.Id, "What leadership metrics do I have?", TestContext.Current.CancellationToken);
        var robotics = await _service.AskProjectAsync(
            _project.Id, "What robotics championship results do I have?", TestContext.Current.CancellationToken);
        Assert.Single(leadership.Citations);
        Assert.Single(robotics.Citations);

        _projectService.DeleteFile(_file.Id);

        Assert.True(_provenance.GetById(leadership.Answer.ProvenanceId)!.NeedsReview);
        Assert.True(_provenance.GetById(robotics.Answer.ProvenanceId)!.NeedsReview);
    }

    /// <summary>The same, one level up: a deleted project flags derivations across its Files.</summary>
    [Fact]
    public async Task DeletingAProject_FlagsDerivedItemsAcrossItsFiles()
    {
        var awards = _projectService.CreateFile(_project.Id, "Awards", null);
        _projectService.AddNote(_file.Id, "Leadership metrics", "Led three DECA teams.");
        _projectService.AddNote(awards.Id, "Robotics awards", "Won regional robotics championship.");
        var leadership = await _service.AskProjectAsync(
            _project.Id, "What leadership metrics do I have?", TestContext.Current.CancellationToken);
        var robotics = await _service.AskProjectAsync(
            _project.Id, "What robotics championship results do I have?", TestContext.Current.CancellationToken);
        Assert.Single(leadership.Citations);
        Assert.Single(robotics.Citations);

        _projectService.DeleteProject(_project.Id);

        Assert.True(_provenance.GetById(leadership.Answer.ProvenanceId)!.NeedsReview);
        Assert.True(_provenance.GetById(robotics.Answer.ProvenanceId)!.NeedsReview);
    }

    /// <summary>
    /// Two notes in one group, each cited by its own answer. The recording invalidator in
    /// ResourceGroupRemovalTests proves <c>DeleteGroup</c> makes the calls; this proves the
    /// calls mean something — both answers really do come back flagged "Needs review",
    /// through the live provenance repository rather than a double.
    ///
    /// Two of them, deliberately: one would pass against a loop that flags only the first.
    /// </summary>
    [Fact]
    public async Task DeletingAGroup_FlagsDerivedItemsOfEveryMemberItHeld()
    {
        var (group, leadershipNote, roboticsNote, leadership, robotics) =
            await SeedAGroupWithTwoCitedNotes();

        _projectService.DeleteGroup(group.Id);

        Assert.Null(_groups.GetById(group.Id));
        Assert.Null(_resources.GetById(leadershipNote.Id));
        Assert.Null(_resources.GetById(roboticsNote.Id));
        Assert.True(_provenance.GetById(leadership.Answer.ProvenanceId)!.NeedsReview);
        Assert.True(_provenance.GetById(robotics.Answer.ProvenanceId)!.NeedsReview);
    }

    /// <summary>
    /// The mirror image, and the reason the two removals are separate actions at all.
    /// Ungroup destroys nothing: the notes survive, loose in the File, with the same text
    /// every answer cited. Flagging them anyway would mark live answers "Needs review" for
    /// a filing change and leave the user clearing noise by hand.
    /// </summary>
    [Fact]
    public async Task UngroupingAGroup_LeavesEveryDerivedItemAlone()
    {
        var (group, leadershipNote, roboticsNote, leadership, robotics) =
            await SeedAGroupWithTwoCitedNotes();

        _projectService.UngroupGroup(group.Id);

        Assert.Null(_groups.GetById(group.Id));
        Assert.Null(_resources.GetById(leadershipNote.Id)!.GroupId);
        Assert.Null(_resources.GetById(roboticsNote.Id)!.GroupId);
        Assert.Equal("Led three DECA teams.", _resources.GetById(leadershipNote.Id)!.Content);
        Assert.False(_provenance.GetById(leadership.Answer.ProvenanceId)!.NeedsReview);
        Assert.False(_provenance.GetById(robotics.Answer.ProvenanceId)!.NeedsReview);
    }

    /// <summary>
    /// Deleting a File still takes everything in it, now that some of it may sit in a
    /// group: the group row goes with the File through the foreign-key cascade, and the
    /// grouped member is flagged exactly like the loose one. The File's own delete snapshot
    /// is taken from every resource it holds regardless of membership — a snapshot narrowed
    /// to loose resources would leave the grouped member's answer citing a source that no
    /// longer exists, never flagged.
    /// </summary>
    [Fact]
    public async Task DeletingAFile_WithAGroupedAndALooseResource_RemovesTheGroupAndFlagsBoth()
    {
        var group = _projectService.CreateGroup(_file.Id, "Unit 3");
        var grouped = _projectService.AddNote(_file.Id, "Leadership metrics", "Led three DECA teams.");
        _projectService.MoveResourceToGroup(grouped.Id, group.Id);
        var loose = _projectService.AddNote(
            _file.Id, "Robotics awards", "Won regional robotics championship.");
        var (leadership, robotics) = await AskAboutBoth();

        _projectService.DeleteFile(_file.Id);

        Assert.Null(_groups.GetById(group.Id));
        Assert.Empty(_groups.GetForFile(_file.Id));
        Assert.Null(_resources.GetById(grouped.Id));
        Assert.Null(_resources.GetById(loose.Id));
        Assert.True(_provenance.GetById(leadership.Answer.ProvenanceId)!.NeedsReview);
        Assert.True(_provenance.GetById(robotics.Answer.ProvenanceId)!.NeedsReview);
    }

    /// <summary>
    /// The same one level up, with the task contract that only the project delete carries:
    /// its groups and resources go, every member's derivations are flagged, and its tasks
    /// survive — unlinked, not deleted. Groups change none of that.
    /// </summary>
    [Fact]
    public async Task DeletingAProject_WithAGroupedAndALooseResource_FlagsBothAndUnlinksItsTasks()
    {
        var group = _projectService.CreateGroup(_file.Id, "Unit 3");
        var grouped = _projectService.AddNote(_file.Id, "Leadership metrics", "Led three DECA teams.");
        _projectService.MoveResourceToGroup(grouped.Id, group.Id);
        var loose = _projectService.AddNote(
            _file.Id, "Robotics awards", "Won regional robotics championship.");
        var task = TaskItem.Create("Essay", _clock.Now, projectId: _project.Id);
        _tasks.Add(task);
        var (leadership, robotics) = await AskAboutBoth();

        _projectService.DeleteProject(_project.Id);

        Assert.Null(_groups.GetById(group.Id));
        Assert.Null(_resources.GetById(grouped.Id));
        Assert.Null(_resources.GetById(loose.Id));
        Assert.True(_provenance.GetById(leadership.Answer.ProvenanceId)!.NeedsReview);
        Assert.True(_provenance.GetById(robotics.Answer.ProvenanceId)!.NeedsReview);
        var survivor = Assert.IsType<TaskItem>(_tasks.GetById(task.Id));
        Assert.Null(survivor.ProjectId);
    }

    /// <summary>
    /// One group holding two notes, each already cited by an answer of its own — the
    /// starting state both group-removal tests need.
    /// </summary>
    private async Task<(ResourceGroup Group, Resource Leadership, Resource Robotics,
        ProjectAnswerOutcome LeadershipAnswer, ProjectAnswerOutcome RoboticsAnswer)>
        SeedAGroupWithTwoCitedNotes()
    {
        var group = _projectService.CreateGroup(_file.Id, "Unit 3");
        var leadershipNote = _projectService.AddNote(
            _file.Id, "Leadership metrics", "Led three DECA teams.");
        var roboticsNote = _projectService.AddNote(
            _file.Id, "Robotics awards", "Won regional robotics championship.");
        _projectService.MoveResourceToGroup(leadershipNote.Id, group.Id);
        _projectService.MoveResourceToGroup(roboticsNote.Id, group.Id);
        var (leadership, robotics) = await AskAboutBoth();
        return (group, leadershipNote, roboticsNote, leadership, robotics);
    }

    /// <summary>
    /// One answer per note, each citing only its own. The single-citation assertions are
    /// what make the later "both flagged" assertions mean two separate derivations rather
    /// than one answer counted twice.
    /// </summary>
    private async Task<(ProjectAnswerOutcome Leadership, ProjectAnswerOutcome Robotics)> AskAboutBoth()
    {
        var leadership = await _service.AskProjectAsync(
            _project.Id, "What leadership metrics do I have?", TestContext.Current.CancellationToken);
        var robotics = await _service.AskProjectAsync(
            _project.Id, "What robotics championship results do I have?", TestContext.Current.CancellationToken);
        Assert.Single(leadership.Citations);
        Assert.Single(robotics.Citations);
        Assert.False(_provenance.GetById(leadership.Answer.ProvenanceId)!.NeedsReview);
        Assert.False(_provenance.GetById(robotics.Answer.ProvenanceId)!.NeedsReview);
        return (leadership, robotics);
    }

    [Fact]
    public void TaskNeedsReview_FollowsProvenanceState()
    {
        var record = AiProvenance.Create(
            AiOperationKind.TaskExtraction, [BeBoosted.Domain.ResourceId.New()], _clock.Now);
        _provenance.Add(record);
        var task = TaskItem.Create("Derived", _clock.Now, TaskOrigin.Ai, provenanceId: record.Id);
        _tasks.Add(task);

        Assert.False(_service.TaskNeedsReview(task));

        _service.InvalidateForResource(record.SourceResourceIds[0]);
        Assert.True(_service.TaskNeedsReview(task));

        var derivation = Assert.Single(_service.GetDerivations(record.SourceResourceIds[0]));
        Assert.StartsWith("Used by", derivation.Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AHealthyExtraction_CarriesNoDegradedNotice()
    {
        var outcome = await _service.ExtractTasksAsync(
            "Draft the essay outline", Context(), TestContext.Current.CancellationToken);

        Assert.NotEmpty(outcome.Drafts);
        Assert.Null(outcome.DegradedNotice);
    }

    private const string HintedCapture = "Finish the DECA deck before Friday, about 2 hours";

    [Fact]
    public async Task WithNothingDismissed_TheHintedCaptureKeepsEveryAttribute()
    {
        var outcome = await _service.ExtractTasksAsync(
            HintedCapture, Context(), TestContext.Current.CancellationToken,
            dismissed: new HashSet<CaptureHintKind>());

        var draft = Assert.Single(outcome.Drafts);
        Assert.Equal(new DateOnly(2026, 8, 14), draft.Deadline);
        Assert.Equal(TimeSpan.FromHours(2), draft.EstimatedDuration);
        Assert.Equal(_project.Id, draft.ProjectId);
    }

    [Theory]
    [InlineData(CaptureHintKind.Deadline)]
    [InlineData(CaptureHintKind.Duration)]
    public async Task ADismissedKind_IsNulledOnTheReviewedDrafts_AndOnlyThatKind(CaptureHintKind kind)
    {
        var outcome = await _service.ExtractTasksAsync(
            HintedCapture, Context(), TestContext.Current.CancellationToken,
            dismissed: new HashSet<CaptureHintKind> { kind });

        Assert.False(outcome.AddedAutomatically);
        var draft = Assert.Single(outcome.Drafts);
        Assert.Equal(kind == CaptureHintKind.Deadline ? null : new DateOnly(2026, 8, 14), draft.Deadline);
        Assert.Equal(kind == CaptureHintKind.Duration ? null : TimeSpan.FromHours(2), draft.EstimatedDuration);
        Assert.Equal(_project.Id, draft.ProjectId);
    }

    /// <summary>
    /// Dismissing the Project chip means "do not take the project from the text", not "no
    /// project": inside a project's scope the task still lands in that project.
    /// </summary>
    [Fact]
    public async Task ADismissedProject_FallsBackToTheScopedProject()
    {
        var deca = _projectService.CreateProject("DECA");
        var undismissed = await _service.ExtractTasksAsync(
            HintedCapture, Context(), TestContext.Current.CancellationToken);
        Assert.Equal(deca.Id, Assert.Single(undismissed.Drafts).ProjectId);

        var outcome = await _service.ExtractTasksAsync(
            HintedCapture, Context(), TestContext.Current.CancellationToken,
            dismissed: new HashSet<CaptureHintKind> { CaptureHintKind.Project });

        var draft = Assert.Single(outcome.Drafts);
        Assert.Equal(_project.Id, draft.ProjectId);
        Assert.Equal(new DateOnly(2026, 8, 14), draft.Deadline);
        Assert.Equal(TimeSpan.FromHours(2), draft.EstimatedDuration);
    }

    [Fact]
    public async Task ADismissedProject_WhenUnscoped_LeavesTheTaskWithNoProject()
    {
        _projectService.CreateProject("DECA");
        var unscoped = new AiContext(null, _clock.Today);

        var outcome = await _service.ExtractTasksAsync(
            HintedCapture, unscoped, TestContext.Current.CancellationToken,
            dismissed: new HashSet<CaptureHintKind> { CaptureHintKind.Project });

        Assert.Null(Assert.Single(outcome.Drafts).ProjectId);
    }

    [Fact]
    public async Task ADismissedDeadline_NeverReachesAnAutoAddedTask()
    {
        _permissions.TaskCapture = TaskCapturePermission.AddAutomatically;

        var outcome = await _service.ExtractTasksAsync(
            HintedCapture, Context(), TestContext.Current.CancellationToken,
            dismissed: new HashSet<CaptureHintKind> { CaptureHintKind.Deadline });

        Assert.True(outcome.AddedAutomatically);
        Assert.Null(Assert.Single(outcome.Drafts).Deadline);
        var task = Assert.Single(_tasks.GetAll());
        Assert.Null(task.Deadline);
        Assert.Equal(TimeSpan.FromHours(2), task.EstimatedDuration);
    }

    private const string GalaContent = "The budget covers venue and catering for the gala.";

    private const string GalaQuestion = "What catering quotes exist?";

    /// <summary>
    /// The note asked about, plus one other note the question's terms find. The anchor note
    /// also matches "catering", so a citation list that excludes it shows the exclusion.
    /// </summary>
    private (Resource Note, Resource Quotes) SeedGala()
    {
        var note = _projectService.AddNote(_file.Id, "Gala budget", GalaContent);
        var quotes = _projectService.AddNote(_file.Id, "Catering quotes", "Catering quotes from three vendors.");
        return (note, quotes);
    }

    private Task<Annotation> AskAboutVenue(Resource note, string question = GalaQuestion)
        => _service.AskAboutPassageAsync(
            _project.Id, note, "venue and catering", GalaContent.IndexOf("venue", StringComparison.Ordinal),
            question, TestContext.Current.CancellationToken);

    private long Count(string sql)
    {
        using var connection = _database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)(command.ExecuteScalar() ?? 0L);
    }

    private void AssertNothingWritten()
    {
        Assert.Equal(0L, Count("SELECT COUNT(*) FROM ai_provenance;"));
        Assert.Equal(0L, Count("SELECT COUNT(*) FROM ai_provenance_sources;"));
        Assert.Equal(0L, Count("SELECT COUNT(*) FROM ai_answers;"));
    }

    [Fact]
    public async Task AskAboutPassage_PersistsTheAnswerWithItsAnchor()
    {
        var (note, quotes) = SeedGala();
        var offset = GalaContent.IndexOf("venue", StringComparison.Ordinal);

        var returned = await _service.AskAboutPassageAsync(
            _project.Id, note, "venue and catering", offset, "  " + GalaQuestion + "  ",
            TestContext.Current.CancellationToken);

        var annotation = Assert.Single(_provenance.GetAnnotations(note.Id));
        Assert.Equal(new PassageAnchor(note.Id, "venue and catering", offset), annotation.Answer.Anchor);
        Assert.False(annotation.NeedsReview);
        Assert.Equal([quotes.Id], annotation.Citations);
        Assert.Equal(GalaQuestion, annotation.Answer.Question);
        Assert.Equal(_project.Id, annotation.Answer.ProjectId);
        Assert.Equal(returned.Answer, annotation.Answer);
        Assert.Equal([quotes.Id], returned.Citations);
        Assert.False(returned.NeedsReview);
        var record = _provenance.GetById(annotation.Answer.ProvenanceId)!;
        Assert.Equal(AiOperationKind.ProjectAnswer, record.Operation);
        Assert.Contains(note.Id, record.SourceResourceIds);
        Assert.Contains(quotes.Id, record.SourceResourceIds);
        Assert.Equal(2, record.SourceResourceIds.Count);
    }

    [Fact]
    public async Task AskAboutPassage_TrimsThePassageAndShiftsTheOffset()
    {
        var (note, _) = SeedGala();
        var spaceBeforeVenue = GalaContent.IndexOf(" venue", StringComparison.Ordinal);

        await _service.AskAboutPassageAsync(
            _project.Id, note, " venue and catering ", spaceBeforeVenue, GalaQuestion,
            TestContext.Current.CancellationToken);

        var annotation = Assert.Single(_provenance.GetAnnotations(note.Id));
        Assert.Equal(
            new PassageAnchor(note.Id, "venue and catering", spaceBeforeVenue + 1), annotation.Answer.Anchor);
    }

    [Fact]
    public async Task AskAboutPassage_RefusesAPassageOverAThousandCharacters_AndWritesNothing()
    {
        var content = new string('x', 1001);
        var note = _projectService.AddNote(_file.Id, "Long note", content);

        var error = await Assert.ThrowsAsync<BeBoosted.Domain.DomainException>(() => _service.AskAboutPassageAsync(
            _project.Id, note, content, 0, "What catering quotes exist?", TestContext.Current.CancellationToken));

        Assert.Equal("Select a shorter passage — up to 1,000 characters.", error.Message);
        AssertNothingWritten();
    }

    [Fact]
    public async Task AskAboutPassage_AcceptsAPassageOfExactlyAThousandCharacters()
    {
        var content = new string('x', 1000);
        var note = _projectService.AddNote(_file.Id, "Long note", content);

        await _service.AskAboutPassageAsync(
            _project.Id, note, content, 0, "What catering quotes exist?", TestContext.Current.CancellationToken);

        var annotation = Assert.Single(_provenance.GetAnnotations(note.Id));
        Assert.Equal(1000, annotation.Answer.Anchor!.Text.Length);
    }

    /// <summary>
    /// A link that carries text, so that only the kind check can refuse it: a link without
    /// content would also fail the offset check, and the test could not tell them apart.
    /// </summary>
    [Fact]
    public async Task AskAboutPassage_RefusesAResourceThatIsNotANote_AndWritesNothing()
    {
        var link = _projectService.AddLink(_file.Id, "Venue page", "https://example.com/venue");
        var textedLink = Resource.Rehydrate(
            link.Id, link.FileId, ResourceKind.Link, link.Title, link.Url, GalaContent, null, null,
            link.AddedAt, link.IndexState, link.ModifiedAt, null, null, null, null);

        await Assert.ThrowsAsync<ArgumentException>(() => AskAboutVenue(textedLink));

        AssertNothingWritten();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AskAboutPassage_RefusesABlankQuestion_AndWritesNothing(string question)
    {
        var (note, _) = SeedGala();

        await Assert.ThrowsAsync<ArgumentException>(() => AskAboutVenue(note, question));

        AssertNothingWritten();
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n ")]
    public async Task AskAboutPassage_RefusesABlankPassage_AndWritesNothing(string passage)
    {
        var (note, _) = SeedGala();

        await Assert.ThrowsAsync<ArgumentException>(() => _service.AskAboutPassageAsync(
            _project.Id, note, passage, 0, GalaQuestion, TestContext.Current.CancellationToken));

        AssertNothingWritten();
    }

    /// <summary>
    /// The passage must sit at the offset in the text the user saw: one character off, a
    /// negative offset, and an offset past the end are all refused.
    /// </summary>
    [Theory]
    [InlineData(19)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public async Task AskAboutPassage_RefusesAPassageThatIsNotAtTheOffset_AndWritesNothing(int offset)
    {
        var (note, _) = SeedGala();
        Assert.Equal(18, GalaContent.IndexOf("venue and catering", StringComparison.Ordinal));

        await Assert.ThrowsAsync<ArgumentException>(() => _service.AskAboutPassageAsync(
            _project.Id, note, "venue and catering", offset, GalaQuestion, TestContext.Current.CancellationToken));

        AssertNothingWritten();
    }

    [Fact]
    public async Task EditingTheAnchorNote_FlagsTheAnnotationNeedsReview()
    {
        var (note, _) = SeedGala();
        await AskAboutVenue(note);

        _projectService.UpdateNote(note.Id, GalaContent + " Updated.");

        var annotation = Assert.Single(_provenance.GetAnnotations(note.Id));
        Assert.True(annotation.NeedsReview);
    }

    [Fact]
    public async Task DeletingTheAnchorNote_RemovesTheAnswerItsProvenanceAndItsSources()
    {
        var (note, _) = SeedGala();
        var annotation = await AskAboutVenue(note);
        var provenanceId = annotation.Answer.ProvenanceId;

        _projectService.DeleteResource(note.Id);

        Assert.Equal(0L, Count($"SELECT COUNT(*) FROM ai_answers WHERE id = '{annotation.Answer.Id}';"));
        Assert.Equal(0L, Count($"SELECT COUNT(*) FROM ai_provenance WHERE id = '{provenanceId}';"));
        Assert.Equal(0L, Count($"SELECT COUNT(*) FROM ai_provenance_sources WHERE provenance_id = '{provenanceId}';"));
        Assert.Equal(0L, Count($"SELECT COUNT(*) FROM ai_provenance_sources WHERE resource_id = '{note.Id}';"));
    }

    [Fact]
    public async Task DeletingACitedOtherResource_FlagsTheAnnotation_AndKeepsIt()
    {
        var (note, quotes) = SeedGala();
        var asked = await AskAboutVenue(note);

        _projectService.DeleteResource(quotes.Id);

        var annotation = Assert.Single(_provenance.GetAnnotations(note.Id));
        Assert.Equal(asked.Answer.Id, annotation.Answer.Id);
        Assert.True(annotation.NeedsReview);
    }

    /// <summary>
    /// The anchored answer shows beside its passage, so the provenance panel does not list it
    /// again under its own note; under a resource it cites, it lists as any answer does.
    /// </summary>
    [Fact]
    public async Task GetDerivations_OmitsTheAnchoredAnswerUnderItsNote_AndListsItUnderACitedResource()
    {
        var (note, quotes) = SeedGala();
        await AskAboutVenue(note);

        Assert.Empty(_service.GetDerivations(note.Id));
        var derivation = Assert.Single(_service.GetDerivations(quotes.Id));
        Assert.Equal("CHAT", derivation.Kind);
        Assert.Equal($"Cited in “{GalaQuestion}”", derivation.Title);
        Assert.False(derivation.NeedsReview);
    }

    /// <summary>
    /// A note that was never saved: the provenance insert succeeds, then the answer's anchor
    /// foreign key fails. Written in two steps, the provenance row would be left behind.
    /// </summary>
    [Fact]
    public async Task AskAboutPassage_WritesTheProvenanceAndTheAnswerInOneTransaction()
    {
        SeedGala();
        var unsaved = Resource.CreateNote(_file.Id, "Unsaved", GalaContent, _clock.Now);

        await Assert.ThrowsAsync<SqliteException>(() => AskAboutVenue(unsaved));

        AssertNothingWritten();
    }

    [Fact]
    public async Task GetAnnotations_ReturnsTheNotesAnchoredAnswers()
    {
        var (note, quotes) = SeedGala();
        var asked = await AskAboutVenue(note);

        var annotation = Assert.Single(_service.GetAnnotations(note.Id));
        Assert.Equal(asked.Answer, annotation.Answer);
        Assert.Equal([quotes.Id], annotation.Citations);
        Assert.False(annotation.NeedsReview);
        Assert.Empty(_service.GetAnnotations(quotes.Id));
    }

    /// <summary>
    /// Remove is the path people use most, so it is checked on the real schema: the answer,
    /// its provenance and its sources all go, and the note's other annotation stays.
    /// </summary>
    [Fact]
    public async Task RemoveAnnotation_LeavesNoAnswerProvenanceOrSourceRow_AndKeepsTheOthers()
    {
        var (note, _) = SeedGala();
        var removed = await AskAboutVenue(note);
        var kept = await AskAboutVenue(note, "Who caters the gala?");
        var provenanceId = removed.Answer.ProvenanceId;

        _service.RemoveAnnotation(provenanceId);

        Assert.Equal(0L, Count($"SELECT COUNT(*) FROM ai_answers WHERE id = '{removed.Answer.Id}';"));
        Assert.Equal(0L, Count($"SELECT COUNT(*) FROM ai_provenance WHERE id = '{provenanceId}';"));
        Assert.Equal(0L, Count($"SELECT COUNT(*) FROM ai_provenance_sources WHERE provenance_id = '{provenanceId}';"));
        var remaining = Assert.Single(_service.GetAnnotations(note.Id));
        Assert.Equal(kept.Answer.Id, remaining.Answer.Id);
        Assert.Equal(1L, Count($"SELECT COUNT(*) FROM ai_provenance WHERE id = '{kept.Answer.ProvenanceId}';"));
    }

    public void Dispose() => _database.Dispose();
}
