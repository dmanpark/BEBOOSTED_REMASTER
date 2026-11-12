using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Ai;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Application.Ai;

/// <summary>Marks AI-derived items Needs review when their sources change or disappear.</summary>
public interface IProvenanceInvalidator
{
    void InvalidateForResource(ResourceId resourceId);
}

/// <summary>How the AI's proposed tasks were handled, per the task-capture permission.</summary>
public sealed record TaskExtractionOutcome(
    IReadOnlyList<ExtractedTaskDraft> Drafts,
    bool AddedAutomatically,
    IReadOnlyList<TaskItem> AddedTasks,
    string? DegradedNotice = null);

/// <summary>A persisted project answer plus its exact citations.</summary>
public sealed record ProjectAnswerOutcome(
    AiAnswer Answer,
    IReadOnlyList<Resource> Citations,
    bool NeedsReview);

/// <summary>Ties a resource back to the AI items derived from it (the provenance panel).</summary>
public sealed record ResourceDerivation(string Kind, string Title, bool NeedsReview);

/// <summary>
/// AI use cases on top of the provider port: reviewed (or auto-labeled) task capture,
/// project-scoped Q&amp;A with citations, and provenance bookkeeping/invalidation.
/// </summary>
public sealed class AiService(
    IAiProvider provider,
    IAiProvenanceRepository provenance,
    ITaskRepository tasks,
    AiPermissionSettings permissions,
    IClock clock) : IProvenanceInvalidator
{
    /// <param name="dismissed">
    /// Attributes the user removed from the composer's hints. They are cleared from every
    /// draft here, before auto-add can save one, so the reviewed drafts and the auto-added
    /// tasks are always the same. A dismissed project means "not from the text", so the
    /// draft falls back to the scoped project (none when unscoped).
    /// </param>
    public async Task<TaskExtractionOutcome> ExtractTasksAsync(
        string message,
        AiContext context,
        CancellationToken cancellationToken = default,
        IReadOnlySet<CaptureHintKind>? dismissed = null)
    {
        var result = await provider.ExtractTasksAsync(message, context, cancellationToken);
        var drafts = dismissed is { Count: > 0 }
            ? result.Drafts.Select(draft => WithoutDismissed(draft, dismissed, context)).ToList()
            : result.Drafts;
        if (drafts.Count == 0
            || permissions.TaskCapture == TaskCapturePermission.ReviewBeforeAdding)
        {
            return new TaskExtractionOutcome(
                drafts, AddedAutomatically: false, [], result.DegradedNotice);
        }

        // Auto-add is allowed, but every task keeps its AI origin and provenance.
        var added = AcceptDrafts(drafts);
        return new TaskExtractionOutcome(
            drafts, AddedAutomatically: true, added, result.DegradedNotice);
    }

    private static ExtractedTaskDraft WithoutDismissed(
        ExtractedTaskDraft draft, IReadOnlySet<CaptureHintKind> dismissed, AiContext context)
        => draft with
        {
            Deadline = dismissed.Contains(CaptureHintKind.Deadline) ? null : draft.Deadline,
            EstimatedDuration = dismissed.Contains(CaptureHintKind.Duration) ? null : draft.EstimatedDuration,
            ProjectId = dismissed.Contains(CaptureHintKind.Project) ? context.ActiveProjectId : draft.ProjectId,
        };

    /// <summary>Creates reviewed (or auto-added) tasks with AI origin and shared provenance.</summary>
    public IReadOnlyList<TaskItem> AcceptDrafts(IReadOnlyList<ExtractedTaskDraft> drafts)
    {
        if (drafts.Count == 0)
        {
            return [];
        }

        var record = AiProvenance.Create(AiOperationKind.TaskExtraction, [], clock.Now);
        provenance.Add(record);

        var added = new List<TaskItem>(drafts.Count);
        foreach (var draft in drafts)
        {
            var task = TaskItem.Create(
                draft.Title,
                clock.Now,
                TaskOrigin.Ai,
                estimatedDuration: draft.EstimatedDuration,
                deadline: draft.Deadline,
                projectId: draft.ProjectId,
                provenanceId: record.Id);
            tasks.Add(task);
            added.Add(task);
        }

        return added;
    }

    public async Task<ProjectAnswerOutcome> AskProjectAsync(
        ProjectId projectId, string question, CancellationToken cancellationToken = default)
    {
        var result = await provider.AnswerQuestionAsync(projectId, question, cancellationToken);
        var record = AiProvenance.Create(
            AiOperationKind.ProjectAnswer, result.Citations.Select(c => c.Id), clock.Now);
        provenance.Add(record);
        var answer = new AiAnswer(
            Guid.NewGuid(), record.Id, projectId, question.Trim(), result.AnswerText, clock.Now);
        provenance.AddAnswer(answer);
        return new ProjectAnswerOutcome(answer, result.Citations, NeedsReview: false);
    }

    /// <summary>The longest passage a margin question can be anchored to.</summary>
    private const int MaxPassageLength = 1000;

    /// <summary>
    /// Asks about a passage of a note and keeps the answer beside it. The note is the one the
    /// caller rendered, and <paramref name="offset"/> indexes the text the user saw, so the
    /// note is not reloaded. The note is the first source, which is what flags the answer
    /// Needs review when the note changes; the provenance and the anchored answer are written
    /// together or not at all.
    /// </summary>
    public async Task<Annotation> AskAboutPassageAsync(
        ProjectId projectId,
        Resource note,
        string passage,
        int offset,
        string question,
        CancellationToken cancellationToken = default)
    {
        if (note.Kind != ResourceKind.Note)
        {
            throw new ArgumentException("Only a note's passages can be asked about.", nameof(note));
        }

        var trimmedQuestion = question.Trim();
        if (trimmedQuestion.Length == 0)
        {
            throw new ArgumentException("The question is blank.", nameof(question));
        }

        var leading = passage.Length - passage.TrimStart().Length;
        var text = passage.Trim();
        if (text.Length == 0)
        {
            throw new ArgumentException("The passage is blank.", nameof(passage));
        }

        if (text.Length > MaxPassageLength)
        {
            throw new DomainException("Select a shorter passage — up to 1,000 characters.");
        }

        var content = note.Content ?? string.Empty;
        if (offset < 0
            || (long)offset + leading + text.Length > content.Length
            || !content.AsSpan(offset + leading, text.Length).SequenceEqual(text))
        {
            throw new ArgumentException("The passage is not at that offset in the note.", nameof(offset));
        }

        var anchor = new PassageAnchor(note.Id, text, offset + leading);
        var result = await provider.AnswerPassageAsync(
            note, text, trimmedQuestion, new AiContext(projectId, clock.Today), cancellationToken);
        var citations = result.Citations
            .Select(citation => citation.Id)
            .Where(id => id != note.Id)
            .Distinct()
            .ToList();
        var record = AiProvenance.Create(AiOperationKind.ProjectAnswer, [note.Id, .. citations], clock.Now);
        var answer = new AiAnswer(
            Guid.NewGuid(), record.Id, projectId, trimmedQuestion, result.AnswerText, clock.Now, anchor);
        provenance.AddWithAnswer(record, answer);
        return new Annotation(answer, NeedsReview: false, citations);
    }

    /// <summary>
    /// The answers anchored to a note, ordered by anchor offset, then creation time, each with
    /// its Needs-review flag and the resources it cites other than the note.
    /// </summary>
    public IReadOnlyList<Annotation> GetAnnotations(ResourceId noteId) => provenance.GetAnnotations(noteId);

    /// <summary>
    /// Removes an annotation: its provenance goes, and with it the answer and its sources.
    /// </summary>
    public void RemoveAnnotation(AiProvenanceId provenanceId) => provenance.Delete(provenanceId);

    /// <summary>A source changed or was removed: everything derived from it needs review.</summary>
    public void InvalidateForResource(ResourceId resourceId)
    {
        foreach (var record in provenance.GetBySourceResource(resourceId))
        {
            if (!record.NeedsReview)
            {
                record.MarkNeedsReview();
                provenance.Update(record);
            }
        }
    }

    /// <summary>Whether a task's provenance is flagged Needs review.</summary>
    public bool TaskNeedsReview(TaskItem task)
        => task.ProvenanceId is { } id && provenance.GetById(id)?.NeedsReview == true;

    /// <summary>Tasks and answers derived from the given resource, for the File provenance panel.</summary>
    public IReadOnlyList<ResourceDerivation> GetDerivations(ResourceId resourceId)
    {
        var derivations = new List<ResourceDerivation>();
        foreach (var record in provenance.GetBySourceResource(resourceId))
        {
            // An answer anchored to this resource shows beside its passage; listing it here
            // too would duplicate it, under a "Cited in" line that misnames it.
            if (provenance.GetAnswerByProvenance(record.Id) is { } answer
                && answer.Anchor?.ResourceId != resourceId)
            {
                derivations.Add(new ResourceDerivation(
                    "CHAT", $"Cited in “{answer.Question}”", record.NeedsReview));
            }

            foreach (var task in tasks.GetAll().Where(t => t.ProvenanceId == record.Id))
            {
                derivations.Add(new ResourceDerivation(
                    "TASK", $"Used by “{task.Title}”", record.NeedsReview));
            }
        }

        return derivations;
    }
}
