using BeBoosted.Application.Ai;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Ai;
using BeBoosted.Infrastructure.Persistence;
using BeBoosted.Infrastructure.Projects;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Ai;

public sealed class LocalHeuristicAiProviderTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 8, 11); // Tuesday
    private static readonly DateTimeOffset Now = new(2026, 8, 11, 14, 0, 0, TimeSpan.FromHours(-7));

    private readonly TempDatabase _database = new();
    private readonly SqliteProjectRepository _projects;
    private readonly SqliteResourceRepository _resources;
    private readonly SqliteProjectFileRepository _files;
    private readonly LocalHeuristicAiProvider _provider;

    public LocalHeuristicAiProviderTests()
    {
        new MigrationRunner(_database.Factory, NullLogger<MigrationRunner>.Instance)
            .Apply(EmbeddedMigrations.Load());
        _projects = new SqliteProjectRepository(_database.Factory);
        _files = new SqliteProjectFileRepository(_database.Factory);
        _resources = new SqliteResourceRepository(_database.Factory);
        _provider = new LocalHeuristicAiProvider(_resources, _projects);
    }

    private AiContext Context(ProjectId? projectId = null) => new(projectId, Today);

    [Fact]
    public async Task ExtractTasks_ParsesTitlesDeadlinesAndDurations()
    {
        var drafts = (await _provider.ExtractTasksAsync(
            "I need to finish my DECA presentation before Friday. "
            + "Also email the recommendation request to Ms. Rivera.",
            Context(),
            TestContext.Current.CancellationToken)).Drafts;

        Assert.Equal(2, drafts.Count);
        Assert.Equal("Finish my DECA presentation", drafts[0].Title);
        Assert.Equal(new DateOnly(2026, 8, 14), drafts[0].Deadline);        // this Friday
        Assert.Equal(TimeSpan.FromMinutes(90), drafts[0].EstimatedDuration); // "finish" heuristic
        Assert.Equal("Email the recommendation request to Ms. Rivera", drafts[1].Title);
        Assert.Equal(TimeSpan.FromMinutes(10), drafts[1].EstimatedDuration); // "email" heuristic
        Assert.Null(drafts[1].Deadline);
        Assert.Equal("from your message", drafts[0].SourceDescription);
    }

    [Fact]
    public async Task ExtractTasks_MatchesKnownProjectNames()
    {
        var deca = Project.Create("DECA", ProjectPalette.Colors[0], Now);
        _projects.Add(deca);

        var drafts = (await _provider.ExtractTasksAsync("Practice the DECA role-play", Context(), TestContext.Current.CancellationToken)).Drafts;

        Assert.Equal(deca.Id, Assert.Single(drafts).ProjectId);
    }

    [Fact]
    public async Task AnswerQuestion_CitesOnlyTheActiveProjectsResources()
    {
        var admissions = Project.Create("College Admissions", ProjectPalette.Colors[0], Now);
        var deca = Project.Create("DECA", ProjectPalette.Colors[1], Now);
        _projects.Add(admissions);
        _projects.Add(deca);
        var admissionsFile = ProjectFile.Create(admissions.Id, "Metric Proof", null, Now);
        var decaFile = ProjectFile.Create(deca.Id, "Event Prep", null, Now);
        _files.Add(admissionsFile);
        _files.Add(decaFile);

        var note = Resource.CreateNote(
            admissionsFile.Id, "Leadership metrics", "Led three DECA teams; 120 volunteer hours.", Now);
        _resources.Add(note);
        _resources.SetIndexText(note.Id, "Leadership metrics\nLed three DECA teams; 120 volunteer hours.");
        var decoy = Resource.CreateNote(decaFile.Id, "Leadership drills", "Other project leadership notes.", Now);
        _resources.Add(decoy);
        _resources.SetIndexText(decoy.Id, "Leadership drills\nOther project leadership notes.");

        var result = await _provider.AnswerQuestionAsync(admissions.Id, "What leadership metrics do I have?", TestContext.Current.CancellationToken);

        var citation = Assert.Single(result.Citations);
        Assert.Equal(note.Id, citation.Id);
        Assert.Contains("Leadership metrics", result.AnswerText);
        Assert.Contains("Led three DECA teams", result.AnswerText);
    }

    [Fact]
    public async Task AnswerQuestion_WithoutMatches_SaysSoAndCitesNothing()
    {
        var project = Project.Create("Empty", ProjectPalette.Colors[0], Now);
        _projects.Add(project);

        var result = await _provider.AnswerQuestionAsync(project.Id, "What about quantum physics?", TestContext.Current.CancellationToken);

        Assert.Empty(result.Citations);
        Assert.Contains("couldn't find anything", result.AnswerText);
    }

    [Fact]
    public async Task Provider_IsDeterministic()
    {
        const string message = "Draft the essay outline before Sunday and review economics for 45 min";
        var first = (await _provider.ExtractTasksAsync(message, Context(), TestContext.Current.CancellationToken)).Drafts;
        var second = (await _provider.ExtractTasksAsync(message, Context(), TestContext.Current.CancellationToken)).Drafts;

        Assert.Equal(
            first.Select(d => (d.Title, d.EstimatedDuration, d.Deadline)),
            second.Select(d => (d.Title, d.EstimatedDuration, d.Deadline)));
    }

    private (Project Project, ProjectFile File) PassageProject()
    {
        var project = Project.Create("Gala", ProjectPalette.Colors[0], Now);
        _projects.Add(project);
        var file = ProjectFile.Create(project.Id, "Planning", null, Now);
        _files.Add(file);
        return (project, file);
    }

    /// <summary>A note indexed the way the app indexes notes, added a minute after the last.</summary>
    private Resource IndexedNote(ProjectFile file, string title, string content, int minute)
    {
        var note = Resource.CreateNote(file.Id, title, content, Now.AddMinutes(minute));
        _resources.Add(note);
        _resources.SetIndexText(note.Id, $"{title}\n{content}");
        return note;
    }

    private Task<ProjectAnswerResult> AnswerPassage(
        Resource anchor, string passage, string question, ProjectId projectId)
        => _provider.AnswerPassageAsync(
            anchor, passage, question, Context(projectId), TestContext.Current.CancellationToken);

    /// <summary>
    /// The second note matches one question term and four passage terms; the first matches
    /// both question terms and no passage term. Counting the terms together would put the
    /// second first.
    /// </summary>
    [Fact]
    public async Task AnswerPassage_RanksByTheQuestionsTerms()
    {
        var (project, file) = PassageProject();
        var anchor = IndexedNote(file, "Anchor", "Plain words only.", 0);
        var both = IndexedNote(file, "Money plan", "budget timeline", 1);
        var passageHeavy = IndexedNote(file, "Event plan", "budget venue catering speakers schedule", 2);

        var result = await AnswerPassage(
            anchor, "venue catering speakers schedule", "budget timeline?", project.Id);

        Assert.Equal([both.Id, passageHeavy.Id], result.Citations.Select(c => c.Id));
    }

    [Fact]
    public async Task AnswerPassage_DoesNotCiteAResourceMatchedOnlyByThePassage()
    {
        var (project, file) = PassageProject();
        var anchor = IndexedNote(file, "Anchor", "Plain words only.", 0);
        var budget = IndexedNote(file, "Money plan", "budget", 1);
        IndexedNote(file, "Venue notes", "venue", 2);

        var result = await AnswerPassage(anchor, "venue", "budget?", project.Id);

        Assert.Equal([budget.Id], result.Citations.Select(c => c.Id));
    }

    /// <summary>
    /// Both notes match the question once. The passage decides the order — each way round,
    /// so the order is not simply the order the notes were added.
    /// </summary>
    [Theory]
    [InlineData("catering", "Catering note", "Venue note")]
    [InlineData("venue", "Venue note", "Catering note")]
    public async Task AnswerPassage_BreaksAQuestionTieWithThePassagesTerms(
        string passage, string first, string second)
    {
        var (project, file) = PassageProject();
        var anchor = IndexedNote(file, "Anchor", "Plain words only.", 0);
        IndexedNote(file, "Venue note", "budget venue", 1);
        IndexedNote(file, "Catering note", "budget catering", 2);

        var result = await AnswerPassage(anchor, passage, "budget?", project.Id);

        Assert.Equal([first, second], result.Citations.Select(c => c.Title));
    }

    [Fact]
    public async Task AnswerPassage_NeverCitesTheAnchorNote()
    {
        var (project, file) = PassageProject();
        var anchor = IndexedNote(file, "Budget anchor", "The budget covers venue and catering.", 0);
        var other = IndexedNote(file, "Money plan", "budget", 1);

        var result = await AnswerPassage(anchor, "venue and catering", "budget?", project.Id);

        Assert.Equal([other.Id], result.Citations.Select(c => c.Id));
        Assert.DoesNotContain("Budget anchor", result.AnswerText);
        Assert.Contains("Money plan", result.AnswerText);
    }

    /// <summary>
    /// The passage matches another note, and the question matches only the anchor itself:
    /// with nothing the question finds, the answer is the plain no-match sentence.
    /// </summary>
    [Fact]
    public async Task AnswerPassage_WithNoQuestionMatch_GivesTheNoMatchSentence()
    {
        var (project, file) = PassageProject();
        var anchor = IndexedNote(file, "Budget anchor", "The budget covers venue and catering.", 0);
        IndexedNote(file, "Venue notes", "venue", 1);

        var result = await AnswerPassage(anchor, "venue", "budget?", project.Id);
        var plain = await _provider.AnswerQuestionAsync(
            project.Id, "quantum?", TestContext.Current.CancellationToken);

        Assert.Empty(result.Citations);
        Assert.Equal(plain.AnswerText, result.AnswerText);
        Assert.Contains("couldn't find anything", result.AnswerText);
    }

    public void Dispose() => _database.Dispose();
}
