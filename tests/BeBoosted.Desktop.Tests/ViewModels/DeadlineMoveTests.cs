using System.Collections.Specialized;
using System.Globalization;
using System.Reflection;
using Avalonia.Input;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Settings;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Tasks;
using BeBoosted.Infrastructure.Ai;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Moving a deadline on the Horizon (Task G3), seen from the view models: the drop's one method
/// on the Calendar and its refusals, the one undo stack of <see cref="IUndoEntry"/> that the
/// toast and Ctrl+Z share, and the owner's condition that undoing a move re-reads the task.
/// Today is Thursday 12 November 2026, in ISO week 46 (Monday 9 to Sunday 15 November); en-US.
/// </summary>
public sealed class DeadlineMoveTests
{
    private const string Refusal = "That deadline has changed since, so the move can't be undone.";

    private static readonly DateOnly Today = new(2026, 11, 12);
    private static readonly DateOnly ThisMonday = new(2026, 11, 9);
    private static readonly DateOnly ThisFriday = new(2026, 11, 13);
    private static readonly DateOnly NextMonday = new(2026, 11, 16);
    private static readonly DateOnly NextFriday = new(2026, 11, 20);

    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    /// <summary>Every message a guard reported, in order.</summary>
    private sealed class RecordingSink : INoticeSink
    {
        public List<string> Messages { get; } = [];

        public void Report(string message) => Messages.Add(message);
    }

    /// <summary>The store the service writes through; one update fails while armed.</summary>
    private sealed class FailingTaskWrites(ITaskRepository inner) : ITaskRepository
    {
        public Exception? FailNextUpdate { get; set; }

        public void Add(TaskItem task) => inner.Add(task);

        public void Update(TaskItem task)
        {
            if (FailNextUpdate is { } failure)
            {
                FailNextUpdate = null;
                throw failure;
            }

            inner.Update(task);
        }

        public void Delete(TaskId id) => inner.Delete(id);

        public TaskItem? GetById(TaskId id) => inner.GetById(id);

        public IReadOnlyList<TaskItem> GetAll() => inner.GetAll();

        public IReadOnlyList<TaskItem> GetOpen() => inner.GetOpen();
    }

    /// <summary>
    /// Hands out a fresh copy of a task on every read and stores a copy on every write, as the
    /// SQLite store maps a fresh object per read. A write that fails after the caller changed its
    /// copy leaves what the next read sees as it was.
    /// </summary>
    private sealed class CopyOnRead(ITaskRepository inner) : ITaskRepository
    {
        public void Add(TaskItem task) => inner.Add(Copy(task));

        public void Update(TaskItem task) => inner.Update(Copy(task));

        public void Delete(TaskId id) => inner.Delete(id);

        public TaskItem? GetById(TaskId id) => inner.GetById(id) is { } task ? Copy(task) : null;

        public IReadOnlyList<TaskItem> GetAll() => [.. inner.GetAll().Select(Copy)];

        public IReadOnlyList<TaskItem> GetOpen() => [.. inner.GetOpen().Select(Copy)];

        private static TaskItem Copy(TaskItem task) => TaskItem.Rehydrate(
            task.Id, task.Title, task.EstimatedDuration, task.OriginalEstimate, task.Deadline, task.ProjectId,
            task.Constraints, task.Recurrence, task.Origin, task.ProvenanceId, task.IsCompleted, task.CompletedAt,
            task.CreatedAt, task.ModifiedAt, task.SectionItemId);
    }

    /// <summary>The Calendar's own task reads; one read of every task fails while armed.</summary>
    private sealed class FailingTaskReads(ITaskRepository inner) : ITaskRepository
    {
        public Exception? FailNextGetAll { get; set; }

        public void Add(TaskItem task) => inner.Add(task);

        public void Update(TaskItem task) => inner.Update(task);

        public void Delete(TaskId id) => inner.Delete(id);

        public TaskItem? GetById(TaskId id) => inner.GetById(id);

        public IReadOnlyList<TaskItem> GetAll()
        {
            if (FailNextGetAll is { } failure)
            {
                FailNextGetAll = null;
                throw failure;
            }

            return inner.GetAll();
        }

        public IReadOnlyList<TaskItem> GetOpen() => inner.GetOpen();
    }

    /// <summary>
    /// The whole shell, so the Horizon, the toast and Ctrl+Z are the real ones. Seed through the
    /// stores first; the shell is built on first use. It counts the Calendar's reloads (one Reset
    /// of its days per reload) and its announcements.
    /// </summary>
    private sealed class Scene
    {
        private ShellViewModel? _shell;

        public FakeClock Clock { get; } = new(Today);

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryProjectRepository Projects { get; } = new();

        public InMemoryProjectSectionRepository Sections { get; } = new();

        public InMemorySectionItemRepository Items { get; } = new();

        public ShellViewModel Shell => _shell ??= Build();

        public CalendarViewModel Calendar => Shell.Calendar;

        public int Reloads { get; private set; }

        public int Announcements { get; private set; }

        public void ResetCounts() => (Reloads, Announcements) = (0, 0);

        public Project AddProject(string name)
        {
            var project = Project.Create(name, "#7B8FA6", Clock.Now);
            Projects.Add(project);
            return project;
        }

        public TaskItem AddTask(string title, DateOnly? deadline, int? minutes = 60, ProjectId? projectId = null)
        {
            var task = TaskItem.Create(
                title, Clock.Now,
                estimatedDuration: minutes is { } m ? TimeSpan.FromMinutes(m) : null,
                deadline: deadline,
                projectId: projectId);
            Tasks.Add(task);
            return task;
        }

        public TaskItem Stored(TaskItem task) => Assert.IsType<TaskItem>(Tasks.GetById(task.Id));

        /// <summary>A Tracker item in <paramref name="project"/>, written straight to the stores.</summary>
        public SectionItem AddItem(Project project, string title)
        {
            var section = ProjectSection.Create(project.Id, SectionKind.Tracker, "Drafts", null, 0, Clock.Now);
            Sections.Add(section);
            var item = SectionItem.Create(section.Id, title, 0, Clock.Now);
            Items.Add(item);
            return item;
        }

        /// <summary>A task in <paramref name="project"/> linked to <paramref name="item"/>.</summary>
        public TaskItem AddLinkedTask(string title, DateOnly deadline, Project project, SectionItem item)
        {
            var task = TaskItem.Create(
                title, Clock.Now, estimatedDuration: TimeSpan.FromMinutes(60), deadline: deadline, projectId: project.Id);
            task.LinkItem(item.Id, Clock.Now);
            Tasks.Add(task);
            return task;
        }

        public HorizonDeadlineViewModel Deadline(TaskItem task)
            => Assert.Single(Shell.Horizon.Weeks.SelectMany(week => week.Deadlines), d => d.TaskId == task.Id);

        public HorizonWeekViewModel Week(DateOnly monday) => Assert.Single(Shell.Horizon.Weeks, week => week.Monday == monday);

        private ShellViewModel Build()
        {
            var shell = TestShell.Create(
                tasks: Tasks, blocks: Blocks, projects: Projects, today: Today, sections: Sections, sectionItems: Items);
            shell.Calendar.DataChanged += () => Announcements++;
            shell.Calendar.Days.CollectionChanged += (_, e) =>
            {
                if (e.Action == NotifyCollectionChangedAction.Reset)
                {
                    Reloads++;
                }
            };
            return shell;
        }
    }

    /// <summary>
    /// The Calendar alone over the in-memory doubles, with a sink that records every report and
    /// direct access to the service, for edits made behind the move's back.
    /// </summary>
    private sealed class Harness
    {
        /// <param name="copyOnRead">The service reads and writes tasks through <see cref="CopyOnRead"/>.</param>
        /// <param name="failableReads">The Calendar reads its tasks through <see cref="Reads"/>.</param>
        public Harness(bool copyOnRead = false, bool failableReads = false)
        {
            Reads = new FailingTaskReads(Tasks);
            Blocks = new InMemoryCalendarBlockRepository { Tasks = Tasks };
            Writes = new FailingTaskWrites(copyOnRead ? new CopyOnRead(Tasks) : Tasks);
            var completions = new InMemoryOccurrenceCompletionRepository();
            var proposals = new InMemoryPlanningProposalRepository();
            var mutations = new InMemoryCalendarMutations(Blocks, completions, Writes, proposals);
            Service = new CalendarService(Blocks, completions, mutations, Writes, Clock, mutations.Notes, mutations.Exceptions);
            var planning = new PlanningService(
                proposals, new InboxQueryService(Tasks, Blocks),
                new InMemoryPrioritizationRepository(), Service, mutations, Clock);
            Calendar = failableReads
                ? CalendarReadingThrough(Reads, planning, completions, mutations.Exceptions)
                : TestShell.CreateCalendarViewModel(
                    new InMemorySettingsStore(), Clock, Tasks, Blocks, Projects, Service, planning,
                    notices: Notices, completions: completions, exceptions: mutations.Exceptions);
            Calendar.DataChanged += () => Announcements++;
        }

        /// <summary>The Calendar's task reads, when the harness was built with failable reads.</summary>
        public FailingTaskReads Reads { get; }

        public FakeClock Clock { get; } = new(Today);

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; }

        public InMemoryProjectRepository Projects { get; } = new();

        public FailingTaskWrites Writes { get; }

        public CalendarService Service { get; }

        public CalendarViewModel Calendar { get; }

        public RecordingSink Notices { get; } = new();

        public int Announcements { get; private set; }

        public void ResetCounts() => Announcements = 0;

        public TaskItem AddTask(string title, DateOnly? deadline, int? minutes = 60)
        {
            var task = TaskItem.Create(
                title, Clock.Now,
                estimatedDuration: minutes is { } m ? TimeSpan.FromMinutes(m) : null,
                deadline: deadline);
            Tasks.Add(task);
            return task;
        }

        public Project AddProject(string name)
        {
            var project = Project.Create(name, "#7B8FA6", Clock.Now);
            Projects.Add(project);
            return project;
        }

        public TaskItem Stored(TaskItem task) => Assert.IsType<TaskItem>(Tasks.GetById(task.Id));

        /// <summary>The toast's Undo button runs this command; Ctrl+Z reaches the same method.</summary>
        public void Undo() => Calendar.UndoNewestEntryCommand.Execute(null);

        /// <summary>
        /// The Calendar as <see cref="TestShell.CreateCalendarViewModel"/> builds it, except that its
        /// own task reads go through <paramref name="tasks"/>; everything else reads the store.
        /// </summary>
        private CalendarViewModel CalendarReadingThrough(
            ITaskRepository tasks, PlanningService planning, InMemoryOccurrenceCompletionRepository completions,
            IOccurrenceExceptionRepository exceptions)
        {
            var store = new InMemorySettingsStore();
            var ai = new AiService(
                new LocalHeuristicAiProvider(new InMemoryResourceRepository(), Projects),
                new InMemoryAiProvenanceRepository(), Tasks, new AiPermissionSettings(store), Clock);
            return new CalendarViewModel(
                new AppSettings(store), Clock, Service, tasks, planning, Projects,
                TestShell.EmptySectionService(Projects, Tasks, Blocks, Clock),
                new InboxQueryService(Tasks, Blocks),
                new PrioritySortService(new InMemoryPrioritizationRepository(), Clock),
                ai, new CoverageService(Blocks, completions, exceptions, Clock), Notices);
        }
    }

    // ---- The move ----

    [Fact]
    public void ADrop_OnALaterWeek_MovesTheDeadlineToTheSameWeekday_ToastsIt_ReloadsAndAnnouncesOnce_AndTheHorizonShowsItThere()
    {
        using var culture = new EnglishCulture();
        var scene = new Scene();
        var thesis = scene.AddProject("Thesis");
        var essay = scene.AddTask("Essay", ThisFriday, minutes: 90, projectId: thesis.Id);
        var deadline = scene.Deadline(essay);
        var nextWeek = scene.Week(NextMonday);
        Assert.True(scene.Shell.Horizon.CanMove(deadline, nextWeek));
        scene.ResetCounts();

        var moved = scene.Shell.Horizon.Move(deadline, nextWeek);

        Assert.True(moved);
        var stored = scene.Stored(essay);
        Assert.Equal(NextFriday, stored.Deadline);
        Assert.Equal("Essay", stored.Title);
        Assert.Equal(thesis.Id, stored.ProjectId);
        Assert.Equal(TimeSpan.FromMinutes(90), stored.EstimatedDuration);
        Assert.Equal(1, scene.Reloads);
        Assert.Equal(1, scene.Announcements);
        Assert.True(scene.Calendar.IsUndoToastVisible);
        Assert.True(scene.Calendar.IsUndoAvailable);
        Assert.Equal("Moved the deadline of “Essay” to Fri, Nov 20", scene.Calendar.UndoToastText);
        Assert.False(scene.Week(ThisMonday).HasDeadlines);
        Assert.Equal(NextFriday, Assert.Single(scene.Week(NextMonday).Deadlines).Deadline);
        Assert.False(scene.Shell.Failures.HasMessage);
    }

    [Fact]
    public void ADrop_OnTheDeadlinesOwnWeek_OrOntoADayBeforeToday_WritesNothing_AndShowsNothing()
    {
        var scene = new Scene();
        var essay = scene.AddTask("Essay", ThisFriday); // onto its own week
        var lab = scene.AddTask("Lab report", NextMonday); // this week's Monday is before today
        var horizon = scene.Shell.Horizon;
        scene.ResetCounts();

        Assert.False(horizon.CanMove(scene.Deadline(essay), scene.Week(ThisMonday)));
        Assert.False(horizon.Move(scene.Deadline(essay), scene.Week(ThisMonday)));
        Assert.False(horizon.CanMove(scene.Deadline(lab), scene.Week(ThisMonday)));
        Assert.False(horizon.Move(scene.Deadline(lab), scene.Week(ThisMonday)));

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Equal(NextMonday, scene.Stored(lab).Deadline);
        Assert.Equal(0, scene.Reloads);
        Assert.Equal(0, scene.Announcements);
        Assert.False(scene.Calendar.IsUndoToastVisible);
        Assert.Empty(scene.Calendar.UndoEntries);
        Assert.False(scene.Shell.Failures.HasMessage);
    }

    [Fact]
    public void ADrop_ThatLandsOnTodayItself_IsAMove()
    {
        var scene = new Scene();
        var quiz = scene.AddTask("Quiz", new DateOnly(2026, 11, 19)); // next Thursday
        var thisWeek = scene.Week(ThisMonday);

        Assert.True(scene.Shell.Horizon.CanMove(scene.Deadline(quiz), thisWeek));
        Assert.True(scene.Shell.Horizon.Move(scene.Deadline(quiz), thisWeek));

        Assert.Equal(Today, scene.Stored(quiz).Deadline);
    }

    /// <summary>
    /// The Horizon reloads on every announcement, so a drop it offers describes the store. A drop
    /// that no longer does (the task gone, complete, or its deadline changed behind an unannounced
    /// write) writes nothing: moving it would act on what the Horizon showed, not on the task.
    /// </summary>
    [Fact]
    public void ADrop_ForATaskTheHorizonNoLongerDescribes_WritesNothing_AndShowsNothing()
    {
        var harness = new Harness();
        var gone = harness.AddTask("Gone", ThisFriday);
        var done = harness.AddTask("Done", ThisFriday);
        var moved = harness.AddTask("Moved", ThisFriday);
        harness.Service.DeleteTask(gone.Id);
        harness.Service.CompleteTask(done.Id);
        harness.Service.UpdateTaskDetails(
            moved.Id, new TaskDetailsRequest("Moved", null, new DateOnly(2026, 12, 1), TimeSpan.FromMinutes(60), null));
        harness.ResetCounts();

        Assert.False(harness.Calendar.MoveDeadline(gone.Id, ThisFriday, NextMonday));
        Assert.False(harness.Calendar.MoveDeadline(done.Id, ThisFriday, NextMonday));
        Assert.False(harness.Calendar.MoveDeadline(moved.Id, ThisFriday, NextMonday));

        Assert.Null(harness.Tasks.GetById(gone.Id));
        Assert.Equal(ThisFriday, harness.Stored(done).Deadline);
        Assert.Equal(new DateOnly(2026, 12, 1), harness.Stored(moved).Deadline);
        Assert.Equal(0, harness.Announcements);
        Assert.Empty(harness.Notices.Messages);
        Assert.Empty(harness.Calendar.UndoEntries);
        Assert.False(harness.Calendar.IsUndoToastVisible);
    }

    [Fact]
    public void AStorageFailureOnTheMove_ReportsThroughTheGuard_AndPushesNoEntry()
    {
        var harness = new Harness();
        var essay = harness.AddTask("Essay", ThisFriday);
        harness.Writes.FailNextUpdate = new SqliteException("database is locked", 5);

        var moved = harness.Calendar.MoveDeadline(essay.Id, ThisFriday, NextMonday);

        Assert.False(moved);
        var message = Assert.Single(harness.Notices.Messages);
        Assert.Contains("didn't save", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("database is locked", message, StringComparison.Ordinal);
        Assert.Empty(harness.Calendar.UndoEntries);
        Assert.False(harness.Calendar.IsUndoToastVisible);
        Assert.Equal(0, harness.Announcements);
    }

    // ---- Undo ----

    [Fact]
    public void UndoFromTheToast_RestoresTheOldDate_RemovesTheEntry_ReloadsAndAnnouncesOnce()
    {
        var scene = new Scene();
        var essay = scene.AddTask("Essay", ThisFriday);
        Assert.True(scene.Shell.Horizon.Move(scene.Deadline(essay), scene.Week(NextMonday)));
        scene.ResetCounts();

        scene.Calendar.UndoNewestEntryCommand.Execute(null); // the toast's Undo button

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Empty(scene.Calendar.UndoEntries);
        Assert.False(scene.Calendar.IsUndoToastVisible);
        Assert.Equal(1, scene.Reloads);
        Assert.Equal(1, scene.Announcements);
        Assert.Equal(ThisFriday, Assert.Single(scene.Week(ThisMonday).Deadlines).Deadline);
        Assert.False(scene.Shell.Failures.HasMessage);
    }

    [Fact]
    public void UndoFromCtrlZ_RestoresTheOldDate_AndRemovesTheEntry_SoASecondPressDoesNothing()
    {
        var scene = new Scene();
        var essay = scene.AddTask("Essay", ThisFriday);
        Assert.True(scene.Shell.Horizon.Move(scene.Deadline(essay), scene.Week(NextMonday)));

        scene.Shell.UndoNewestEntryCommand.Execute(null); // Ctrl+Z

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Empty(scene.Calendar.UndoEntries);
        scene.ResetCounts();

        scene.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Equal(0, scene.Announcements);
        Assert.False(scene.Shell.Failures.HasMessage);
    }

    // ---- A task's item rides along ----

    [Fact]
    public void ADeadlineMove_KeepsTheTasksItem()
    {
        var scene = new Scene();
        var thesis = scene.AddProject("Thesis");
        var draft = scene.AddItem(thesis, "Second draft");
        var essay = scene.AddLinkedTask("Essay", ThisFriday, thesis, draft);

        Assert.True(scene.Shell.Horizon.Move(scene.Deadline(essay), scene.Week(NextMonday)));

        var stored = scene.Stored(essay);
        Assert.Equal(NextFriday, stored.Deadline);
        Assert.Equal(draft.Id, stored.SectionItemId);
        Assert.False(scene.Shell.Failures.HasMessage);
    }

    [Fact]
    public void UndoingADeadlineMove_KeepsTheTasksItem()
    {
        var scene = new Scene();
        var thesis = scene.AddProject("Thesis");
        var draft = scene.AddItem(thesis, "Second draft");
        var essay = scene.AddLinkedTask("Essay", ThisFriday, thesis, draft);
        Assert.True(scene.Shell.Horizon.Move(scene.Deadline(essay), scene.Week(NextMonday)));

        scene.Calendar.UndoNewestEntryCommand.Execute(null);

        var stored = scene.Stored(essay);
        Assert.Equal(ThisFriday, stored.Deadline);
        Assert.Equal(draft.Id, stored.SectionItemId);
        Assert.False(scene.Shell.Failures.HasMessage);
    }

    [Fact]
    public void UndoAfterALaterEditOfTheTitleProjectAndEstimate_KeepsThem_AndRestoresOnlyTheDate()
    {
        var harness = new Harness();
        var essay = harness.AddTask("Essay", ThisFriday, minutes: 90);
        var thesis = harness.AddProject("Thesis");
        Assert.True(harness.Calendar.MoveDeadline(essay.Id, ThisFriday, NextMonday));
        harness.Service.UpdateTaskDetails(
            essay.Id, new TaskDetailsRequest("Essay, final draft", thesis.Id, NextFriday, TimeSpan.FromMinutes(150), null));

        harness.Undo();

        var stored = harness.Stored(essay);
        Assert.Equal(ThisFriday, stored.Deadline);
        Assert.Equal("Essay, final draft", stored.Title);
        Assert.Equal(thesis.Id, stored.ProjectId);
        Assert.Equal(TimeSpan.FromMinutes(150), stored.EstimatedDuration);
        Assert.Empty(harness.Notices.Messages);
        Assert.Empty(harness.Calendar.UndoEntries);
    }

    [Fact]
    public void UndoAfterTheDeadlineChangedSince_ChangesNothing_ReportsTheRefusalOnce_AndRemovesTheEntry()
    {
        var harness = new Harness();
        var essay = harness.AddTask("Essay", ThisFriday);
        Assert.True(harness.Calendar.MoveDeadline(essay.Id, ThisFriday, NextMonday));
        var later = new DateOnly(2026, 12, 1);
        harness.Service.UpdateTaskDetails(essay.Id, new TaskDetailsRequest("Essay", null, later, TimeSpan.FromMinutes(60), null));
        harness.ResetCounts();

        harness.Undo();

        Assert.Equal(later, harness.Stored(essay).Deadline);
        Assert.Equal([Refusal], harness.Notices.Messages);
        Assert.Empty(harness.Calendar.UndoEntries);
        Assert.Equal(0, harness.Announcements);
        // The toast no longer offers an undo that is gone: a click would reach an older entry.
        Assert.False(harness.Calendar.IsUndoToastVisible);

        harness.Undo(); // nothing is left to try, and nothing more is said

        Assert.Equal(later, harness.Stored(essay).Deadline);
        Assert.Single(harness.Notices.Messages);
    }

    [Fact]
    public void UndoWhenTheTaskIsGone_ChangesNothing_ReportsTheRefusalOnce_AndRemovesTheEntry()
    {
        var harness = new Harness();
        var essay = harness.AddTask("Essay", ThisFriday);
        Assert.True(harness.Calendar.MoveDeadline(essay.Id, ThisFriday, NextMonday));
        harness.Service.DeleteTask(essay.Id);
        harness.ResetCounts();

        harness.Undo();

        Assert.Null(harness.Tasks.GetById(essay.Id));
        Assert.Equal([Refusal], harness.Notices.Messages);
        Assert.Empty(harness.Calendar.UndoEntries);
        Assert.Equal(0, harness.Announcements);
    }

    [Fact]
    public void UndoWhenTheTaskIsComplete_ChangesNothing_ReportsTheRefusalOnce_AndRemovesTheEntry()
    {
        var harness = new Harness();
        var essay = harness.AddTask("Essay", ThisFriday);
        Assert.True(harness.Calendar.MoveDeadline(essay.Id, ThisFriday, NextMonday));
        harness.Service.CompleteTask(essay.Id);
        harness.ResetCounts();

        harness.Undo();

        var stored = harness.Stored(essay);
        Assert.True(stored.IsCompleted);
        Assert.Equal(NextFriday, stored.Deadline);
        Assert.Equal([Refusal], harness.Notices.Messages);
        Assert.Empty(harness.Calendar.UndoEntries);
        Assert.Equal(0, harness.Announcements);
    }

    /// <summary>
    /// A storage failure is not a refusal: it says nothing about whether the move can be undone,
    /// and a retry reads the task afresh. The entry stays, as an approval's does.
    /// </summary>
    [Fact]
    public void AStorageFailureOnADeadlineUndo_ReportsThroughTheGuard_AndKeepsTheEntryForARetry()
    {
        var harness = new Harness();
        var essay = harness.AddTask("Essay", ThisFriday);
        Assert.True(harness.Calendar.MoveDeadline(essay.Id, ThisFriday, NextMonday));
        harness.Writes.FailNextUpdate = new SqliteException("database is locked", 5);
        harness.ResetCounts();

        harness.Undo();

        var message = Assert.Single(harness.Notices.Messages);
        Assert.Contains("didn't save", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("database is locked", message, StringComparison.Ordinal);
        var entry = Assert.IsType<DeadlineMoveUndoEntry>(Assert.Single(harness.Calendar.UndoEntries));
        Assert.Equal(essay.Id, entry.TaskId);
        Assert.Equal(0, harness.Announcements);
    }

    /// <summary>
    /// The retry the kept entry is for. The service reads a fresh copy of the task each time, as
    /// SQLite does, so the failed write leaves the store at the moved date and the second undo
    /// decides afresh.
    /// </summary>
    [Fact]
    public void AStorageFailureOnADeadlineUndo_KeepsTheEntry_AndASecondUndoRestoresTheOldDateAndRemovesIt()
    {
        var harness = new Harness(copyOnRead: true);
        var essay = harness.AddTask("Essay", ThisFriday);
        Assert.True(harness.Calendar.MoveDeadline(essay.Id, ThisFriday, NextMonday));
        harness.Writes.FailNextUpdate = new SqliteException("database is locked", 5);
        harness.ResetCounts();

        harness.Undo();

        Assert.Contains("didn't save", Assert.Single(harness.Notices.Messages), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(NextFriday, harness.Stored(essay).Deadline);
        var entry = Assert.IsType<DeadlineMoveUndoEntry>(Assert.Single(harness.Calendar.UndoEntries));
        Assert.Equal(essay.Id, entry.TaskId);
        Assert.Equal(0, harness.Announcements);

        harness.Undo();

        Assert.Equal(ThisFriday, harness.Stored(essay).Deadline);
        Assert.Empty(harness.Calendar.UndoEntries);
        Assert.Single(harness.Notices.Messages); // nothing more was said
        Assert.Equal(1, harness.Announcements);
    }

    // ---- One stack, two kinds ----

    [Fact]
    public void AnApproval_ThenADeadlineMove_CtrlZUndoesTheMoveFirst_ThenTheApproval()
    {
        var scene = new Scene();
        scene.AddTask("Outline", null);
        var essay = scene.AddTask("Essay", ThisFriday);
        scene.Shell.PlanCommand.Execute(null);
        scene.Calendar.ApproveDraftCommand.Execute(null);
        var approved = scene.Blocks.GetAll().Count;
        Assert.NotEqual(0, approved);
        Assert.True(scene.Shell.Horizon.Move(scene.Deadline(essay), scene.Week(NextMonday)));

        scene.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Equal(approved, scene.Blocks.GetAll().Count);
        Assert.False(scene.Calendar.HasDraft);

        scene.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Empty(scene.Blocks.GetAll());
        Assert.True(scene.Calendar.HasDraft);
        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Empty(scene.Calendar.UndoEntries);
    }

    [Fact]
    public void ADeadlineMove_ThenAnApproval_CtrlZUndoesTheApprovalFirst_ThenTheMove()
    {
        var scene = new Scene();
        scene.AddTask("Outline", null);
        var essay = scene.AddTask("Essay", ThisFriday);
        Assert.True(scene.Shell.Horizon.Move(scene.Deadline(essay), scene.Week(NextMonday)));
        scene.Shell.PlanCommand.Execute(null);
        scene.Calendar.ApproveDraftCommand.Execute(null);
        Assert.NotEmpty(scene.Blocks.GetAll());

        scene.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Empty(scene.Blocks.GetAll());
        Assert.True(scene.Calendar.HasDraft);
        Assert.Equal(NextFriday, scene.Stored(essay).Deadline);

        scene.Shell.UndoNewestEntryCommand.Execute(null);

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Empty(scene.Calendar.UndoEntries);
    }

    [Fact]
    public void BothKindsAreUndoEntries_AndTheDeadlineEntryHoldsOnlyTheTaskIdAndTheTwoDates()
    {
        using var culture = new EnglishCulture();
        var scene = new Scene();
        scene.AddTask("Outline", null);
        var essay = scene.AddTask("Essay", ThisFriday);
        scene.Shell.PlanCommand.Execute(null);
        scene.Calendar.ApproveDraftCommand.Execute(null);
        var approvalToast = scene.Calendar.UndoToastText;
        Assert.True(scene.Shell.Horizon.Move(scene.Deadline(essay), scene.Week(NextMonday)));

        Assert.Collection(
            scene.Calendar.UndoEntries,
            entry => Assert.Equal(approvalToast, Assert.IsType<ApprovalUndoEntry>(entry).Description),
            entry =>
            {
                var move = Assert.IsType<DeadlineMoveUndoEntry>(entry);
                Assert.Equal(essay.Id, move.TaskId);
                Assert.Equal(ThisFriday, move.OldDate);
                Assert.Equal(NextFriday, move.NewDate);
                Assert.Equal("Moved the deadline of “Essay” to Fri, Nov 20", move.Description);
            });

        // The owner's shape: exactly a description and an undo.
        Assert.Equal(["Description"], typeof(IUndoEntry).GetProperties().Select(p => p.Name));
        Assert.Equal(["Undo", "get_Description"], typeof(IUndoEntry).GetMethods().Select(m => m.Name).Order(StringComparer.Ordinal));

        // The task id and the two dates are its only task state, beside the one string of its text
        // fixed at the move (H3, ruling 4); the service is how it reads and writes.
        var state = typeof(DeadlineMoveUndoEntry)
            .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(field => field.FieldType)
            .Where(type => type != typeof(CalendarService))
            .ToList();
        Assert.Equal(4, state.Count);
        Assert.Single(state, type => type == typeof(TaskId));
        Assert.Equal(2, state.Count(type => type == typeof(DateOnly)));
        Assert.Single(state, type => type == typeof(string));
    }

    // ---- Mixed stacks: an approval pruned or withdrawn beside a move ----

    /// <summary>Plans the Inbox and approves Outline's proposal alone, so the approval holds its one block.</summary>
    private static void ApproveOutlineAlone(Scene scene)
    {
        scene.Shell.PlanCommand.Execute(null);
        var proposal = scene.Calendar.Days.SelectMany(day => day.Blocks)
            .Single(block => block.IsProposal && block.Title == "Outline");
        scene.Calendar.ApproveProposalBlock(proposal.Id);
        Assert.IsType<ApprovalUndoEntry>(scene.Calendar.UndoEntries[^1]);
    }

    /// <summary>Deletes a task through the editor, as a person does; its approved block goes with it.</summary>
    private static void DeleteThroughTheEditor(Scene scene, TaskItem task)
    {
        scene.Calendar.OpenTaskEditorForTask(task.Id);
        var editor = Assert.IsType<WholeTaskEditorViewModel>(scene.Calendar.ActiveTaskEditor);
        editor.RequestDeleteCommand.Execute(null);
        editor.ConfirmPromptCommand.Execute(null);
        Assert.Null(scene.Tasks.GetById(task.Id));
    }

    [Fact]
    public void AMoveUnderAnApproval_WhenTheApprovalIsPrunedToNothing_CtrlZReachesTheMoveAfterTheDelete()
    {
        var scene = new Scene();
        var outline = scene.AddTask("Outline", null);
        var essay = scene.AddTask("Essay", ThisFriday);
        Assert.True(scene.Shell.Horizon.Move(scene.Deadline(essay), scene.Week(NextMonday)));
        ApproveOutlineAlone(scene);
        Assert.True(scene.Calendar.IsUndoToastVisible);

        DeleteThroughTheEditor(scene, outline);

        // The approval is pruned; the delete is an entry of its own (H3c), and the toast offers it.
        Assert.Collection(
            scene.Calendar.UndoEntries,
            entry => Assert.IsType<DeadlineMoveUndoEntry>(entry),
            entry => Assert.IsType<DeleteTaskUndoEntry>(entry));
        Assert.True(scene.Calendar.IsUndoToastVisible);
        Assert.Equal(scene.Calendar.UndoEntries[^1].Description, scene.Calendar.UndoToastText);

        scene.Shell.UndoNewestEntryCommand.Execute(null); // Ctrl+Z: the delete
        Assert.Equal("Outline", scene.Stored(outline).Title);
        scene.Shell.UndoNewestEntryCommand.Execute(null); // Ctrl+Z: the move

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Empty(scene.Calendar.UndoEntries);
        Assert.False(scene.Shell.Failures.HasMessage);
    }

    [Fact]
    public void AMoveAboveAnApproval_WhenTheApprovalIsPruned_StaysUndoable()
    {
        using var culture = new EnglishCulture();
        var scene = new Scene();
        var outline = scene.AddTask("Outline", null);
        var essay = scene.AddTask("Essay", ThisFriday);
        ApproveOutlineAlone(scene);
        Assert.True(scene.Shell.Horizon.Move(scene.Deadline(essay), scene.Week(NextMonday)));

        DeleteThroughTheEditor(scene, outline);

        // The approval is pruned and the move stays; the delete is an entry of its own (H3c), the
        // newest, so the move is undone directly, as a row of the ledger will.
        var move = Assert.IsType<DeadlineMoveUndoEntry>(scene.Calendar.UndoEntries[0]);
        Assert.IsType<DeleteTaskUndoEntry>(Assert.Single(scene.Calendar.UndoEntries, entry => entry is not DeadlineMoveUndoEntry));
        Assert.Equal("Moved the deadline of “Essay” to Fri, Nov 20", move.Description);

        scene.Calendar.UndoEntry(move);

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.IsType<DeleteTaskUndoEntry>(Assert.Single(scene.Calendar.UndoEntries));
    }

    [Fact]
    public void AMoveUnderAnApproval_WhenAReplacementDraftWithdrawsTheApproval_TheToastHides_AndCtrlZReachesTheMove()
    {
        var scene = new Scene();
        scene.AddTask("Outline", null);
        var essay = scene.AddTask("Essay", ThisFriday);
        Assert.True(scene.Shell.Horizon.Move(scene.Deadline(essay), scene.Week(NextMonday)));
        scene.Shell.PlanCommand.Execute(null);
        scene.Calendar.ApproveDraftCommand.Execute(null);
        Assert.IsType<ApprovalUndoEntry>(scene.Calendar.UndoEntries[^1]);
        Assert.True(scene.Calendar.IsUndoToastVisible);
        scene.AddTask("Vocab review", null);

        scene.Shell.PlanCommand.Execute(null); // a replacement draft

        Assert.IsType<DeadlineMoveUndoEntry>(Assert.Single(scene.Calendar.UndoEntries));
        Assert.False(scene.Calendar.IsUndoToastVisible);

        scene.Shell.UndoNewestEntryCommand.Execute(null); // Ctrl+Z

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Empty(scene.Calendar.UndoEntries);
        Assert.False(scene.Shell.Failures.HasMessage);
    }

    [Fact]
    public void AMoveAboveAnApproval_WhenAReplacementDraftWithdrawsTheApproval_KeepsItsToast()
    {
        using var culture = new EnglishCulture();
        var scene = new Scene();
        scene.AddTask("Outline", null);
        var essay = scene.AddTask("Essay", ThisFriday);
        scene.Shell.PlanCommand.Execute(null);
        scene.Calendar.ApproveDraftCommand.Execute(null);
        Assert.True(scene.Shell.Horizon.Move(scene.Deadline(essay), scene.Week(NextMonday)));
        scene.AddTask("Vocab review", null);

        scene.Shell.PlanCommand.Execute(null); // a replacement draft

        Assert.IsType<DeadlineMoveUndoEntry>(Assert.Single(scene.Calendar.UndoEntries));
        Assert.True(scene.Calendar.IsUndoToastVisible);
        Assert.True(scene.Calendar.IsUndoAvailable);
        Assert.Equal("Moved the deadline of “Essay” to Fri, Nov 20", scene.Calendar.UndoToastText);

        scene.Calendar.UndoNewestEntryCommand.Execute(null); // the toast's Undo

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Empty(scene.Calendar.UndoEntries);
    }

    /// <summary>
    /// A replacement draft withdraws the approval its toast offers. When the reload that follows
    /// fails, nothing prunes: the toast must already have stopped offering Undo, or a click would
    /// undo the move underneath under the approval's words ("Approved plan · …").
    /// </summary>
    [Fact]
    public void AReplacementDraftWhoseReloadFails_StopsOfferingTheWithdrawnApproval_AndKeepsTheMoveUnderIt()
    {
        var harness = new Harness(failableReads: true);
        harness.AddTask("Outline", null);
        var essay = harness.AddTask("Essay", ThisFriday);
        Assert.True(harness.Calendar.MoveDeadline(essay.Id, ThisFriday, NextMonday));
        harness.Calendar.CreateDraft(PlanningPeriod.ForWeek(Today));
        harness.Calendar.ApproveDraftCommand.Execute(null);
        Assert.IsType<ApprovalUndoEntry>(harness.Calendar.UndoEntries[^1]);
        Assert.True(harness.Calendar.IsUndoToastVisible);
        Assert.True(harness.Calendar.IsUndoAvailable);
        harness.AddTask("Vocab review", null);
        harness.Reads.FailNextGetAll = new SqliteException("database is locked", 5);

        // Today's draft switches the view, and the reload that switch runs fails.
        harness.Calendar.CreateDraft(PlanningPeriod.ForToday(Today));

        Assert.Single(harness.Notices.Messages);
        Assert.False(harness.Calendar.IsUndoToastVisible && harness.Calendar.IsUndoAvailable, "the toast still offers Undo");
        var move = Assert.IsType<DeadlineMoveUndoEntry>(Assert.Single(harness.Calendar.UndoEntries));
        Assert.Equal(essay.Id, move.TaskId);
        Assert.Equal(NextFriday, harness.Stored(essay).Deadline);
    }

    // ---- Any day of the target week ----

    [Fact]
    public void DeadlineMoveTarget_GivesTheSameAnswer_ForEveryDayOfTheTargetWeek()
    {
        (DateOnly Deadline, DateOnly TargetMonday, DateOnly? Expected)[] cases =
        [
            (ThisFriday, NextMonday, NextFriday), // another week: its Friday
            (ThisFriday, ThisMonday, null), // its own week
            (NextMonday, ThisMonday, null), // this week's Monday is before today
        ];

        foreach (var (deadline, targetMonday, expected) in cases)
        {
            Assert.All(
                Enumerable.Range(0, 7).Select(day => targetMonday.AddDays(day)),
                day => Assert.Equal(expected, CalendarViewModel.DeadlineMoveTarget(deadline, day, Today)));
        }
    }

    // ---- Only while the Calendar shows ----

    /// <summary>
    /// The move's undo toast lives in the Calendar section, so off it the Horizon offers no move:
    /// a week the Calendar would take is refused there, and taken again on the way back.
    /// </summary>
    [Theory]
    [InlineData(AppSection.Projects)]
    [InlineData(AppSection.Settings)]
    public void OffTheCalendar_CanMoveIsFalse_ForAWeekThatIsValidOnTheCalendar(AppSection section)
    {
        var scene = new Scene();
        var essay = scene.AddTask("Essay", ThisFriday);
        var horizon = scene.Shell.Horizon;
        Assert.True(horizon.CanMove(scene.Deadline(essay), scene.Week(NextMonday)));

        scene.Shell.NavigateCommand.Execute(section);

        Assert.False(horizon.CanMove(scene.Deadline(essay), scene.Week(NextMonday)));
        Assert.All(horizon.Weeks, week => Assert.False(horizon.CanMove(scene.Deadline(essay), week)));

        scene.Shell.NavigateCommand.Execute(AppSection.Calendar);

        Assert.True(horizon.CanMove(scene.Deadline(essay), scene.Week(NextMonday)));
    }

    [Fact]
    public void OffTheCalendar_AMoveAskedForDirectly_WritesNothing_PushesNoEntry_ShowsNoToast_AndAnnouncesNothing()
    {
        var scene = new Scene();
        var essay = scene.AddTask("Essay", ThisFriday);
        var deadline = scene.Deadline(essay);
        var nextWeek = scene.Week(NextMonday);
        scene.Shell.NavigateCommand.Execute(AppSection.Projects);
        scene.ResetCounts();

        Assert.False(scene.Shell.Horizon.Move(deadline, nextWeek));

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Empty(scene.Calendar.UndoEntries);
        Assert.False(scene.Calendar.IsUndoToastVisible);
        Assert.Equal(0, scene.Announcements);
        Assert.Equal(0, scene.Reloads);
        Assert.False(scene.Shell.Failures.HasMessage);
    }

    // ---- A drop that writes nothing ----

    /// <summary>
    /// A drop the Horizon offered for a task changed behind its back (an unannounced write) writes
    /// nothing, and the Horizon reloads, so it stops showing the line the task no longer has and
    /// the same drop cannot be repeated.
    /// </summary>
    [Fact]
    public void AStaleDrop_ReloadsTheHorizon_SoItNoLongerShowsTheLineTheTaskNoLongerHas()
    {
        var scene = new Scene();
        var done = scene.AddTask("Done", ThisFriday);
        var redated = scene.AddTask("Re-dated", ThisFriday);
        var later = new DateOnly(2026, 12, 1);
        var horizon = scene.Shell.Horizon;
        var doneLine = scene.Deadline(done);
        scene.ResetCounts();

        scene.Stored(done).Complete(scene.Clock.Now); // behind the Horizon's back: nothing announces it
        Assert.True(horizon.CanMove(doneLine, scene.Week(NextMonday)));
        Assert.False(horizon.Move(doneLine, scene.Week(NextMonday)));

        Assert.Null(horizon.FindDeadline(done.Id));

        var redatedLine = scene.Deadline(redated);
        scene.Stored(redated).SetDeadline(later, scene.Clock.Now);
        Assert.False(horizon.Move(redatedLine, scene.Week(NextMonday)));

        Assert.Equal(later, Assert.IsType<HorizonDeadlineViewModel>(horizon.FindDeadline(redated.Id)).Deadline);
        Assert.False(scene.Week(ThisMonday).HasDeadlines);
        Assert.Empty(scene.Calendar.UndoEntries);
        Assert.False(scene.Calendar.IsUndoToastVisible);
        Assert.Equal(0, scene.Announcements);
        Assert.False(scene.Shell.Failures.HasMessage);
    }

    // ---- The payload ----

    [Fact]
    public void TheDeadlinePayload_CarriesTheTaskId_InItsOwnFormat_ThatNoTaskDropCanRead()
    {
        var taskId = TaskId.New();
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(DeadlineDragData.Format, DeadlineDragData.Serialize(taskId)));

        Assert.Equal("beboosted-deadline", DeadlineDragData.Format.Identifier);
        Assert.True(DeadlineDragData.TryParse(transfer.TryGetValue(DeadlineDragData.Format), out var parsed));
        Assert.Equal(taskId, parsed);
        Assert.Null(transfer.TryGetValue(TaskDragData.Format));
        Assert.False(TaskDragData.TryParse(transfer.TryGetValue(TaskDragData.Format), out _, out _));
        Assert.False(DeadlineDragData.TryParse(null, out _));
        Assert.False(DeadlineDragData.TryParse("not a task", out _));
    }
}
