using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Tasks;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Application.Projects;

/// <summary>
/// A project's sections and their items, a task's link to an item, the Board cards attached to
/// an item, and an item's evidence from the session ledger. An item's status changes only through <see cref="SetItemStatus"/>;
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
    ILogEntryRepository logs,
    IResourceRepository resources,
    IProjectFileRepository files,
    IItemAttachmentRepository attachments)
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

    /// <summary>
    /// Saves an entry's date, title, result and note together, validated as a new entry's are
    /// (a title, a finite result; a blank note stores none). A refusal writes nothing.
    /// </summary>
    public LogEntry UpdateLogEntry(
        LogEntryId id, DateOnly loggedOn, string title, double? result, string? note)
    {
        var entry = RequireEntry(id);
        var now = clock.Now;
        entry.Rename(title, now);
        entry.SetResult(result, now);
        entry.SetLoggedOn(loggedOn, now);
        entry.SetNote(note, now);
        logs.Update(entry);
        return entry;
    }

    /// <summary>Deletes the one entry; nothing else goes with it.</summary>
    public void DeleteLogEntry(LogEntryId id) => logs.Delete(RequireEntry(id).Id);

    private LogEntry RequireEntry(LogEntryId id)
        => logs.GetById(id) ?? throw new DomainException("That entry no longer exists.");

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

    // ---- Attached cards ----

    /// <summary>The item's attached cards, in the order it shows them.</summary>
    public IReadOnlyList<AttachedCard> GetAttachedCards(SectionItemId itemId)
        => [.. attachments.GetForItem(itemId)
            .Select(attachment => resources.GetById(attachment.ResourceId))
            .OfType<Resource>()
            .Select(AttachedCard.From)];

    /// <summary>
    /// For the Tracker's CARDS column: each item of the section with how many cards it has
    /// attached. Items with none are absent.
    /// </summary>
    public IReadOnlyDictionary<SectionItemId, int> GetAttachedCounts(ProjectSectionId sectionId)
    {
        var counts = new Dictionary<SectionItemId, int>();
        foreach (var item in items.GetForSection(sectionId))
        {
            var count = attachments.GetForItem(item.Id).Count;
            if (count > 0)
            {
                counts[item.Id] = count;
            }
        }

        return counts;
    }

    /// <summary>
    /// What Attach card offers for the item: the cards on its project's Board, from every File,
    /// in the Board's order (pinned first in pin order, then newest first), leaving out the
    /// cards already attached to it. A card already attached is never offered twice.
    /// </summary>
    public IReadOnlyList<AttachedCard> GetAttachableCards(SectionItemId itemId)
    {
        var projectId = ProjectOf(RequireItem(itemId));
        var attached = attachments.GetForItem(itemId).Select(a => a.ResourceId).ToHashSet();
        var cards = files.GetForProject(projectId)
            .SelectMany(file => resources.GetForFile(file.Id))
            .Where(card => !attached.Contains(card.Id))
            .ToList();
        return
        [
            .. cards.Where(c => c.PinnedAt is not null).OrderBy(c => c.PinnedAt).ThenBy(c => c.AddedAt)
                .Concat(cards.Where(c => c.PinnedAt is null).OrderByDescending(c => c.AddedAt))
                .Select(AttachedCard.From),
        ];
    }

    /// <summary>
    /// Attaches a card to the item, after the cards it already has. The card must be on the
    /// item's own project's Board: an attachment never crosses projects. Attaching a card the item
    /// already has writes nothing.
    /// </summary>
    public void AttachCard(SectionItemId itemId, ResourceId resourceId)
    {
        var projectId = ProjectOf(RequireItem(itemId));
        var card = resources.GetById(resourceId)
            ?? throw new DomainException("That resource no longer exists.");
        if (files.GetById(card.FileId)?.ProjectId != projectId)
        {
            throw new DomainException("A card can attach only to an item in its own project.");
        }

        // A card already attached writes nothing: the (item, card) pair is the table's key, and
        // the database's refusal of a second row must never reach the owner.
        var existing = attachments.GetForItem(itemId);
        if (existing.Any(a => a.ResourceId == resourceId))
        {
            return;
        }

        attachments.Add(new ItemAttachment(
            itemId, resourceId, existing.Count == 0 ? 0 : existing.Max(a => a.SortOrder) + 1));
    }

    /// <summary>Detaches a card from the item. The card itself stays on the Board.</summary>
    public void DetachCard(SectionItemId itemId, ResourceId resourceId)
        => attachments.Remove(RequireItem(itemId).Id, resourceId);

    /// <summary>
    /// For a File move's confirmation: how many of the File's cards are attached to items in
    /// its project, each counted once. Those are the cards the move would detach.
    /// </summary>
    public int CountAttachedCards(ProjectFileId fileId)
    {
        var file = files.GetById(fileId) ?? throw new DomainException("That file no longer exists.");
        var cards = resources.GetForFile(fileId).Select(r => r.Id).ToHashSet();
        return sections.GetForProject(file.ProjectId)
            .SelectMany(section => items.GetForSection(section.Id))
            .SelectMany(item => attachments.GetForItem(item.Id))
            .Select(a => a.ResourceId)
            .Where(cards.Contains)
            .Distinct()
            .Count();
    }

    private ProjectId ProjectOf(SectionItem item)
        => (sections.GetById(item.SectionId) ?? throw new DomainException("That item no longer exists.")).ProjectId;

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
/// A Board card as an item shows it attached (the item panel's ATTACHED, a Sequence step's chip, the
/// Desk's MATERIALS) or offers it under Attach card: its display title, its kind, and a document's
/// extension in capitals (<c>PDF</c>), as the Board's own card reads them.
/// </summary>
public sealed record AttachedCard(
    ResourceId Id, ProjectFileId FileId, ResourceKind Kind, string Title, string? Extension)
{
    public static AttachedCard From(Resource card)
        => new(
            card.Id, card.FileId, card.Kind, card.DisplayTitle,
            card.Kind == ResourceKind.Document
                && Path.GetExtension(card.OriginalFileName ?? string.Empty).TrimStart('.') is { Length: > 0 } extension
                    ? extension.ToUpperInvariant()
                    : null);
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
