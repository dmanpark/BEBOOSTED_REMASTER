using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Settings;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Ai;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Tasks;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.Support;

/// <summary>
/// A protector that reports itself available and round-trips in memory. The shell
/// previously wired the real <c>UnavailableSecretProtector</c>, which made every
/// rendered Settings screenshot show the Claude option permanently disabled with
/// "Saving an API key isn't supported on this platform yet" - a state that never
/// occurs on the platform those screenshots are reviewed as a reference for. It
/// protects nothing: the value only has to survive a round trip inside one test.
/// </summary>
public sealed class ReversibleTestProtector : BeBoosted.Application.Abstractions.ISecretProtector
{
    public bool IsAvailable => true;

    public string Protect(string plaintext) => "test:" + plaintext;

    public string? TryUnprotect(string ciphertext)
        => ciphertext.StartsWith("test:", StringComparison.Ordinal) ? ciphertext[5..] : null;
}

public sealed class InMemorySettingsStore : ISettingsStore
{
    private readonly Dictionary<string, string> _values = [];

    public string? Get(string key) => _values.GetValueOrDefault(key);

    public void Set(string key, string value) => _values[key] = value;

    public void Remove(string key) => _values.Remove(key);
}

public sealed class InMemoryTaskRepository : ITaskRepository
{
    private readonly List<TaskItem> _tasks = [];

    public void Add(TaskItem task) => _tasks.Add(task);

    public void Update(TaskItem task)
    {
        var index = _tasks.FindIndex(t => t.Id == task.Id);
        if (index < 0)
        {
            throw new DomainException($"Task {task.Id} no longer exists.");
        }

        _tasks[index] = task;
    }

    /// <summary>Raised after a task is deleted, so a store can cascade as ON DELETE CASCADE does.</summary>
    public event Action<TaskId>? Deleted;

    public void Delete(TaskId id)
    {
        _tasks.RemoveAll(t => t.Id == id);
        Deleted?.Invoke(id);
    }

    /// <summary>
    /// tasks.section_item_id ON DELETE SET NULL: the item goes, the task keeps everything else,
    /// its modified time included, since the database changes nothing else either.
    /// </summary>
    internal void ClearSectionItem(SectionItemId itemId)
    {
        foreach (var task in _tasks.Where(t => t.SectionItemId == itemId).ToList())
        {
            _tasks[_tasks.IndexOf(task)] = TaskItem.Rehydrate(
                task.Id, task.Title, task.EstimatedDuration, task.OriginalEstimate, task.Deadline, task.ProjectId,
                task.Constraints, task.Recurrence, task.Origin, task.ProvenanceId, task.IsCompleted,
                task.CompletedAt, task.CreatedAt, task.ModifiedAt, null);
        }
    }

    public TaskItem? GetById(TaskId id) => _tasks.FirstOrDefault(t => t.Id == id);

    public IReadOnlyList<TaskItem> GetAll() => _tasks.OrderBy(t => t.CreatedAt).ToList();

    public IReadOnlyList<TaskItem> GetOpen()
        => _tasks.Where(t => !t.IsCompleted).OrderBy(t => t.CreatedAt).ToList();
}

public sealed class InMemoryCalendarBlockRepository : ICalendarBlockRepository
{
    private readonly List<CalendarBlock> _blocks = [];

    /// <summary>Mirrors the SQL join that hides sessions of completed tasks.</summary>
    public ITaskRepository? Tasks { get; set; }

    /// <summary>Raised after a block is deleted, so a store can cascade as ON DELETE CASCADE does.</summary>
    public event Action<CalendarBlockId>? Deleted;

    public void Add(CalendarBlock block) => _blocks.Add(block);

    public void Update(CalendarBlock block)
    {
        var index = _blocks.FindIndex(b => b.Id == block.Id);
        if (index < 0)
        {
            throw new DomainException("That session no longer exists.");
        }

        _blocks[index] = block;
    }

    public void Delete(CalendarBlockId id)
    {
        _blocks.RemoveAll(b => b.Id == id);
        Deleted?.Invoke(id);
    }

    public CalendarBlock? GetById(CalendarBlockId id) => _blocks.FirstOrDefault(b => b.Id == id);

    public IReadOnlyList<CalendarBlock> GetAll()
        => _blocks.OrderBy(b => b.Date).ThenBy(b => b.StartTime).ToList();

    public IReadOnlyList<CalendarBlock> GetCandidatesBetween(DateOnly from, DateOnly to)
        => _blocks
            .Where(b => (b.Date >= from && b.Date <= to) || (b.Recurrence is not null && b.Date <= to))
            .OrderBy(b => b.Date).ThenBy(b => b.StartTime)
            .ToList();

    public IReadOnlyList<CalendarBlock> GetForTask(TaskId taskId)
        => _blocks.Where(b => b.TaskId == taskId)
            .OrderBy(b => b.Date).ThenBy(b => b.StartTime).ToList();

    public IReadOnlyList<CalendarBlock> GetElapsedWithoutOutcome(DateOnly today, TimeOnly now)
        => _blocks
            .Where(b => b is { Kind: BlockKind.TaskSession, IsExternal: false, Recurrence: null }
                && b.Outcome == BlockOutcome.None
                && (b.TaskId is not { } taskId || Tasks?.GetById(taskId)?.IsCompleted != true)
                && (b.Date < today || (b.Date == today && b.EndTime <= now)))
            .OrderBy(b => b.Date).ThenBy(b => b.StartTime)
            .ToList();

    public IReadOnlySet<TaskId> GetTaskIdsWithPendingBlocks()
        => _blocks
            .Where(b => b.TaskId is not null && b.Outcome == BlockOutcome.None)
            .Select(b => b.TaskId!.Value)
            .ToHashSet();
}

public sealed class InMemoryOccurrenceCompletionRepository : IOccurrenceCompletionRepository
{
    private readonly Dictionary<(CalendarBlockId, DateOnly), OccurrenceCompletion> _completions = [];

    public void Add(OccurrenceCompletion completion)
        => _completions[(completion.BlockId, completion.OccurrenceDate)] = completion;

    public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate)
        => _completions.Remove((blockId, occurrenceDate));

    public OccurrenceCompletion? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
        => _completions.GetValueOrDefault((blockId, occurrenceDate));

    public IReadOnlyList<OccurrenceCompletion> GetForBlock(CalendarBlockId blockId)
        => _completions.Values
            .Where(c => c.BlockId == blockId)
            .OrderBy(c => c.OccurrenceDate)
            .ToList();

    public IReadOnlyList<OccurrenceCompletion> GetBetween(DateOnly from, DateOnly to)
        => _completions.Values
            .Where(c => c.OccurrenceDate >= from && c.OccurrenceDate <= to)
            .OrderBy(c => c.OccurrenceDate)
            .ToList();
}

/// <summary>
/// One ledger row per (block, occurrence date). It cascades as SQLite's foreign keys do: a
/// session's rows go when an in-memory block repository it follows deletes the session, and a
/// task's rows when an in-memory task repository it follows deletes the task, for good, so a
/// session or task put back with the same id comes back without them. It follows the
/// repositories it is built with and those of every <see cref="InMemoryCalendarMutations"/> it
/// is handed to. A row is never refused or dropped because its session or task is not held:
/// calibration tests seed rows on their own.
/// </summary>
public sealed class InMemorySessionOutcomeLedger : ISessionOutcomeLedger
{
    private readonly Dictionary<(CalendarBlockId, DateOnly), SessionOutcomeRecord> _records = [];
    private readonly HashSet<object> _followed = new(ReferenceEqualityComparer.Instance);

    public InMemorySessionOutcomeLedger(ICalendarBlockRepository? blocks = null, ITaskRepository? tasks = null)
        => Follow(blocks, tasks);

    /// <summary>Cascades from these repositories' deletions too, when they are the in-memory ones.</summary>
    public void Follow(ICalendarBlockRepository? blocks, ITaskRepository? tasks)
    {
        if (blocks is InMemoryCalendarBlockRepository memoryBlocks && _followed.Add(memoryBlocks))
        {
            memoryBlocks.Deleted += blockId => RemoveWhere(record => record.BlockId == blockId);
        }

        if (tasks is InMemoryTaskRepository memoryTasks && _followed.Add(memoryTasks))
        {
            memoryTasks.Deleted += taskId => RemoveWhere(record => record.TaskId == taskId);
        }
    }

    public void Upsert(SessionOutcomeRecord record)
        => _records[(record.BlockId, record.OccurrenceDate)] = record;

    public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate)
        => _records.Remove((blockId, occurrenceDate));

    public IReadOnlyList<SessionOutcomeRecord> GetForTask(TaskId taskId)
        => _records.Values
            .Where(record => record.TaskId == taskId)
            .OrderBy(record => record.OccurrenceDate)
            .ToList();

    public IReadOnlyList<SessionOutcomeRecord> GetForProject(ProjectId? projectId)
        => _records.Values
            .Where(record => record.ProjectId == projectId)
            .OrderBy(record => record.OccurrenceDate)
            .ToList();

    public IReadOnlyList<SessionOutcomeRecord> GetBetween(DateOnly from, DateOnly to)
        => _records.Values
            .Where(record => record.OccurrenceDate >= from && record.OccurrenceDate <= to)
            .OrderBy(record => record.OccurrenceDate)
            .ToList();

    private void RemoveWhere(Func<SessionOutcomeRecord, bool> doomed)
    {
        foreach (var key in _records.Where(pair => doomed(pair.Value)).Select(pair => pair.Key).ToList())
        {
            _records.Remove(key);
        }
    }
}

/// <summary>
/// One handoff note per (block, occurrence date). Reads go through the block repository
/// it is given: <see cref="GetForTask"/> joins through it as the SQL joins through
/// calendar_blocks, and a note whose block is gone is never returned. A deleted block's notes
/// are deleted with it, for good, as ON DELETE CASCADE does in SQLite (at once when the block
/// repository is the in-memory one, else at the next use of this store), so a block put back
/// with the same id comes back without them.
/// </summary>
public sealed class InMemorySessionNoteRepository : ISessionNoteRepository
{
    private readonly ICalendarBlockRepository _blocks;
    private readonly Dictionary<(CalendarBlockId, DateOnly), SessionNote> _notes = [];

    public InMemorySessionNoteRepository(ICalendarBlockRepository blocks)
    {
        _blocks = blocks;
        if (blocks is InMemoryCalendarBlockRepository memory)
        {
            memory.Deleted += Cascade;
        }
    }

    public void Upsert(SessionNote note)
    {
        PurgeDeleted();
        _notes[(note.BlockId, note.OccurrenceDate)] = note;
    }

    public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate)
    {
        PurgeDeleted();
        _notes.Remove((blockId, occurrenceDate));
    }

    public SessionNote? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
    {
        PurgeDeleted();
        return _blocks.GetById(blockId) is null
            ? null
            : _notes.GetValueOrDefault((blockId, occurrenceDate));
    }

    public IReadOnlyList<SessionNote> GetForBlock(CalendarBlockId blockId)
    {
        PurgeDeleted();
        return _blocks.GetById(blockId) is null
            ? []
            : _notes.Values
                .Where(note => note.BlockId == blockId)
                .OrderBy(note => note.OccurrenceDate)
                .ToList();
    }

    public IReadOnlyList<SessionNote> GetForTask(TaskId taskId)
    {
        PurgeDeleted();
        return _notes.Values
            .Where(note => _blocks.GetById(note.BlockId)?.TaskId == taskId)
            .OrderBy(note => note.OccurrenceDate)
            .ToList();
    }

    private void Cascade(CalendarBlockId blockId)
    {
        foreach (var key in _notes.Keys.Where(key => key.Item1 == blockId).ToList())
        {
            _notes.Remove(key);
        }
    }

    /// <summary>For a block repository that announces no deletions: drop what it no longer holds.</summary>
    private void PurgeDeleted()
    {
        foreach (var blockId in _notes.Keys.Select(key => key.Item1).Distinct().ToList())
        {
            if (_blocks.GetById(blockId) is null)
            {
                Cascade(blockId);
            }
        }
    }
}

/// <summary>
/// One occurrence exception per (block, original date), as strict as the SQLite table: an
/// upsert for a block the block repository does not hold is refused as the foreign key
/// refuses it, and a deleted block's exceptions are deleted with it, for good, as ON DELETE
/// CASCADE does (at once when the block repository is the in-memory one, else at the next
/// use of this store). <see cref="GetBetween"/> orders as the SQL does.
/// </summary>
public sealed class InMemoryOccurrenceExceptionRepository : IOccurrenceExceptionRepository
{
    private readonly ICalendarBlockRepository _blocks;
    private readonly Dictionary<(CalendarBlockId, DateOnly), OccurrenceException> _exceptions = [];

    public InMemoryOccurrenceExceptionRepository(ICalendarBlockRepository blocks)
    {
        _blocks = blocks;
        if (blocks is InMemoryCalendarBlockRepository memory)
        {
            memory.Deleted += Cascade;
        }
    }

    public void Upsert(OccurrenceException exception)
    {
        PurgeDeleted();
        if (_blocks.GetById(exception.BlockId) is null)
        {
            throw new SqliteException("SQLite Error 19: 'FOREIGN KEY constraint failed'.", 19);
        }

        _exceptions[(exception.BlockId, exception.OccurrenceDate)] = exception;
    }

    public void Remove(CalendarBlockId blockId, DateOnly occurrenceDate)
    {
        PurgeDeleted();
        _exceptions.Remove((blockId, occurrenceDate));
    }

    public OccurrenceException? Get(CalendarBlockId blockId, DateOnly occurrenceDate)
    {
        PurgeDeleted();
        return _exceptions.GetValueOrDefault((blockId, occurrenceDate));
    }

    public IReadOnlyList<OccurrenceException> GetForBlock(CalendarBlockId blockId)
    {
        PurgeDeleted();
        return _exceptions.Values
            .Where(exception => exception.BlockId == blockId)
            .OrderBy(exception => exception.OccurrenceDate)
            .ToList();
    }

    public IReadOnlyList<OccurrenceException> GetBetween(DateOnly from, DateOnly to)
    {
        PurgeDeleted();
        return _exceptions.Values
            .Where(exception =>
                (exception.OccurrenceDate >= from && exception.OccurrenceDate <= to)
                || (exception.MovedDate is { } moved && moved >= from && moved <= to))
            .OrderBy(exception => exception.OccurrenceDate)
            .ThenBy(exception => exception.BlockId.ToString(), StringComparer.Ordinal)
            .ToList();
    }

    private void Cascade(CalendarBlockId blockId)
    {
        foreach (var key in _exceptions.Keys.Where(key => key.Item1 == blockId).ToList())
        {
            _exceptions.Remove(key);
        }
    }

    /// <summary>For a block repository that announces no deletions: drop what it no longer holds.</summary>
    private void PurgeDeleted()
    {
        foreach (var blockId in _exceptions.Keys.Select(key => key.Item1).Distinct().ToList())
        {
            if (_blocks.GetById(blockId) is null)
            {
                Cascade(blockId);
            }
        }
    }
}

/// <summary>
/// Passes the shared in-memory repositories straight through — no rollback, so
/// atomicity itself is proven against real SQLite in BeBoosted.Tests. An in-memory ledger it
/// is given (or makes) follows its block and task repositories, so it cascades as SQLite's does.
/// </summary>
public sealed class InMemoryCalendarMutations(
    ICalendarBlockRepository blocks,
    IOccurrenceCompletionRepository completions,
    ITaskRepository tasks,
    IPlanningProposalRepository? proposals = null,
    ISessionOutcomeLedger? ledger = null,
    ISessionNoteRepository? notes = null,
    IOccurrenceExceptionRepository? exceptions = null) : ICalendarMutations
{
    private readonly IPlanningProposalRepository _proposals =
        proposals ?? new InMemoryPlanningProposalRepository();
    private readonly ISessionOutcomeLedger _ledger = Following(ledger ?? new InMemorySessionOutcomeLedger(), blocks, tasks);
    private ISessionNoteRepository? _notes = notes;
    private IOccurrenceExceptionRepository? _exceptions = exceptions;

    /// <summary>The note store handed to every mutation; give it to the service for reads.</summary>
    public ISessionNoteRepository Notes => _notes ??= new InMemorySessionNoteRepository(blocks);

    /// <summary>The exception store handed to every mutation; give it to the service for reads.</summary>
    public IOccurrenceExceptionRepository Exceptions
        => _exceptions ??= new InMemoryOccurrenceExceptionRepository(blocks);

    public void Execute(
        Action<ICalendarBlockRepository, IOccurrenceCompletionRepository, ITaskRepository,
            IPlanningProposalRepository, ISessionOutcomeLedger, ISessionNoteRepository,
            IOccurrenceExceptionRepository> mutation)
        => mutation(blocks, completions, tasks, _proposals, _ledger, Notes, Exceptions);

    private static ISessionOutcomeLedger Following(
        ISessionOutcomeLedger ledger, ICalendarBlockRepository blocks, ITaskRepository tasks)
    {
        (ledger as InMemorySessionOutcomeLedger)?.Follow(blocks, tasks);
        return ledger;
    }
}

/// <summary>
/// Passes the shared in-memory repositories straight through — no transaction and no
/// rollback, so atomicity itself is proven against real SQLite in BeBoosted.Tests. Without an
/// area or section store of its own it gets a fresh, empty one.
/// </summary>
public sealed class InMemoryProjectMutations(
    IProjectRepository projects,
    IProjectFileRepository files,
    IResourceRepository resources,
    ITaskRepository tasks,
    IResourceGroupRepository groups,
    IAreaRepository? areas = null,
    IProjectSectionRepository? sections = null) : IProjectMutations
{
    private readonly IAreaRepository _areas = areas ?? new InMemoryAreaRepository();
    private readonly IProjectSectionRepository _sections = sections ?? new InMemoryProjectSectionRepository();

    public void Execute(
        Action<IProjectRepository, IProjectFileRepository, IResourceRepository, ITaskRepository,
            IResourceGroupRepository, IAreaRepository, IProjectSectionRepository> mutation)
        => mutation(projects, files, resources, tasks, groups, _areas, _sections);
}

/// <summary>
/// A mutations seam that refuses every unit of work routed through it, throwing before the
/// callback runs so nothing it would have written is even attempted.
///
/// Read that literally: it fails only what actually goes through <see cref="IProjectMutations"/>,
/// which in <see cref="ProjectService"/> is deleting a project, a File, a resource or a
/// group, and ungrouping. Creating a project, a File or a group, adding a note or a link,
/// importing, renaming and filing a resource into a group all write through the
/// repositories directly and still succeed under this double — which is what lets a test
/// build a real fixture and then fail exactly one action.
///
/// SQLite's real rollback is proven in BeBoosted.Tests; what this double is for is the
/// presentation boundary above it — a failed mutation must be reported as a failure, never
/// optimistically refreshed around.
/// </summary>
public sealed class FailingProjectMutations(string message = "The database is busy.") : IProjectMutations
{
    public void Execute(
        Action<IProjectRepository, IProjectFileRepository, IResourceRepository, ITaskRepository,
            IResourceGroupRepository, IAreaRepository, IProjectSectionRepository> mutation)
        => throw new DomainException(message);
}

public sealed class InMemoryPlanningProposalRepository : IPlanningProposalRepository
{
    private readonly Dictionary<PlanningProposalId, PlanningProposal> _proposals = [];

    public void Save(PlanningProposal proposal) => _proposals[proposal.Id] = proposal;

    public PlanningProposal? GetById(PlanningProposalId id) => _proposals.GetValueOrDefault(id);

    public PlanningProposal? GetActiveDraft()
        => _proposals.Values
            .Where(p => p.State == ProposalState.Draft)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefault();

    public IReadOnlyList<PlanningProposal> GetAll()
        => _proposals.Values.OrderBy(p => p.CreatedAt).ToList();

    public void Delete(PlanningProposalId id) => _proposals.Remove(id);
}

public sealed class InMemoryPrioritizationRepository : IPrioritizationRepository
{
    private readonly List<ComparisonDecision> _decisions = [];
    private readonly Dictionary<string, IReadOnlyList<PriorityRank>> _ranks = [];

    public void SaveSessionResult(
        string periodKey, IReadOnlyList<ComparisonDecision> decisions, IReadOnlyList<PriorityRank> ranks)
    {
        SaveDecisions(decisions);
        ReplaceRanks(periodKey, ranks);
    }

    public void SaveDecisions(IReadOnlyList<ComparisonDecision> decisions) => _decisions.AddRange(decisions);

    public IReadOnlyList<ComparisonDecision> GetDecisions(string periodKey)
        => _decisions.Where(d => d.Period.Key == periodKey).ToList();

    public void ReplaceRanks(string periodKey, IReadOnlyList<PriorityRank> ranks)
        => _ranks[periodKey] = [.. ranks];

    public IReadOnlyList<PriorityRank> GetRanks(string periodKey)
        => _ranks.GetValueOrDefault(periodKey, []);
}

/// <summary>The project sort's store; <see cref="SaveCount"/> counts finished sorts written.</summary>
public sealed class InMemoryProjectPrioritizationRepository : IProjectPrioritizationRepository
{
    private readonly List<ProjectComparisonDecision> _decisions = [];
    private readonly Dictionary<string, IReadOnlyList<ProjectRank>> _ranks = [];

    public int SaveCount { get; private set; }

    public void SaveSessionResult(
        string periodKey, IReadOnlyList<ProjectComparisonDecision> decisions, IReadOnlyList<ProjectRank> ranks)
    {
        SaveCount++;
        AppendDecisions(decisions);
        ReplaceRanks(periodKey, ranks);
    }

    public void ReplaceSessionResult(
        string periodKey, IReadOnlyList<ProjectComparisonDecision> decisions, IReadOnlyList<ProjectRank> ranks)
    {
        SaveCount++;
        _decisions.RemoveAll(d => d.Period.Key == periodKey);
        AppendDecisions(decisions);
        ReplaceRanks(periodKey, ranks);
    }

    public void AppendDecisions(IReadOnlyList<ProjectComparisonDecision> decisions) => _decisions.AddRange(decisions);

    public IReadOnlyList<ProjectComparisonDecision> GetDecisions(string periodKey)
        => _decisions.Where(d => d.Period.Key == periodKey).ToList();

    public void ReplaceRanks(string periodKey, IReadOnlyList<ProjectRank> ranks) => _ranks[periodKey] = [.. ranks];

    public IReadOnlyList<ProjectRank> GetRanks(string periodKey) => _ranks.GetValueOrDefault(periodKey, []);
}

public sealed class InMemoryProjectRepository : IProjectRepository
{
    private readonly Dictionary<ProjectId, Project> _projects = [];

    /// <summary>Mirrors project_files.project_id ON DELETE CASCADE.</summary>
    public InMemoryProjectFileRepository? Files { get; set; }

    /// <summary>Mirrors project_sections.project_id ON DELETE CASCADE.</summary>
    public InMemoryProjectSectionRepository? Sections { get; set; }

    public void Add(Project project) => _projects[project.Id] = Clone(project);

    public void Update(Project project) => _projects[project.Id] = Clone(project);

    /// <summary>
    /// A detached copy, the way the SQLite repository necessarily hands one back. Storing
    /// and returning the caller's own instance makes every read a live view of it, so a
    /// mutation is visible through a stale reference and a test can pass without the
    /// refresh it means to pin ever happening.
    /// </summary>
    private static Project Clone(Project project)
        => Project.Rehydrate(
            project.Id, project.Name, project.AccentColor,
            project.CreatedAt, project.ModifiedAt, project.FolderSegment,
            project.AreaId, project.Status, project.TargetDate);

    public void Delete(ProjectId id)
    {
        if (Files is { } files)
        {
            foreach (var file in files.GetForProject(id))
            {
                files.Delete(file.Id);
            }
        }

        Sections?.DeleteForProject(id);
        _projects.Remove(id);
    }

    public Project? GetById(ProjectId id)
        => _projects.GetValueOrDefault(id) is { } project ? Clone(project) : null;

    public IReadOnlyList<Project> GetAll()
        => _projects.Values.OrderBy(p => p.CreatedAt).Select(Clone).ToList();

    /// <summary>
    /// projects.area_id ON DELETE SET NULL: the area goes, the row keeps everything else,
    /// its modified time included, since the database changes nothing else either.
    /// </summary>
    internal void ClearArea(AreaId areaId)
    {
        foreach (var project in _projects.Values.Where(p => p.AreaId == areaId).ToList())
        {
            _projects[project.Id] = Project.Rehydrate(
                project.Id, project.Name, project.AccentColor,
                project.CreatedAt, project.ModifiedAt, project.FolderSegment,
                null, project.Status, project.TargetDate);
        }
    }
}

public sealed class InMemoryAreaRepository : IAreaRepository
{
    private readonly Dictionary<AreaId, Area> _areas = [];

    /// <summary>Mirrors projects.area_id ON DELETE SET NULL.</summary>
    public InMemoryProjectRepository? Projects { get; set; }

    public void Add(Area area) => _areas[area.Id] = Clone(area);

    public void Update(Area area)
    {
        if (!_areas.ContainsKey(area.Id))
        {
            throw new DomainException("That area no longer exists.");
        }

        _areas[area.Id] = Clone(area);
    }

    /// <summary>All or nothing, as the SQLite transaction is: a missing area writes none of them.</summary>
    public void SaveOrder(IReadOnlyList<Area> areas)
    {
        if (areas.Any(area => !_areas.ContainsKey(area.Id)))
        {
            throw new DomainException("That area no longer exists.");
        }

        foreach (var area in areas)
        {
            _areas[area.Id] = Clone(area);
        }
    }

    public void Delete(AreaId id)
    {
        Projects?.ClearArea(id);
        _areas.Remove(id);
    }

    public Area? GetById(AreaId id)
        => _areas.GetValueOrDefault(id) is { } area ? Clone(area) : null;

    public IReadOnlyList<Area> GetAll()
        => _areas.Values.OrderBy(a => a.SortOrder).ThenBy(a => a.CreatedAt).Select(Clone).ToList();

    /// <summary>A detached copy, for the reason <see cref="InMemoryProjectRepository"/> makes one.</summary>
    private static Area Clone(Area area)
        => Area.Rehydrate(area.Id, area.Name, area.SortOrder, area.CreatedAt, area.ModifiedAt);
}

public sealed class InMemoryProjectSectionRepository : IProjectSectionRepository
{
    private readonly Dictionary<ProjectSectionId, ProjectSection> _sections = [];

    /// <summary>Mirrors section_items.section_id ON DELETE CASCADE.</summary>
    public InMemorySectionItemRepository? Items { get; set; }

    /// <summary>Mirrors log_entries.section_id ON DELETE CASCADE.</summary>
    public InMemoryLogEntryRepository? Logs { get; set; }

    public void Add(ProjectSection section) => _sections[section.Id] = Clone(section);

    public void Update(ProjectSection section)
    {
        if (!_sections.ContainsKey(section.Id))
        {
            throw new DomainException("That section no longer exists.");
        }

        _sections[section.Id] = Clone(section);
    }

    public void SaveOrder(IReadOnlyList<ProjectSection> sections)
    {
        if (sections.Any(section => !_sections.ContainsKey(section.Id)))
        {
            throw new DomainException("That section no longer exists.");
        }

        foreach (var section in sections)
        {
            _sections[section.Id] = Clone(section);
        }
    }

    public void Delete(ProjectSectionId id)
    {
        Items?.DeleteForSection(id);
        Logs?.DeleteForSection(id);
        _sections.Remove(id);
    }

    /// <summary>Mirrors project_sections.note_resource_id ON DELETE SET NULL: nothing else, not even modified_at, changes.</summary>
    internal void ClearNoteResource(ResourceId resourceId)
    {
        foreach (var section in _sections.Values.Where(s => s.NoteResourceId == resourceId).ToList())
        {
            _sections[section.Id] = ProjectSection.Rehydrate(
                section.Id, section.ProjectId, section.Kind, section.Title, section.NumberLabel,
                section.SortOrder, null, section.ResultUnit, section.HigherIsBetter,
                section.CreatedAt, section.ModifiedAt);
        }
    }

    internal void DeleteForProject(ProjectId projectId)
    {
        foreach (var section in _sections.Values.Where(s => s.ProjectId == projectId).ToList())
        {
            Delete(section.Id);
        }
    }

    public ProjectSection? GetById(ProjectSectionId id)
        => _sections.GetValueOrDefault(id) is { } section ? Clone(section) : null;

    public IReadOnlyList<ProjectSection> GetForProject(ProjectId projectId)
        => _sections.Values
            .Where(s => s.ProjectId == projectId)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.CreatedAt)
            .Select(Clone).ToList();

    public int DetachCards(ProjectId projectId, IReadOnlyCollection<ResourceId> resourceIds)
    {
        if (Items is not { Attachments: { } attachments } items)
        {
            return 0;
        }

        var inProject = _sections.Values
            .Where(s => s.ProjectId == projectId)
            .SelectMany(s => items.GetForSection(s.Id))
            .Select(i => i.Id)
            .ToHashSet();
        return attachments.RemoveWhere(a => inProject.Contains(a.ItemId) && resourceIds.Contains(a.ResourceId));
    }

    /// <summary>A detached copy, for the reason <see cref="InMemoryProjectRepository"/> makes one.</summary>
    private static ProjectSection Clone(ProjectSection section)
        => ProjectSection.Rehydrate(
            section.Id, section.ProjectId, section.Kind, section.Title, section.NumberLabel,
            section.SortOrder, section.NoteResourceId, section.ResultUnit, section.HigherIsBetter,
            section.CreatedAt, section.ModifiedAt);
}

public sealed class InMemorySectionItemRepository : ISectionItemRepository
{
    private readonly Dictionary<SectionItemId, SectionItem> _items = [];

    /// <summary>Mirrors tasks.section_item_id ON DELETE SET NULL.</summary>
    public InMemoryTaskRepository? Tasks { get; set; }

    /// <summary>Mirrors item_attachments.item_id ON DELETE CASCADE.</summary>
    public InMemoryItemAttachmentRepository? Attachments { get; set; }

    public void Add(SectionItem item) => _items[item.Id] = Clone(item);

    public void Update(SectionItem item)
    {
        if (!_items.ContainsKey(item.Id))
        {
            throw new DomainException("That item no longer exists.");
        }

        _items[item.Id] = Clone(item);
    }

    public void SaveOrder(IReadOnlyList<SectionItem> items)
    {
        if (items.Any(item => !_items.ContainsKey(item.Id)))
        {
            throw new DomainException("That item no longer exists.");
        }

        foreach (var item in items)
        {
            _items[item.Id] = Clone(item);
        }
    }

    public void Delete(SectionItemId id)
    {
        Tasks?.ClearSectionItem(id);
        Attachments?.DeleteForItem(id);
        _items.Remove(id);
    }

    internal void DeleteForSection(ProjectSectionId sectionId)
    {
        foreach (var item in _items.Values.Where(i => i.SectionId == sectionId).ToList())
        {
            Delete(item.Id);
        }
    }

    public SectionItem? GetById(SectionItemId id)
        => _items.GetValueOrDefault(id) is { } item ? Clone(item) : null;

    public IReadOnlyList<SectionItem> GetForSection(ProjectSectionId sectionId)
        => _items.Values
            .Where(i => i.SectionId == sectionId)
            .OrderBy(i => i.SortOrder).ThenBy(i => i.CreatedAt)
            .Select(Clone).ToList();

    /// <summary>A detached copy, for the reason <see cref="InMemoryProjectRepository"/> makes one.</summary>
    private static SectionItem Clone(SectionItem item)
        => SectionItem.Rehydrate(
            item.Id, item.SectionId, item.Title, item.Status, item.Number, item.Spec,
            item.SortOrder, item.DoneAt, item.CreatedAt, item.ModifiedAt);
}

public sealed class InMemoryLogEntryRepository : ILogEntryRepository
{
    private readonly Dictionary<LogEntryId, LogEntry> _entries = [];

    public void Add(LogEntry entry) => _entries[entry.Id] = Clone(entry);

    public void Update(LogEntry entry)
    {
        if (!_entries.ContainsKey(entry.Id))
        {
            throw new DomainException("That entry no longer exists.");
        }

        _entries[entry.Id] = Clone(entry);
    }

    public void Delete(LogEntryId id) => _entries.Remove(id);

    internal void DeleteForSection(ProjectSectionId sectionId)
    {
        foreach (var entry in _entries.Values.Where(e => e.SectionId == sectionId).ToList())
        {
            _entries.Remove(entry.Id);
        }
    }

    public LogEntry? GetById(LogEntryId id)
        => _entries.GetValueOrDefault(id) is { } entry ? Clone(entry) : null;

    public IReadOnlyList<LogEntry> GetForSection(ProjectSectionId sectionId)
        => _entries.Values
            .Where(e => e.SectionId == sectionId)
            .OrderByDescending(e => e.LoggedOn).ThenByDescending(e => e.CreatedAt)
            .Select(Clone).ToList();

    /// <summary>A detached copy, for the reason <see cref="InMemoryProjectRepository"/> makes one.</summary>
    private static LogEntry Clone(LogEntry entry)
        => LogEntry.Rehydrate(
            entry.Id, entry.SectionId, entry.LoggedOn, entry.Title, entry.Result, entry.Note,
            entry.CreatedAt, entry.ModifiedAt);
}

public sealed class InMemoryItemAttachmentRepository : IItemAttachmentRepository
{
    private readonly List<ItemAttachment> _rows = [];

    public void Add(ItemAttachment attachment)
    {
        if (_rows.Any(r => r.ItemId == attachment.ItemId && r.ResourceId == attachment.ResourceId))
        {
            throw new InvalidOperationException("That card is already attached to that item.");
        }

        _rows.Add(attachment);
    }

    public void Remove(SectionItemId itemId, ResourceId resourceId)
        => _rows.RemoveAll(r => r.ItemId == itemId && r.ResourceId == resourceId);

    internal void DeleteForItem(SectionItemId itemId) => _rows.RemoveAll(r => r.ItemId == itemId);

    internal void DeleteForResource(ResourceId resourceId) => _rows.RemoveAll(r => r.ResourceId == resourceId);

    /// <summary>Removes the rows <paramref name="match"/> picks; returns how many distinct cards lost one.</summary>
    internal int RemoveWhere(Func<ItemAttachment, bool> match)
    {
        var doomed = _rows.Where(match).ToList();
        _rows.RemoveAll(doomed.Contains);
        return doomed.Select(r => r.ResourceId).Distinct().Count();
    }

    public IReadOnlyList<ItemAttachment> GetForItem(SectionItemId itemId)
        => _rows.Where(r => r.ItemId == itemId).OrderBy(r => r.SortOrder).ToList();
}

public sealed class InMemoryProjectFileRepository : IProjectFileRepository
{
    private readonly Dictionary<ProjectFileId, ProjectFile> _files = [];

    /// <summary>Mirrors resources.file_id ON DELETE CASCADE.</summary>
    public InMemoryResourceRepository? Resources { get; set; }

    /// <summary>Mirrors resource_groups.file_id ON DELETE CASCADE.</summary>
    public InMemoryResourceGroupRepository? Groups { get; set; }

    public void Add(ProjectFile file) => _files[file.Id] = Clone(file);

    public void Update(ProjectFile file) => _files[file.Id] = Clone(file);

    /// <summary>
    /// A detached copy, for the same reason <see cref="InMemoryProjectRepository"/> makes
    /// one: handing back the caller's own instance turns every read into a live view of
    /// it, and an assertion about a refresh then passes whether or not the refresh ran.
    /// </summary>
    private static ProjectFile Clone(ProjectFile file)
        => ProjectFile.Rehydrate(
            file.Id, file.ProjectId, file.Title, file.Description,
            file.CreatedAt, file.ModifiedAt, file.FolderSegment, file.Drive, file.Folder);

    public void Delete(ProjectFileId id)
    {
        if (Resources is { } resources)
        {
            foreach (var resource in resources.GetForFile(id))
            {
                resources.Delete(resource.Id);
            }
        }

        if (Groups is { } groups)
        {
            foreach (var group in groups.GetForFile(id))
            {
                groups.Delete(group.Id);
            }
        }

        _files.Remove(id);
    }

    public ProjectFile? GetById(ProjectFileId id)
        => _files.GetValueOrDefault(id) is { } file ? Clone(file) : null;

    public IReadOnlyList<ProjectFile> GetForProject(ProjectId projectId)
        => _files.Values.Where(f => f.ProjectId == projectId).OrderBy(f => f.CreatedAt).Select(Clone).ToList();
}

/// <summary>
/// Mirrors resource_groups: a group is a row of its own, cloned in and out the way the
/// SQLite repository necessarily hands back detached instances.
/// </summary>
public sealed class InMemoryResourceGroupRepository : IResourceGroupRepository
{
    private readonly Dictionary<ResourceGroupId, ResourceGroup> _groups = [];

    /// <summary>
    /// Mirrors resources.group_id ON DELETE SET NULL. Deleting a group must leave its
    /// members alive and loose — modelling it as a cascade here would let a test pass
    /// against behaviour the database does not have.
    /// </summary>
    public InMemoryResourceRepository? Resources { get; set; }

    public void Add(ResourceGroup group)
    {
        RequireReservedSegment(group);
        _groups[group.Id] = Clone(group);
    }

    public void Update(ResourceGroup group)
    {
        RequireReservedSegment(group);
        if (!_groups.ContainsKey(group.Id))
        {
            throw new DomainException("That group no longer exists.");
        }

        _groups[group.Id] = Clone(group);
    }

    /// <summary>
    /// Both refusals mirror SqliteResourceGroupRepository. Without them a view-model test
    /// could pass on a write real SQLite would reject.
    /// </summary>
    private static void RequireReservedSegment(ResourceGroup group)
    {
        if (string.IsNullOrWhiteSpace(group.FolderSegment))
        {
            throw new DomainException("A group needs a claimed folder segment.");
        }
    }

    public void Delete(ResourceGroupId id)
    {
        if (Resources is { } resources)
        {
            foreach (var member in resources.GetForGroup(id))
            {
                member.MoveToGroup(null, member.ModifiedAt);
                resources.Update(member);
            }
        }

        _groups.Remove(id);
    }

    public ResourceGroup? GetById(ResourceGroupId id)
        => _groups.GetValueOrDefault(id) is { } group ? Clone(group) : null;

    /// <summary>
    /// How many more <see cref="GetForFile"/> reads succeed before one throws; null
    /// disarms it, which is the default. A caller that does several reads in a row — the
    /// File surface reads resources and then groups — can only be caught half-rebuilt by
    /// failing one of them, and there is no other seam to inject that through. One shot,
    /// so the surface can be exercised again afterwards.
    /// </summary>
    public int? ReadsUntilFailure { get; set; }

    /// <summary>The repository's ORDER BY sort_order, created_at, id.</summary>
    public IReadOnlyList<ResourceGroup> GetForFile(ProjectFileId fileId)
    {
        if (ReadsUntilFailure is { } remaining)
        {
            if (remaining == 0)
            {
                ReadsUntilFailure = null;
                throw new IOException("The resource_groups table could not be read.");
            }

            ReadsUntilFailure = remaining - 1;
        }

        return _groups.Values
            .Where(g => g.FileId == fileId)
            .OrderBy(g => g.SortOrder)
            .ThenBy(g => g.CreatedAt)
            .ThenBy(g => g.Id.ToString(), StringComparer.Ordinal)
            .Select(Clone)
            .ToList();
    }

    /// <summary>
    /// A detached copy, for the same reason the other project doubles make one: handing
    /// back the caller's own instance turns every read into a live view of it, and a
    /// failed write would still appear to have landed.
    /// </summary>
    private static ResourceGroup Clone(ResourceGroup group)
        => ResourceGroup.Rehydrate(
            group.Id, group.FileId, group.Title, group.SortOrder,
            group.CreatedAt, group.ModifiedAt, group.FolderSegment, group.DriveFolderId, group.FolderItemPath);
}

public sealed class InMemoryResourceRepository : IResourceRepository
{
    private readonly Dictionary<ResourceId, Resource> _resources = [];
    private readonly Dictionary<ResourceId, string> _indexText = [];

    /// <summary>Mirrors item_attachments.resource_id ON DELETE CASCADE.</summary>
    public InMemoryItemAttachmentRepository? Attachments { get; set; }

    /// <summary>Mirrors project_sections.note_resource_id ON DELETE SET NULL.</summary>
    public InMemoryProjectSectionRepository? Sections { get; set; }

    public void Add(Resource resource) => _resources[resource.Id] = Clone(resource);

    /// <summary>
    /// Thrown by the next <see cref="Update"/> and then cleared; null, the default, lets writes
    /// run. A Writing section's save is otherwise impossible to fail while its Note exists.
    /// </summary>
    public Exception? NextUpdateFailure { get; set; }

    public void Update(Resource resource)
    {
        if (NextUpdateFailure is { } failure)
        {
            NextUpdateFailure = null;
            throw failure;
        }

        _resources[resource.Id] = Clone(resource);
    }

    public void Delete(ResourceId id)
    {
        _resources.Remove(id);
        _indexText.Remove(id);
        Attachments?.DeleteForResource(id);
        Sections?.ClearNoteResource(id);
    }

    public Resource? GetById(ResourceId id)
        => _resources.GetValueOrDefault(id) is { } resource ? Clone(resource) : null;

    public IReadOnlyList<Resource> GetForFile(ProjectFileId fileId)
        => _resources.Values.Where(r => r.FileId == fileId).OrderBy(r => r.AddedAt).Select(Clone).ToList();

    /// <summary>The members of one group, for the SET NULL the group double models.</summary>
    public IReadOnlyList<Resource> GetForGroup(ResourceGroupId groupId)
        => _resources.Values.Where(r => r.GroupId == groupId).OrderBy(r => r.AddedAt).Select(Clone).ToList();

    /// <summary>
    /// Thrown by the next <see cref="CountForFile"/> and then cleared; null, the default,
    /// lets counts run. A File's delete prompt counts first, and nothing else can fail it.
    /// </summary>
    public Exception? NextCountFailure { get; set; }

    public int CountForFile(ProjectFileId fileId)
    {
        if (NextCountFailure is { } failure)
        {
            NextCountFailure = null;
            throw failure;
        }

        return GetForFile(fileId).Count;
    }

    public void SetIndexText(ResourceId id, string text) => _indexText[id] = text;

    public string? GetIndexText(ResourceId id) => _indexText.GetValueOrDefault(id);

    /// <summary>
    /// Thrown by the next <see cref="SearchInProject"/> and then cleared; null, the default,
    /// lets searches run. The Board's delayed search is otherwise impossible to fail.
    /// </summary>
    public Exception? NextSearchFailure { get; set; }

    public IReadOnlyList<Resource> SearchInProject(ProjectId projectId, string query)
    {
        if (NextSearchFailure is { } failure)
        {
            NextSearchFailure = null;
            throw failure;
        }

        return _resources.Values
            .Where(r => _indexText.GetValueOrDefault(r.Id, string.Empty)
                    .Contains(query, StringComparison.OrdinalIgnoreCase)
                || r.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (r.CustomTitle?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(r => r.AddedAt)
            .Select(Clone)
            .ToList();
    }

    /// <summary>
    /// A detached copy, carrying GroupId with everything else. Storing the caller's own
    /// instance would let a failed update still mutate the cached row, so a test could
    /// pass on a write that never happened.
    /// </summary>
    private static Resource Clone(Resource resource)
        => Resource.Rehydrate(
            resource.Id, resource.FileId, resource.Kind, resource.Title, resource.Url,
            resource.Content, resource.OriginalFileName, resource.StoredPath, resource.AddedAt,
            resource.IndexState, resource.ModifiedAt, resource.GroupId, resource.Drive, resource.Folder,
            resource.PinnedAt, resource.CustomTitle);
}

/// <summary>
/// Storage that keeps no bytes by default: a stored path resolves under a folder that is never
/// written, so whatever reads it finds nothing there. Given a <c>root</c>, it copies each
/// imported file's bytes under that folder and resolves to the real path, for a test (a gate
/// capture) that must show what was imported, an image card's thumbnail above all. The test
/// owns the folder and deletes it.
/// </summary>
public sealed class FakeResourceStorage(string? root = null) : IResourceStorage
{
    private readonly HashSet<string> _stored = [];
    private readonly HashSet<string> _folders = [];

    public string Store(
        string relativeFolder, string preferredFileName, string sourcePath,
        IReadOnlySet<string> claimedFolders)
    {
        var storedPath = FreePath(relativeFolder, preferredFileName, claimedFolders);
        _stored.Add(storedPath);
        if (root is not null && File.Exists(sourcePath))
        {
            var target = ResolvePath(storedPath);
            Directory.CreateDirectory(Path.GetDirectoryName(target) ?? root);
            File.Copy(sourcePath, target, overwrite: true);
        }

        return storedPath;
    }

    public string? MoveInto(
        string currentStoredPath, string relativeFolder, string preferredFileName,
        IReadOnlySet<string> claimedFolders)
    {
        if (!_stored.Remove(currentStoredPath))
        {
            return null;
        }

        var storedPath = FreePath(relativeFolder, preferredFileName, claimedFolders);
        _stored.Add(storedPath);
        if (root is not null && File.Exists(ResolvePath(currentStoredPath)))
        {
            var target = ResolvePath(storedPath);
            Directory.CreateDirectory(Path.GetDirectoryName(target) ?? root);
            File.Move(ResolvePath(currentStoredPath), target);
        }

        return storedPath;
    }

    public string ResolvePath(string storedPath) => Path.Combine(root ?? "fake-resources", storedPath);

    public bool Exists(string storedPath) => _stored.Contains(storedPath);

    public void Delete(string storedPath)
    {
        _stored.Remove(storedPath);
        if (root is not null)
        {
            File.Delete(ResolvePath(storedPath));
        }
    }

    public string ReserveFolderSegment(
        string relativeParent, string preferredSegment, IReadOnlySet<string> claimed, string? ownedSegment = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            var candidate = attempt == 1 ? preferredSegment : $"{preferredSegment} ({attempt})";
            if (claimed.Contains(candidate))
            {
                continue;
            }

            // Matches LocalResourceStorage: an owned segment comes back in the spelling it
            // already has, so a case-only rename keeps naming the directory that exists.
            var reserved = candidate;
            var isOwned = false;
            if (ownedSegment is { } owned
                && string.Equals(candidate, owned, StringComparison.OrdinalIgnoreCase))
            {
                reserved = owned;
                isOwned = true;
            }

            var storedPath = Path.Combine(relativeParent, reserved);
            if (isOwned || (!_stored.Contains(storedPath) && !_folders.Contains(storedPath)))
            {
                _folders.Add(storedPath);
                return reserved;
            }
        }
    }

    /// <summary>
    /// Matches LocalResourceStorage: a folder a group has claimed is taken even when
    /// nothing occupies it — <c>_folders</c> is this fake's disk, and
    /// <paramref name="claimedFolders"/> covers the claims that have no directory yet.
    /// </summary>
    private string FreePath(
        string relativeFolder, string preferredFileName, IReadOnlySet<string> claimedFolders)
    {
        var stem = Path.GetFileNameWithoutExtension(preferredFileName);
        var extension = Path.GetExtension(preferredFileName);
        for (var attempt = 1; ; attempt++)
        {
            var candidate = attempt == 1 ? preferredFileName : $"{stem} ({attempt}){extension}";
            var storedPath = Path.Combine(relativeFolder, candidate);
            if (!_stored.Contains(storedPath) && !_folders.Contains(storedPath)
                && !claimedFolders.Contains(storedPath))
            {
                return storedPath;
            }
        }
    }
}

public sealed class FakeIndexer(IResourceRepository resources, IClock clock) : IResourceIndexer
{
    public void Index(Resource resource)
    {
        resources.SetIndexText(resource.Id, $"{resource.Title}\n{resource.Content}\n{resource.Url}");
        resource.MarkIndexed(clock.Now);
    }
}

public sealed class InMemoryAiProvenanceRepository : IAiProvenanceRepository
{
    private readonly Dictionary<AiProvenanceId, AiProvenance> _records = [];
    private readonly List<AiAnswer> _answers = [];

    public void Add(AiProvenance provenance) => _records[provenance.Id] = provenance;

    public void Update(AiProvenance provenance) => _records[provenance.Id] = provenance;

    public AiProvenance? GetById(AiProvenanceId id) => _records.GetValueOrDefault(id);

    public IReadOnlyList<AiProvenance> GetBySourceResource(ResourceId resourceId)
        => _records.Values.Where(p => p.SourceResourceIds.Contains(resourceId)).ToList();

    public void AddAnswer(AiAnswer answer) => _answers.Add(answer);

    public void AddWithAnswer(AiProvenance provenance, AiAnswer answer)
    {
        Add(provenance);
        AddAnswer(answer);
    }

    public IReadOnlyList<AiAnswer> GetAnswersForProject(ProjectId projectId)
        => _answers.Where(a => a.ProjectId == projectId).ToList();

    public AiAnswer? GetAnswerByProvenance(AiProvenanceId provenanceId)
        => _answers.FirstOrDefault(a => a.ProvenanceId == provenanceId);

    /// <summary>How many times <see cref="GetAnnotations"/> has been called, so a test can
    /// show a refresh reads a note's annotations exactly once.</summary>
    public int AnnotationReads { get; private set; }

    public IReadOnlyList<Annotation> GetAnnotations(ResourceId resourceId)
    {
        AnnotationReads++;
        var annotations = new List<Annotation>();
        foreach (var answer in _answers
            .Where(a => a.Anchor?.ResourceId == resourceId)
            .OrderBy(a => a.Anchor?.Offset)
            .ThenBy(a => a.CreatedAt)
            .ThenBy(a => a.Id.ToString(), StringComparer.Ordinal))
        {
            if (_records.TryGetValue(answer.ProvenanceId, out var record))
            {
                annotations.Add(new Annotation(
                    answer, record.NeedsReview, [.. record.SourceResourceIds.Where(id => id != resourceId)]));
            }
        }

        return annotations;
    }

    /// <summary>Mirrors the cascade: the provenance goes, and its answers with it.</summary>
    public void Delete(AiProvenanceId id)
    {
        _records.Remove(id);
        _answers.RemoveAll(a => a.ProvenanceId == id);
    }
}

public sealed class FakeFileReveal : BeBoosted.Desktop.Platform.IFileRevealService
{
    /// <summary>Every launch, of any kind, in order.</summary>
    public List<string> Opened { get; } = [];

    /// <summary>Only the <see cref="OpenFile"/> launches.</summary>
    public List<string> OpenedFiles { get; } = [];

    /// <summary>Only the <see cref="RevealInFolder"/> launches.</summary>
    public List<string> Revealed { get; } = [];

    /// <summary>Only the <see cref="OpenUrl"/> launches.</summary>
    public List<string> OpenedUrls { get; } = [];

    public void OpenFile(string path)
    {
        Opened.Add(path);
        OpenedFiles.Add(path);
    }

    public void RevealInFolder(string path)
    {
        Opened.Add(path);
        Revealed.Add(path);
    }

    public void OpenUrl(string url)
    {
        Opened.Add(url);
        OpenedUrls.Add(url);
    }
}

public sealed class FakeClock(DateOnly today) : IClock
{
    public DateTimeOffset Now => new(today.ToDateTime(new TimeOnly(14, 10)));

    public DateOnly Today => today;
}

/// <summary>A minimal, shareable <see cref="IAppDataPaths"/> double for tests that only
/// need a path to exist, not to be written to.</summary>
public sealed class FakeAppDataPaths : IAppDataPaths
{
    public string DataDirectory => Path.Combine(Path.GetTempPath(), "beboosted-tests");

    public string LogsDirectory => Path.Combine(DataDirectory, "logs");

    public string ResourcesDirectory => Path.Combine(DataDirectory, "resources");
}

/// <summary>
/// The default <see cref="INoticeSink"/> for a test that builds a guarded view model
/// without supplying its own. Before the guard existed, a mutation that started
/// throwing escaped straight through the command and reddened the test that exercised
/// it — that is the signal a silently-swallowing default sink (a bare
/// <see cref="FailureNotice"/> nobody reads) would take away. This one restores it by
/// failing the test loudly, with the reported message, the moment anything reports
/// into it. A test that means to exercise a guarded failure should pass its own sink
/// (a <see cref="FailureNotice"/>) explicitly and assert on it.
/// </summary>
public sealed class StrictNoticeSink : INoticeSink
{
    public void Report(string message)
        => Assert.Fail($"An unexpected guarded failure was reported: \"{message}\". "
            + "If this test means to exercise a guarded failure, pass an explicit "
            + "INoticeSink (a FailureNotice) instead of relying on this strict default.");
}

public static class TestShell
{
    /// <summary>Tuesday, August 11, 2026 — the date used across the design frames.</summary>
    public static readonly DateOnly DesignDate = new(2026, 8, 11);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ShellViewModel, ProjectService>
        ProjectServices = new();

    /// <summary>
    /// The <see cref="ProjectService"/> a shell from <see cref="Create"/> was built with, for
    /// tests that write through the Application services (the workspace seed, Board data).
    /// </summary>
    public static ProjectService ProjectServiceOf(ShellViewModel shell)
        => ProjectServices.TryGetValue(shell, out var service)
            ? service
            : throw new InvalidOperationException("This shell was not built by TestShell.Create.");

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ShellViewModel, Tuple<SectionService, CalendarService>>
        WorkspaceServices = new();

    /// <summary>The <see cref="SectionService"/> a shell from <see cref="Create"/> was built with.</summary>
    public static SectionService SectionServiceOf(ShellViewModel shell)
        => WorkspaceServices.TryGetValue(shell, out var services)
            ? services.Item1
            : throw new InvalidOperationException("This shell was not built by TestShell.Create.");

    /// <summary>The <see cref="CalendarService"/> a shell from <see cref="Create"/> was built with.</summary>
    public static CalendarService CalendarServiceOf(ShellViewModel shell)
        => WorkspaceServices.TryGetValue(shell, out var services)
            ? services.Item2
            : throw new InvalidOperationException("This shell was not built by TestShell.Create.");

#if DEBUG
    /// <summary>
    /// Writes the <c>bb seed</c> sample set through the services this shell was built with, so
    /// captures and view-model tests see what <c>bb seed</c> writes.
    /// </summary>
    internal static BeBoosted.Desktop.Seeding.SeededWorkspace SeedWorkspaces(ShellViewModel shell)
        => BeBoosted.Desktop.Seeding.WorkspaceSeed.Populate(
            ProjectServiceOf(shell), SectionServiceOf(shell), CalendarServiceOf(shell));

    /// <summary>
    /// The sample set as it stood after Slice C, for the tests and captures written against it
    /// before Slice D added sections, Files and attachments to the same projects.
    /// </summary>
    internal static BeBoosted.Desktop.Seeding.SeededWorkspace SeedWorkspacesThroughSliceC(ShellViewModel shell)
        => BeBoosted.Desktop.Seeding.WorkspaceSeed.Populate(
            ProjectServiceOf(shell), SectionServiceOf(shell), CalendarServiceOf(shell), throughSliceC: true);
#endif

    /// <summary>
    /// A CalendarService over in-memory doubles with its own completion store. Pass
    /// <paramref name="exceptions"/> to choose the exception store it writes to; the coverage of
    /// <see cref="CreateCalendarViewModel"/> reads the same one unless told otherwise.
    /// </summary>
    public static CalendarService CreateCalendarService(
        InMemoryCalendarBlockRepository blocks,
        InMemoryTaskRepository tasks,
        IClock clock,
        InMemoryPlanningProposalRepository? proposals = null,
        IOccurrenceExceptionRepository? exceptions = null)
    {
        blocks.Tasks = tasks;
        var completions = new InMemoryOccurrenceCompletionRepository();
        var mutations = new InMemoryCalendarMutations(blocks, completions, tasks, proposals, exceptions: exceptions);
        return new CalendarService(
            blocks, completions, mutations, tasks, clock, mutations.Notes, mutations.Exceptions);
    }

    /// <summary>
    /// A CalendarViewModel over shared in-memory repositories, wiring the Daily list's
    /// full dependency set (task capture/complete, inbox query, ranks, AI review flags).
    /// Its coverage reads the exception store <paramref name="service"/> reads, unless
    /// <paramref name="exceptions"/> names another, so a rig cannot split the two by leaving
    /// the argument out.
    /// </summary>
    public static CalendarViewModel CreateCalendarViewModel(
        InMemorySettingsStore store,
        FakeClock clock,
        InMemoryTaskRepository tasks,
        InMemoryCalendarBlockRepository blocks,
        InMemoryProjectRepository projects,
        CalendarService service,
        PlanningService planning,
        InMemoryPrioritizationRepository? ranks = null,
        INoticeSink? notices = null,
        CalibrationService? calibration = null,
        InMemoryOccurrenceCompletionRepository? completions = null,
        IOccurrenceExceptionRepository? exceptions = null,
        SectionService? sections = null)
    {
        var aiPermissions = new AiPermissionSettings(store);
        var aiService = new AiService(
            new BeBoosted.Infrastructure.Ai.LocalHeuristicAiProvider(new InMemoryResourceRepository(), projects),
            new InMemoryAiProvenanceRepository(), tasks, aiPermissions, clock);
        return new CalendarViewModel(
            new AppSettings(store), clock, service, tasks, planning, projects,
            sections ?? EmptySectionService(projects, tasks, blocks, clock),
            new InboxQueryService(tasks, blocks),
            new PrioritySortService(ranks ?? new InMemoryPrioritizationRepository(), clock),
            aiService,
            new CoverageService(
                blocks, completions ?? new InMemoryOccurrenceCompletionRepository(),
                exceptions ?? ExceptionStoreOf(service), clock),
            notices ?? new StrictNoticeSink(),
            calibration);
    }

    /// <summary>
    /// A SectionService over section and item stores of its own, both empty, for a Calendar whose
    /// rig holds no items: the item picker then offers only None.
    /// </summary>
    public static SectionService EmptySectionService(
        IProjectRepository projects, ITaskRepository tasks, ICalendarBlockRepository blocks, IClock clock)
        => new(
            projects, new InMemoryProjectSectionRepository(), new InMemorySectionItemRepository(), tasks, blocks,
            new InMemorySessionOutcomeLedger(), clock, new InMemoryLogEntryRepository(),
            new InMemoryResourceRepository(), new InMemoryProjectFileRepository(), new InMemoryItemAttachmentRepository());

    /// <summary>
    /// The exception store <paramref name="service"/> was built with (it keeps it private),
    /// whichever store the rig handed it.
    /// </summary>
    private static IOccurrenceExceptionRepository ExceptionStoreOf(CalendarService service)
        => typeof(CalendarService)
                .GetField("_exceptions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.GetValue(service) as IOccurrenceExceptionRepository
            ?? throw new InvalidOperationException(
                "CalendarService no longer keeps its exception store in _exceptions; update TestShell.ExceptionStoreOf.");

    public static ShellViewModel Create(
        ISettingsStore? store = null,
        InMemoryTaskRepository? tasks = null,
        InMemoryCalendarBlockRepository? blocks = null,
        InMemoryProjectRepository? projects = null,
        InMemoryOccurrenceCompletionRepository? completions = null,
        DateOnly? today = null,
        IPrioritizationRepository? ranks = null,
        BeBoosted.Desktop.Platform.IFileRevealService? reveal = null,
        IResourceStorage? resourceStorage = null,
        IProjectMutations? projectMutations = null,
        IAiProvider? aiProvider = null,
        TestDriveHost? drive = null,
        InMemorySessionOutcomeLedger? outcomeLedger = null,
        InMemoryProjectFileRepository? files = null,
        InMemoryResourceRepository? resources = null,
        InMemoryAiProvenanceRepository? provenance = null,
        ISessionNoteRepository? notes = null,
        IClock? clock = null,
        IProjectPrioritizationRepository? projectRanks = null,
        BeBoosted.Application.Linked.IFolderSource? folderSource = null,
        ITaskRepository? deskTasks = null,
        IOccurrenceExceptionRepository? exceptions = null,
        BeBoosted.Desktop.Platform.IKeymapService? keymap = null,
        InMemoryResourceGroupRepository? groups = null,
        InMemoryAreaRepository? areas = null,
        InMemoryProjectSectionRepository? sections = null,
        InMemorySectionItemRepository? sectionItems = null)
    {
        var settingsStore = store ?? new InMemorySettingsStore();
        var settings = new AppSettings(settingsStore);
        clock ??= new FakeClock(today ?? DesignDate);
        var repository = tasks ?? new InMemoryTaskRepository();
        var blockRepository = blocks ?? new InMemoryCalendarBlockRepository();
        blockRepository.Tasks = repository;
        var completionRepository = completions ?? new InMemoryOccurrenceCompletionRepository();
        var ledgerRepository = outcomeLedger ?? new InMemorySessionOutcomeLedger();
        var taskService = new TaskService(repository, clock);
        var proposalRepository = new InMemoryPlanningProposalRepository();
        var calendarMutations = new InMemoryCalendarMutations(
            blockRepository, completionRepository, repository, proposalRepository, ledgerRepository, notes,
            exceptions);

        // One exception store: the calendar writes it, and coverage, calibration and the
        // project rows read the same one.
        var exceptionStore = calendarMutations.Exceptions;
        // The calendar checks a task's item against the same section and item stores the
        // SectionService writes, as the app's container wires it.
        var sectionRepo = sections ?? new InMemoryProjectSectionRepository();
        var itemRepo = sectionItems ?? new InMemorySectionItemRepository();
        var calendarService = new CalendarService(
            blockRepository, completionRepository, calendarMutations, repository, clock,
            calendarMutations.Notes, exceptionStore, sectionItems: itemRepo, sections: sectionRepo);
        var inboxQuery = new InboxQueryService(repository, blockRepository);
        var coverage = new CoverageService(blockRepository, completionRepository, exceptionStore, clock);
        var prioritization = ranks ?? new InMemoryPrioritizationRepository();
        var prioritySort = new PrioritySortService(prioritization, clock);
        var projectRepo = projects ?? new InMemoryProjectRepository();
        var calibration = new CalibrationService(
            ledgerRepository, blockRepository, completionRepository, exceptionStore, clock);
        // The real service, so a shell's drafts plan with the week's project tier as the app's do.
        var projectSort = new ProjectSortService(
            projectRanks ?? new InMemoryProjectPrioritizationRepository(), clock);
        var planning = new PlanningService(
            proposalRepository,
            inboxQuery, prioritization, calendarService, calendarMutations, clock,
            calibration, projectRepo, projectSort: projectSort);
        var fileRepo = files ?? new InMemoryProjectFileRepository();
        var resourceRepo = resources ?? new InMemoryResourceRepository();
        var groupRepo = groups ?? new InMemoryResourceGroupRepository();
        var areaRepo = areas ?? new InMemoryAreaRepository();

        // The service now leaves child rows to the database's ON DELETE CASCADE, so the
        // doubles have to model it or they model the very bug this seam prevents.
        projectRepo.Files = fileRepo;
        fileRepo.Resources = resourceRepo;
        fileRepo.Groups = groupRepo;
        groupRepo.Resources = resourceRepo;
        areaRepo.Projects = projectRepo;
        projectRepo.Sections = sectionRepo;
        sectionRepo.Items = itemRepo;
        // Migration 0024's cascades: a section takes its log entries, an item or a card takes its
        // attachment rows, and a card's delete clears a Writing section's note.
        var attachmentRepo = itemRepo.Attachments ?? resourceRepo.Attachments ?? new InMemoryItemAttachmentRepository();
        var logRepo = sectionRepo.Logs ??= new InMemoryLogEntryRepository();
        itemRepo.Attachments = attachmentRepo;
        resourceRepo.Attachments = attachmentRepo;
        resourceRepo.Sections = sectionRepo;
        if (repository is InMemoryTaskRepository memoryTaskRepository)
        {
            itemRepo.Tasks = memoryTaskRepository;
        }

        var storage = resourceStorage ?? new FakeResourceStorage();
        var aiPermissions = new AiPermissionSettings(settingsStore);
        var provider = aiProvider ?? new BeBoosted.Infrastructure.Ai.LocalHeuristicAiProvider(resourceRepo, projectRepo);
        var provenanceRepo = provenance ?? new InMemoryAiProvenanceRepository();
        var aiService = new AiService(
            provider, provenanceRepo, repository, aiPermissions, clock);
        var projectService = new ProjectService(
            projectRepo, fileRepo, resourceRepo, storage,
            projectMutations
                ?? new InMemoryProjectMutations(projectRepo, fileRepo, resourceRepo, repository, groupRepo, areaRepo, sectionRepo),
            new FakeIndexer(resourceRepo, clock), repository, blockRepository,
            completionRepository, exceptionStore, clock, groupRepo, areaRepo, sectionRepo, aiService,
            dataPaths: new FakeAppDataPaths());
        // One shared sink: every guarded view model reports into it, and it is the same
        // instance the shell exposes as Failures — so a test can assert on the message a
        // guard produced no matter which surface routed the failed mutation.
        var failureNotice = new FailureNotice();
        var driveHost = drive ?? new TestDriveHost(settingsStore);
        // The folder sync reads through the real reader by default: a folder-linked File's
        // tests mirror a real temp folder.
        var driveServices = new BeBoosted.Desktop.Services.DriveServices(
            driveHost.Connection, driveHost.Client,
            new BeBoosted.Application.Drive.DriveSyncService(
                driveHost.Client, driveHost.Connection, projectRepo, fileRepo, resourceRepo, groupRepo,
                projectMutations ?? new InMemoryProjectMutations(projectRepo, fileRepo, resourceRepo, repository, groupRepo, areaRepo, sectionRepo),
                storage, clock),
            new BeBoosted.Application.Linked.FolderSyncService(
                folderSource ?? new BeBoosted.Infrastructure.Linked.LocalFolderSource(),
                projectRepo, fileRepo, resourceRepo, groupRepo,
                projectMutations ?? new InMemoryProjectMutations(projectRepo, fileRepo, resourceRepo, repository, groupRepo, areaRepo, sectionRepo),
                storage, clock));
        var opener = reveal ?? new FakeFileReveal();
        var sectionService = new SectionService(
            projectRepo, sectionRepo, itemRepo, repository, blockRepository, ledgerRepository, clock, logRepo,
            resourceRepo, fileRepo, attachmentRepo);
        var shell = new ShellViewModel(
            new CalendarViewModel(
                settings, clock, calendarService, repository, planning, projectRepo, sectionService,
                inboxQuery, prioritySort, aiService, coverage, failureNotice, calibration),
            new InboxViewModel(
                taskService, calendarService, inboxQuery, projectRepo, aiService, coverage, prioritySort, repository,
                clock, failureNotice),
            new ProjectsViewModel(
                projectService, projectRepo, fileRepo, resourceRepo,
                calendarService, opener, aiService, clock, failureNotice,
                driveServices, sectionService),
            new SettingsViewModel(
                new FakePaths(), aiPermissions, new CaptureModelSettings(settingsStore),
                new ReversibleTestProtector(), failureNotice, TestDrive.Settings(settingsStore)),
            new ChatViewModel(
                aiService, aiPermissions, new CaptureModelSettings(settingsStore), projectRepo, settingsStore,
                clock, failureNotice),
            prioritySort,
            projectSort,
            aiPermissions,
            keymap ?? new BeBoosted.Desktop.Platform.DefaultKeymapService(),
            clock,
            failureNotice,
            failureNotice,
            new DeskSources(
                calendarService, deskTasks ?? repository, projectRepo, fileRepo, resourceRepo, provenanceRepo,
                projectService, opener, sectionService),
            coverage);
        ProjectServices.AddOrUpdate(shell, projectService);
        WorkspaceServices.AddOrUpdate(
            shell,
            Tuple.Create(sectionService, calendarService));
        return shell;
    }

    /// <summary>
    /// Seeds the calendar content of design frames 01/02 on the unified model: a
    /// repeating weekday class, one-off scheduled tasks across the week, two work
    /// sessions on the design date, and one completed morning session.
    /// </summary>
    public static void SeedDesignCalendar(
        InMemoryTaskRepository tasks,
        InMemoryCalendarBlockRepository blocks,
        IClock clock)
    {
        var now = clock.Now;
        var tue = DesignDate;

        void AddScheduled(string title, DateOnly date, TimeOnly start, TimeOnly end,
            BeBoosted.Domain.Scheduling.RecurrenceRule? recurrence = null)
        {
            var task = TaskItem.Create(title, now);
            tasks.Add(task);
            blocks.Add(CalendarBlock.CreateTaskSession(task.Id, date, start, end, now, recurrence));
        }

        AddScheduled("AP Economics", tue.AddDays(-8), new TimeOnly(8, 30), new TimeOnly(9, 45),
            BeBoosted.Domain.Scheduling.RecurrenceRule.Weekly(
                1, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday));
        AddScheduled("Lunch", tue, new TimeOnly(12, 0), new TimeOnly(12, 45));
        AddScheduled("DECA club meeting", tue.AddDays(1), new TimeOnly(15, 30), new TimeOnly(17, 0));
        AddScheduled("SAT practice test", tue.AddDays(4), new TimeOnly(10, 0), new TimeOnly(12, 0));
        AddScheduled("Family dinner", tue.AddDays(5), new TimeOnly(18, 0), new TimeOnly(19, 30));

        var practice = TaskItem.Create("Practice DECA role-play", now, estimatedDuration: TimeSpan.FromMinutes(90));
        var statement = TaskItem.Create("Draft personal statement", now, estimatedDuration: TimeSpan.FromMinutes(60));
        var reading = TaskItem.Create("Morning reading — econ chapter 6", now, estimatedDuration: TimeSpan.FromMinutes(40));
        tasks.Add(practice);
        tasks.Add(statement);
        tasks.Add(reading);

        blocks.Add(CalendarBlock.CreateTaskSession(practice.Id, tue, new TimeOnly(15, 30), new TimeOnly(17, 0), now));
        blocks.Add(CalendarBlock.CreateTaskSession(statement.Id, tue, new TimeOnly(19, 0), new TimeOnly(20, 0), now));

        var readingBlock = CalendarBlock.CreateTaskSession(reading.Id, tue, new TimeOnly(7, 10), new TimeOnly(7, 50), now);
        readingBlock.RecordOutcome(BlockOutcome.Done, now);
        blocks.Add(readingBlock);
        reading.Complete(now);
        tasks.Update(reading);
    }

    /// <summary>A repository pre-seeded with the four Inbox tasks shown in design frame 02.</summary>
    public static InMemoryTaskRepository SeededTasks(IClock clock)
    {
        var repository = new InMemoryTaskRepository();
        repository.Add(TaskItem.Create(
            "Finish DECA presentation", clock.Now,
            estimatedDuration: TimeSpan.FromMinutes(90), deadline: new DateOnly(2026, 8, 14)));
        repository.Add(TaskItem.Create(
            "Draft essay outline", clock.Now,
            estimatedDuration: TimeSpan.FromMinutes(60), deadline: new DateOnly(2026, 8, 16)));
        repository.Add(TaskItem.Create(
            "Review economics chapter", clock.Now,
            estimatedDuration: TimeSpan.FromMinutes(45)));
        repository.Add(TaskItem.Create(
            "Email recommendation request", clock.Now,
            estimatedDuration: TimeSpan.FromMinutes(10)));
        return repository;
    }

    private sealed class FakePaths : IAppDataPaths
    {
        public string DataDirectory => Path.Combine(Path.GetTempPath(), "beboosted-tests");

        public string LogsDirectory => Path.Combine(DataDirectory, "logs");

        public string ResourcesDirectory => Path.Combine(DataDirectory, "resources");
    }
}
