using System.Collections.Specialized;
using System.Globalization;
using System.Reflection;
using Avalonia.Input;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;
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

        public HorizonDeadlineViewModel Deadline(TaskItem task)
            => Assert.Single(Shell.Horizon.Weeks.SelectMany(week => week.Deadlines), d => d.TaskId == task.Id);

        public HorizonWeekViewModel Week(DateOnly monday) => Assert.Single(Shell.Horizon.Weeks, week => week.Monday == monday);

        private ShellViewModel Build()
        {
            var shell = TestShell.Create(tasks: Tasks, blocks: Blocks, projects: Projects, today: Today);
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
        public Harness()
        {
            Blocks = new InMemoryCalendarBlockRepository { Tasks = Tasks };
            Writes = new FailingTaskWrites(Tasks);
            var completions = new InMemoryOccurrenceCompletionRepository();
            var proposals = new InMemoryPlanningProposalRepository();
            var mutations = new InMemoryCalendarMutations(Blocks, completions, Writes, proposals);
            Service = new CalendarService(Blocks, completions, mutations, Writes, Clock, mutations.Notes);
            var planning = new PlanningService(
                proposals, new InboxQueryService(Tasks, Blocks),
                new InMemoryPrioritizationRepository(), Service, mutations, Clock);
            Calendar = TestShell.CreateCalendarViewModel(
                new InMemorySettingsStore(), Clock, Tasks, Blocks, Projects, Service, planning,
                notices: Notices, completions: completions);
            Calendar.DataChanged += () => Announcements++;
        }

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
        public void Undo() => Calendar.UndoLastApprovalCommand.Execute(null);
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
        Assert.Equal("Deadline moved to Fri, Nov 20", scene.Calendar.UndoToastText);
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
            moved.Id, new TaskDetailsRequest("Moved", null, new DateOnly(2026, 12, 1), TimeSpan.FromMinutes(60)));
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

        scene.Calendar.UndoLastApprovalCommand.Execute(null); // the toast's Undo button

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

        scene.Shell.UndoApprovalCommand.Execute(null); // Ctrl+Z

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Empty(scene.Calendar.UndoEntries);
        scene.ResetCounts();

        scene.Shell.UndoApprovalCommand.Execute(null);

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Equal(0, scene.Announcements);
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
            essay.Id, new TaskDetailsRequest("Essay, final draft", thesis.Id, NextFriday, TimeSpan.FromMinutes(150)));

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
        harness.Service.UpdateTaskDetails(essay.Id, new TaskDetailsRequest("Essay", null, later, TimeSpan.FromMinutes(60)));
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

        scene.Shell.UndoApprovalCommand.Execute(null);

        Assert.Equal(ThisFriday, scene.Stored(essay).Deadline);
        Assert.Equal(approved, scene.Blocks.GetAll().Count);
        Assert.False(scene.Calendar.HasDraft);

        scene.Shell.UndoApprovalCommand.Execute(null);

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

        scene.Shell.UndoApprovalCommand.Execute(null);

        Assert.Empty(scene.Blocks.GetAll());
        Assert.True(scene.Calendar.HasDraft);
        Assert.Equal(NextFriday, scene.Stored(essay).Deadline);

        scene.Shell.UndoApprovalCommand.Execute(null);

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
                Assert.Equal("Deadline moved to Fri, Nov 20", move.Description);
            });

        // The owner's shape: exactly a description and an undo.
        Assert.Equal(["Description"], typeof(IUndoEntry).GetProperties().Select(p => p.Name));
        Assert.Equal(["Undo", "get_Description"], typeof(IUndoEntry).GetMethods().Select(m => m.Name).Order(StringComparer.Ordinal));

        // The task id and the two dates are its only state; the service is how it reads and writes.
        var state = typeof(DeadlineMoveUndoEntry)
            .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(field => field.FieldType)
            .Where(type => type != typeof(CalendarService))
            .ToList();
        Assert.Equal(3, state.Count);
        Assert.Single(state, type => type == typeof(TaskId));
        Assert.Equal(2, state.Count(type => type == typeof(DateOnly)));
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
