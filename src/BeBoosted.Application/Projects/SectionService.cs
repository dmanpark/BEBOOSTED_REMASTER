using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Application.Projects;

/// <summary>
/// A project's sections and their items, a task's link to an item, and an item's evidence
/// from the session ledger. An item's status changes only through <see cref="SetItemStatus"/>;
/// nothing here changes it on the owner's behalf.
/// </summary>
public sealed class SectionService(
    IProjectRepository projects,
    IProjectSectionRepository sections,
    ISectionItemRepository items,
    ITaskRepository tasks,
    ICalendarBlockRepository blocks,
    ISessionOutcomeLedger ledger,
    IClock clock,
    ILogEntryRepository logs)
{
    // ---- Sections ----

    /// <summary>A project's sections in display order.</summary>
    public IReadOnlyList<ProjectSection> GetSections(ProjectId projectId) => sections.GetForProject(projectId);

    /// <summary>
    /// A new section goes after the project's last one. A Log also takes its result's unit and
    /// direction (<paramref name="resultUnit"/>, <paramref name="higherIsBetter"/>), written in the same row.
    /// </summary>
    public ProjectSection CreateSection(
        ProjectId projectId, SectionKind kind, string title, string? numberLabel, string? resultUnit = null,
        bool higherIsBetter = true)
    {
        if (projects.GetById(projectId) is null)
        {
            throw new DomainException("That project no longer exists.");
        }

        var existing = sections.GetForProject(projectId);
        var section = ProjectSection.Create(
            projectId, kind, title, numberLabel, existing.Count == 0 ? 0 : existing.Max(s => s.SortOrder) + 1,
            clock.Now);
        if (kind == SectionKind.Log)
        {
            section.SetResultFormat(resultUnit, higherIsBetter, clock.Now);
        }

        sections.Add(section);
        return section;
    }

    public ProjectSection RenameSection(ProjectSectionId id, string title)
    {
        var section = RequireSection(id);
        section.Rename(title, clock.Now);
        sections.Update(section);
        return section;
    }

    public ProjectSection SetSectionNumberLabel(ProjectSectionId id, string? numberLabel)
    {
        var section = RequireSection(id);
        section.SetNumberLabel(numberLabel, clock.Now);
        sections.Update(section);
        return section;
    }

    /// <summary>
    /// Moves the section to <paramref name="toIndex"/> among its project's sections (clamped to
    /// the ends), renumbers them densely, and writes the ones whose number changed in one unit.
    /// </summary>
    public void MoveSection(ProjectSectionId id, int toIndex)
    {
        var section = RequireSection(id);
        var ordered = sections.GetForProject(section.ProjectId).ToList();
        var changed = Reordered(ordered, s => s.Id == id, toIndex, s => s.SortOrder, (s, order, now) => s.Reorder(order, now));
        sections.SaveOrder(changed);
    }

    /// <summary>
    /// Deletes the section with one row delete. The database does the rest in that same
    /// statement: its items go (ON DELETE CASCADE) and tasks linked to them are unlinked
    /// (ON DELETE SET NULL), with nothing else about those tasks changed. Files, groups and
    /// resources (the Board's cards) are never touched.
    /// </summary>
    public void DeleteSection(ProjectSectionId id) => sections.Delete(RequireSection(id).Id);

    /// <summary>A Log's result label ("Failure load"), unit ("kg") and direction, written together; blanks clear.</summary>
    public ProjectSection SetSectionLogFormat(
        ProjectSectionId id, string? numberLabel, string? resultUnit, bool higherIsBetter)
    {
        var section = RequireSection(id);
        var now = clock.Now;
        section.SetNumberLabel(numberLabel, now);
        section.SetResultFormat(resultUnit, higherIsBetter, now);
        sections.Update(section);
        return section;
    }

    // ---- Log entries ----

    /// <summary>A Log's entries, newest first.</summary>
    public IReadOnlyList<LogEntry> GetLogEntries(ProjectSectionId sectionId) => logs.GetForSection(sectionId);

    /// <summary>Adds a dated entry to a Log. Only a Log holds entries; the result and note are optional.</summary>
    public LogEntry AddLogEntry(
        ProjectSectionId sectionId, DateOnly loggedOn, string title, double? result, string? note)
    {
        if (RequireSection(sectionId).Kind != SectionKind.Log)
        {
            throw new DomainException("Only a Log holds entries.");
        }

        var entry = LogEntry.Create(sectionId, loggedOn, title, result, note, clock.Now);
        logs.Add(entry);
        return entry;
    }

    // ---- Items ----

    /// <summary>A section's items in display order.</summary>
    public IReadOnlyList<SectionItem> GetItems(ProjectSectionId sectionId) => items.GetForSection(sectionId);

    /// <summary>A new item goes after the section's last one, as Planned. Only Trackers and Sequences hold items.</summary>
    public SectionItem CreateItem(ProjectSectionId sectionId, string title)
    {
        var section = RequireSection(sectionId);
        if (section.Kind is not (SectionKind.Tracker or SectionKind.Sequence))
        {
            throw new DomainException("Only a Tracker or a Sequence holds items.");
        }

        var existing = items.GetForSection(sectionId);
        var item = SectionItem.Create(
            sectionId, title, existing.Count == 0 ? 0 : existing.Max(i => i.SortOrder) + 1, clock.Now);
        items.Add(item);
        return item;
    }

    public SectionItem RenameItem(SectionItemId id, string title)
        => EditItem(id, (item, now) => item.Rename(title, now));

    /// <summary>The owner's own status change; the only way an item's status ever changes.</summary>
    public SectionItem SetItemStatus(SectionItemId id, ItemStatus status)
        => EditItem(id, (item, now) => item.SetStatus(status, now));

    public SectionItem SetItemNumber(SectionItemId id, double? number)
        => EditItem(id, (item, now) => item.SetNumber(number, now));

    public SectionItem SetItemSpec(SectionItemId id, string? spec)
        => EditItem(id, (item, now) => item.SetSpec(spec, now));

    /// <summary>
    /// Moves the item to <paramref name="toIndex"/> in its section (clamped to the ends),
    /// renumbers the items densely, and writes the ones whose number changed in one unit.
    /// </summary>
    public void MoveItem(SectionItemId id, int toIndex)
    {
        var item = RequireItem(id);
        var ordered = items.GetForSection(item.SectionId).ToList();
        var changed = Reordered(ordered, i => i.Id == id, toIndex, i => i.SortOrder, (i, order, now) => i.Reorder(order, now));
        items.SaveOrder(changed);
    }

    /// <summary>Deletes the item; the database unlinks its tasks (ON DELETE SET NULL) and keeps them.</summary>
    public void DeleteItem(SectionItemId id) => items.Delete(RequireItem(id).Id);

    // ---- A task's item ----

    /// <summary>
    /// Links the task to the item. The item must sit in a section of the task's own project, so
    /// a task with no project links to nothing. Linking to the item it already has writes nothing.
    /// </summary>
    public TaskItem LinkTaskToItem(TaskId taskId, SectionItemId itemId)
    {
        var task = RequireTask(taskId);
        var item = RequireItem(itemId);
        var section = sections.GetById(item.SectionId)
            ?? throw new DomainException("That item no longer exists.");
        if (task.ProjectId != section.ProjectId)
        {
            throw new DomainException("A task can link only to an item in its own project.");
        }

        if (task.SectionItemId == itemId)
        {
            return task;
        }

        task.LinkItem(itemId, clock.Now);
        tasks.Update(task);
        return task;
    }

    /// <summary>Clears the task's item; a task with none is left as it is.</summary>
    public TaskItem UnlinkTask(TaskId taskId)
    {
        var task = RequireTask(taskId);
        if (task.SectionItemId is null)
        {
            return task;
        }

        task.UnlinkItem(clock.Now);
        tasks.Update(task);
        return task;
    }

    // ---- The completion offer ----

    /// <summary>
    /// The one bridge from a task to its item's status, read after a completion has saved: the
    /// item to offer the owner, or null. Offered only when the task is completed and links to an
    /// item, no other open task links to that item, and the item is neither Done nor Dropped (a
    /// step, not checked). It reads and never writes: taking the offer is the owner's own
    /// <see cref="SetItemStatus"/>, and ignoring it changes nothing.
    /// </summary>
    public CompletionOffer? OfferFor(TaskId taskId)
    {
        if (tasks.GetById(taskId) is not { IsCompleted: true, SectionItemId: { } itemId } task
            || items.GetById(itemId) is not { Status: not (ItemStatus.Done or ItemStatus.Dropped) } item
            || sections.GetById(item.SectionId) is not { } section
            || tasks.GetOpen().Any(open => open.SectionItemId == itemId))
        {
            return null;
        }

        return new CompletionOffer(task.Id, task.Title, item.Id, item.Title, section.Kind);
    }

    // ---- Evidence ----

    /// <summary>
    /// The item's evidence: the Done rows in the session ledger of every task linked to it,
    /// counted, their planned minutes summed, and the latest date; and each linked task's own
    /// Done count against its one-off sessions. Needs more time and Didn't happen never count.
    /// </summary>
    public ItemEvidence GetEvidence(SectionItemId itemId)
    {
        RequireItem(itemId);
        var linked = tasks.GetAll().Where(t => t.SectionItemId == itemId).ToList();
        var done = new List<SessionOutcomeRecord>();
        var perTask = new List<LinkedTaskEvidence>(linked.Count);
        foreach (var task in linked)
        {
            var taskDone = DoneRows(task.Id);
            done.AddRange(taskDone);
            // The editor's "SESSION X OF N": N counts the one-off sessions only, resolved ones
            // included, whether or not a repeating schedule sits beside them, and the task's own
            // done count is taken among those same one-offs. A task whose only sessions repeat
            // has no such count, and every Done occurrence of it counts.
            var sessions = blocks.GetForTask(task.Id);
            var oneOffIds = sessions.Where(s => s.Recurrence is null).Select(s => s.Id).ToHashSet();
            int? planned = oneOffIds.Count == 0 && sessions.Count > 0 ? null : oneOffIds.Count;
            var sessionsDone = planned is null
                ? taskDone.Count
                : taskDone.Count(row => oneOffIds.Contains(row.BlockId));
            perTask.Add(new LinkedTaskEvidence(task.Id, task.Title, task.IsCompleted, sessionsDone, planned));
        }

        return new ItemEvidence(
            done.Count,
            done.Sum(row => row.PlannedMinutes),
            done.Count == 0 ? null : done.Max(row => row.OccurrenceDate),
            perTask);
    }

    /// <summary>
    /// For the Tracker's "last worked" column: each item of the section that has Done sessions
    /// through its linked tasks, with the latest of their dates. Items with none are absent.
    /// </summary>
    public IReadOnlyDictionary<SectionItemId, DateOnly> GetLastWorked(ProjectSectionId sectionId)
    {
        RequireSection(sectionId);
        var inSection = items.GetForSection(sectionId).Select(i => i.Id).ToHashSet();
        var lastWorked = new Dictionary<SectionItemId, DateOnly>();
        foreach (var task in tasks.GetAll())
        {
            if (task.SectionItemId is not { } itemId || !inSection.Contains(itemId))
            {
                continue;
            }

            var rows = DoneRows(task.Id);
            if (rows.Count == 0)
            {
                continue;
            }

            var latest = rows.Max(row => row.OccurrenceDate);
            if (!lastWorked.TryGetValue(itemId, out var known) || latest > known)
            {
                lastWorked[itemId] = latest;
            }
        }

        return lastWorked;
    }

    private List<SessionOutcomeRecord> DoneRows(TaskId taskId)
        => [.. ledger.GetForTask(taskId).Where(row => row.Outcome == BlockOutcome.Done)];

    private SectionItem EditItem(SectionItemId id, Action<SectionItem, DateTimeOffset> edit)
    {
        var item = RequireItem(id);
        edit(item, clock.Now);
        items.Update(item);
        return item;
    }

    /// <summary>
    /// Moves the one entry <paramref name="isMoved"/> picks to <paramref name="toIndex"/>
    /// (clamped), renumbers every entry by its position, and returns those whose number changed.
    /// </summary>
    private List<T> Reordered<T>(
        List<T> ordered, Func<T, bool> isMoved, int toIndex, Func<T, int> orderOf, Action<T, int, DateTimeOffset> reorder)
    {
        var index = ordered.FindIndex(entry => isMoved(entry));
        var moved = ordered[index];
        ordered.RemoveAt(index);
        ordered.Insert(Math.Clamp(toIndex, 0, ordered.Count), moved);
        var now = clock.Now;
        var changed = new List<T>();
        for (var position = 0; position < ordered.Count; position++)
        {
            if (orderOf(ordered[position]) != position)
            {
                reorder(ordered[position], position, now);
                changed.Add(ordered[position]);
            }
        }

        return changed;
    }

    private ProjectSection RequireSection(ProjectSectionId id)
        => sections.GetById(id) ?? throw new DomainException("That section no longer exists.");

    private SectionItem RequireItem(SectionItemId id)
        => items.GetById(id) ?? throw new DomainException("That item no longer exists.");

    private TaskItem RequireTask(TaskId id)
        => tasks.GetById(id) ?? throw new DomainException("That task no longer exists.");
}

/// <summary>
/// What <see cref="SectionService.OfferFor"/> offers after a task is completed: the task, and the
/// item (a Tracker item, or a Sequence step when <paramref name="Kind"/> says so) it would mark done.
/// </summary>
public sealed record CompletionOffer(
    TaskId TaskId,
    string TaskTitle,
    SectionItemId ItemId,
    string ItemTitle,
    SectionKind Kind);
