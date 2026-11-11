using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;

namespace BeBoosted.Application.Calendar;

public interface ISessionNoteRepository
{
    /// <summary>One note per (block, occurrence date); a second upsert replaces the first.</summary>
    void Upsert(SessionNote note);

    /// <summary>Deletes exactly that one note; does nothing when absent.</summary>
    void Remove(CalendarBlockId blockId, DateOnly occurrenceDate);

    SessionNote? Get(CalendarBlockId blockId, DateOnly occurrenceDate);

    IReadOnlyList<SessionNote> GetForBlock(CalendarBlockId blockId);

    /// <summary>Notes on every block of the task.</summary>
    IReadOnlyList<SessionNote> GetForTask(TaskId taskId);
}
