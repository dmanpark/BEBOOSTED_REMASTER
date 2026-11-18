using BeBoosted.Domain;
using BeBoosted.Domain.Ai;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Ai;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Ai;

/// <summary>
/// The anchored half of the provenance repository: an answer's passage anchor round-trips,
/// a note's annotations come back in reading order with their review flag and citations,
/// and removing an annotation — directly, or by deleting its note — leaves no row behind.
/// </summary>
public sealed class SqliteAiProvenanceRepositoryTests : IDisposable
{
    private readonly ResourceGroupFixture _fixture = new();
    private readonly SqliteAiProvenanceRepository _repository;

    public SqliteAiProvenanceRepositoryTests()
        => _repository = new SqliteAiProvenanceRepository(_fixture.Database.Factory);

    [Fact]
    public void AnAnchoredAnswer_RoundTripsItsPassageAnchor()
    {
        var note = Note("Leadership", "I led three DECA teams to state.");
        var anchor = new PassageAnchor(note.Id, "three DECA teams", 6);
        var answer = Ask(anchor, _fixture.Now);

        var stored = _repository.GetAnswerByProvenance(answer.ProvenanceId);

        Assert.NotNull(stored);
        Assert.Equal(anchor, stored.Anchor);
        Assert.Equal(answer, stored);
        Assert.Equal(answer, Assert.Single(_repository.GetAnswersForProject(_fixture.Project.Id)));
    }

    [Fact]
    public void AnUnanchoredAnswer_ComesBackWithoutAnAnchor()
    {
        var answer = AskUnanchored(Note("Leadership", "Led three DECA teams."));

        var stored = _repository.GetAnswerByProvenance(answer.ProvenanceId);

        Assert.NotNull(stored);
        Assert.Null(stored.Anchor);
        Assert.Equal(answer, stored);
    }

    /// <summary>
    /// Inserted out of reading order so that neither insertion order nor creation time alone
    /// produces the expected sequence: offset first, then creation time for equal offsets.
    /// </summary>
    [Fact]
    public void GetAnnotations_OrdersByOffsetThenCreationTime()
    {
        var note = Note("Essay", "One two three four five six seven eight nine ten eleven twelve.");
        var late = Ask(new PassageAnchor(note.Id, "nine ten", 40), _fixture.Now);
        var secondAtEight = Ask(new PassageAnchor(note.Id, "three", 8), _fixture.Now.AddMinutes(2));
        var firstAtEight = Ask(new PassageAnchor(note.Id, "three", 8), _fixture.Now.AddMinutes(1));

        var annotations = _repository.GetAnnotations(note.Id);

        Assert.Equal(
            [firstAtEight.Id, secondAtEight.Id, late.Id],
            annotations.Select(annotation => annotation.Answer.Id));
        Assert.Equal(firstAtEight, annotations[0].Answer);
    }

    [Fact]
    public void GetAnnotations_NeedsReviewFollowsTheProvenance()
    {
        var note = Note("Essay", "Led three DECA teams.");
        var flagged = Ask(new PassageAnchor(note.Id, "Led", 0), _fixture.Now);
        var clean = Ask(new PassageAnchor(note.Id, "DECA", 10), _fixture.Now);
        var record = _repository.GetById(flagged.ProvenanceId);
        Assert.NotNull(record);
        record.MarkNeedsReview();
        _repository.Update(record);

        var annotations = _repository.GetAnnotations(note.Id);

        Assert.Equal([(flagged.Id, true), (clean.Id, false)],
            annotations.Select(annotation => (annotation.Answer.Id, annotation.NeedsReview)));
    }

    [Fact]
    public void GetAnnotations_CitationsExcludeTheAnchorAndKeepTheOthers()
    {
        var note = Note("Essay", "Led three DECA teams.");
        var awards = Note("Awards", "State finalist.");
        var resume = Note("Résumé", "DECA chapter president.");
        Ask(new PassageAnchor(note.Id, "DECA", 10), _fixture.Now, awards.Id, resume.Id);

        var annotation = Assert.Single(_repository.GetAnnotations(note.Id));

        Assert.Equal(
            new[] { awards.Id, resume.Id }.OrderBy(id => id.Value),
            annotation.Citations.OrderBy(id => id.Value));
    }

    [Fact]
    public void GetAnnotations_ExcludesOtherNotesAnnotationsAndUnanchoredAnswers()
    {
        var note = Note("Essay", "Led three DECA teams.");
        var other = Note("Awards", "State finalist.");
        var mine = Ask(new PassageAnchor(note.Id, "DECA", 10), _fixture.Now);
        Ask(new PassageAnchor(other.Id, "State", 0), _fixture.Now, note.Id);
        AskUnanchored(note);

        var annotation = Assert.Single(_repository.GetAnnotations(note.Id));

        Assert.Equal(mine.Id, annotation.Answer.Id);
    }

    [Fact]
    public void GetAnnotations_ForAnUnknownResource_IsEmpty()
    {
        var note = Note("Essay", "Led three DECA teams.");
        Ask(new PassageAnchor(note.Id, "DECA", 10), _fixture.Now);

        Assert.Empty(_repository.GetAnnotations(ResourceId.New()));
    }

    [Fact]
    public void DeletingTheAnchorNote_RemovesAnswerProvenanceAndSources()
    {
        var note = Note("Essay", "Led three DECA teams.");
        var awards = Note("Awards", "State finalist.");
        var answer = Ask(new PassageAnchor(note.Id, "DECA", 10), _fixture.Now, awards.Id);

        _fixture.Resources.Delete(note.Id);

        AssertNoRowsFor(answer);
    }

    /// <summary>
    /// Remove deletes the provenance; the FKs cascade the answer and its sources, and the
    /// trigger then fires for the cascaded answer on a provenance row that is already gone.
    /// </summary>
    [Fact]
    public void RemovingAnAnnotation_CompletesAndLeavesNoRows()
    {
        var note = Note("Essay", "Led three DECA teams.");
        var awards = Note("Awards", "State finalist.");
        var answer = Ask(new PassageAnchor(note.Id, "DECA", 10), _fixture.Now, awards.Id);

        var thrown = Record.Exception(() => _repository.Delete(answer.ProvenanceId));

        Assert.Null(thrown);
        AssertNoRowsFor(answer);
        Assert.Empty(_repository.GetAnnotations(note.Id));
    }

    [Fact]
    public void Delete_OfAnUnknownId_LeavesEveryOtherRow()
    {
        var note = Note("Essay", "Led three DECA teams.");
        var annotation = Ask(new PassageAnchor(note.Id, "DECA", 10), _fixture.Now);
        var chat = AskUnanchored(note);

        _repository.Delete(AiProvenanceId.New());

        Assert.NotNull(_repository.GetById(annotation.ProvenanceId));
        Assert.NotNull(_repository.GetById(chat.ProvenanceId));
        Assert.Equal(2, _repository.GetAnswersForProject(_fixture.Project.Id).Count);
        Assert.Equal(2L, Count("SELECT COUNT(*) FROM ai_provenance_sources;"));
    }

    private Resource Note(string title, string content)
    {
        var note = Resource.CreateNote(_fixture.File.Id, title, content, _fixture.Now);
        _fixture.Resources.Add(note);
        return note;
    }

    private AiAnswer Ask(PassageAnchor anchor, DateTimeOffset createdAt, params ResourceId[] cited)
    {
        var provenance = AiProvenance.Create(
            AiOperationKind.ProjectAnswer, [anchor.ResourceId, .. cited], createdAt);
        _repository.Add(provenance);
        var answer = new AiAnswer(
            Guid.NewGuid(), provenance.Id, _fixture.Project.Id, "What does this mean?", "It means this.",
            createdAt, anchor);
        _repository.AddAnswer(answer);
        return answer;
    }

    private AiAnswer AskUnanchored(Resource cited)
    {
        var provenance = AiProvenance.Create(AiOperationKind.ProjectAnswer, [cited.Id], _fixture.Now);
        _repository.Add(provenance);
        var answer = new AiAnswer(
            Guid.NewGuid(), provenance.Id, _fixture.Project.Id, "What did I lead?", "Three DECA teams.",
            _fixture.Now);
        _repository.AddAnswer(answer);
        return answer;
    }

    private void AssertNoRowsFor(AiAnswer answer)
    {
        Assert.Equal(0L, Count($"SELECT COUNT(*) FROM ai_answers WHERE id = '{answer.Id}';"));
        Assert.Equal(0L, Count($"SELECT COUNT(*) FROM ai_provenance WHERE id = '{answer.ProvenanceId}';"));
        Assert.Equal(
            0L, Count($"SELECT COUNT(*) FROM ai_provenance_sources WHERE provenance_id = '{answer.ProvenanceId}';"));
    }

    private long Count(string sql)
    {
        using var connection = _fixture.Database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)(command.ExecuteScalar() ?? 0L);
    }

    public void Dispose() => _fixture.Dispose();
}
