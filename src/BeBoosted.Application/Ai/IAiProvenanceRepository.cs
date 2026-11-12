using BeBoosted.Domain;
using BeBoosted.Domain.Ai;

namespace BeBoosted.Application.Ai;

public interface IAiProvenanceRepository
{
    void Add(AiProvenance provenance);

    void Update(AiProvenance provenance);

    AiProvenance? GetById(AiProvenanceId id);

    /// <summary>Provenance records that used the given resource as a source.</summary>
    IReadOnlyList<AiProvenance> GetBySourceResource(ResourceId resourceId);

    void AddAnswer(AiAnswer answer);

    /// <summary>
    /// Adds the provenance record and its answer together: both are written, or neither is.
    /// </summary>
    void AddWithAnswer(AiProvenance provenance, AiAnswer answer);

    IReadOnlyList<AiAnswer> GetAnswersForProject(ProjectId projectId);

    AiAnswer? GetAnswerByProvenance(AiProvenanceId provenanceId);

    /// <summary>
    /// The answers anchored to the given resource, ordered by anchor offset, then creation
    /// time. Unanchored answers are never returned.
    /// </summary>
    IReadOnlyList<Annotation> GetAnnotations(ResourceId resourceId);

    /// <summary>
    /// Deletes the provenance record, and with it its answer and sources. Deleting an id that
    /// does not exist does nothing.
    /// </summary>
    void Delete(AiProvenanceId id);
}
