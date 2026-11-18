using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;

namespace BeBoosted.Application.Calendar;

public interface ISessionOutcomeLedger
{
    void Upsert(SessionOutcomeRecord record);

    void Remove(CalendarBlockId blockId, DateOnly occurrenceDate);

    IReadOnlyList<SessionOutcomeRecord> GetForTask(TaskId taskId);

    /// <summary>A null project ID selects outcomes for tasks that have no project.</summary>
    IReadOnlyList<SessionOutcomeRecord> GetForProject(ProjectId? projectId);

    IReadOnlyList<SessionOutcomeRecord> GetBetween(DateOnly from, DateOnly to);
}
