using System.Collections.Specialized;
using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Ai;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Projects.Sections;
using BeBoosted.Domain.Scheduling;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// The Desk: one session's focused overlay. It reads the session, its task, the note the
/// last session left, and the task's project Files; it records outcomes only through the
/// calendar's own funnels. Design date: Tuesday 11 August 2026; the clock is pinned from
/// local wall time and moved by the tests that need it.
/// </summary>
public sealed class DeskViewModelTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;
    private static readonly DateOnly Monday = Today.AddDays(-1);
    private static readonly DateOnly Wednesday = Today.AddDays(1);

    private const string Stopped = "stopped at ch. 10; note the fire motif";

    /// <summary>A clock pinned from local wall time, so Now.LocalDateTime reads the time set.</summary>
    private sealed class WallClock(DateOnly date, TimeOnly time) : IClock
    {
        public DateOnly Date { get; set; } = date;

        public TimeOnly Time { get; set; } = time;

        public DateTimeOffset Now => new(Date.ToDateTime(Time));

        public DateOnly Today => Date;
    }

    /// <summary>"FROM {Tue, Nov 4}" and the scope line are culture-formatted; read them in en-US.</summary>
    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    private sealed class Rig
    {
        public Rig(TimeOnly? time = null)
        {
            Clock = new WallClock(Today, time ?? new TimeOnly(14, 10));
            Blocks.Tasks = Tasks;
            Projects.Files = Files;
            Files.Resources = Resources;
            Notes = new InMemorySessionNoteRepository(Blocks);
            Drive = new TestDriveHost();
            Shell = TestShell.Create(
                tasks: Tasks, blocks: Blocks, projects: Projects, completions: Completions,
                reveal: Reveal, drive: Drive, files: Files, resources: Resources,
                provenance: Provenance, notes: Notes, clock: Clock);
        }

        public WallClock Clock { get; }

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryProjectRepository Projects { get; } = new();

        public InMemoryProjectFileRepository Files { get; } = new();

        public InMemoryResourceRepository Resources { get; } = new();

        public InMemoryAiProvenanceRepository Provenance { get; } = new();

        public InMemoryOccurrenceCompletionRepository Completions { get; } = new();

        public InMemorySessionNoteRepository Notes { get; }

        public FakeFileReveal Reveal { get; } = new();

        public TestDriveHost Drive { get; }

        public ShellViewModel Shell { get; }

        public DateTimeOffset Now => Clock.Now;

        public Project AddProject(string name = "Schoolwork")
        {
            var project = Project.Create(name, "#7B8FA6", Now);
            Projects.Add(project);
            return project;
        }

        public ProjectFile AddFile(Project project, string title, string? description = null)
        {
            var file = ProjectFile.Create(project.Id, title, description, Now);
            Files.Add(file);
            return file;
        }

        public Resource AddNote(ProjectFile file, string title, string content)
        {
            var resource = Resource.CreateNote(file.Id, title, content, Now);
            Resources.Add(resource);
            return resource;
        }

        public TaskItem AddTask(string title, Project? project = null, params Resource[] cited)
        {
            AiProvenanceId? provenanceId = null;
            if (cited.Length > 0)
            {
                var provenance = AiProvenance.Create(AiOperationKind.TaskExtraction, cited.Select(r => r.Id), Now);
                Provenance.Add(provenance);
                provenanceId = provenance.Id;
            }

            var task = TaskItem.Create(
                title, Now, estimatedDuration: TimeSpan.FromMinutes(90), projectId: project?.Id,
                provenanceId: provenanceId);
            Tasks.Add(task);
            return task;
        }

        public CalendarBlock AddSession(
            TaskItem task, DateOnly date, TimeOnly start, TimeOnly end, string? title = null,
            RecurrenceRule? recurrence = null)
        {
            var session = CalendarBlock.CreateTaskSession(task.Id, date, start, end, Now, recurrence, title);
            Blocks.Add(session);
            return session;
        }

        public DeskViewModel Open(CalendarBlock session, DateOnly date)
        {
            Shell.OpenDesk(session.Id, date);
            return Assert.IsType<DeskViewModel>(Shell.ActiveDesk);
        }
    }

    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly TimeOnly HalfTen = new(10, 30);

    // ---- What the Desk shows ----

    [Fact]
    public void OpeningFromABlock_ShowsTheScopeTitlesPreviousNoteMaterialsAndCitedResources()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig();
        var project = rig.AddProject();
        var notes = rig.AddFile(project, "Reading notes", "Chapter by chapter");
        var essay = rig.AddFile(project, "Essay prep");
        var cited = rig.AddNote(notes, "Jane Eyre — Ch. 9–12 notes", "Rochester arrives.");
        var task = rig.AddTask("Read Jane Eyre 1–20", project, cited);
        var monday = rig.AddSession(task, Monday, Nine, HalfTen, "Jane Eyre 1–10");
        var session = rig.AddSession(task, Today, Nine, HalfTen, "Jane Eyre 11–20");
        rig.Shell.Calendar.RecordOutcome(monday.Id, BlockOutcome.Done, null, Stopped);

        var desk = rig.Open(session, Today);

        Assert.Equal("DESK · Tue, Aug 11 · 9:00 – 10:30 AM", desk.ScopeLine);
        Assert.Equal("Jane Eyre 11–20", desk.Title);
        Assert.Equal("Read Jane Eyre 1–20", desk.ParentTitle);
        Assert.Equal("Schoolwork", desk.ProjectName);
        Assert.Equal("Desk — Jane Eyre 11–20", desk.AccessibleName);
        Assert.True(desk.HasPreviousNote);
        Assert.Equal(Stopped, desk.PreviousNote?.Note);
        Assert.Equal("FROM Mon, Aug 10", desk.PreviousNoteFromText);
        Assert.Equal(Stopped, desk.PreviousNoteText);
        Assert.Equal(["Reading notes", "Essay prep"], desk.Materials.Select(m => m.Title));
        Assert.Equal(["1 resource", "0 resources"], desk.Materials.Select(m => m.CountText));
        Assert.Equal(cited.Id, Assert.Single(desk.Cited).Resource.Id);
        Assert.Null(desk.MaterialsEmptyText);
        Assert.Null(desk.OpenFile);
        Assert.False(desk.IsDone);
    }

    [Fact]
    public void AnUntitledSession_TakesTheTasksTitle_AndHasNoParentLine_NorAPreviousNote()
    {
        var rig = new Rig();
        var task = rig.AddTask("Stats problem set");
        var session = rig.AddSession(task, Today, Nine, HalfTen);

        var desk = rig.Open(session, Today);

        Assert.Equal("Stats problem set", desk.Title);
        Assert.Null(desk.ParentTitle);
        Assert.False(desk.HasPreviousNote);
        Assert.Null(desk.PreviousNoteFromText);
    }

    [Fact]
    public void ATaskWithoutAProject_ShowsTheNoProjectSentence()
    {
        var rig = new Rig();
        var session = rig.AddSession(rig.AddTask("Stats problem set"), Today, Nine, HalfTen);

        var desk = rig.Open(session, Today);

        Assert.Equal("This task has no project, so there are no materials to show.", desk.MaterialsEmptyText);
        Assert.Empty(desk.Materials);
        Assert.Empty(desk.Cited);
        Assert.Null(desk.ProjectName);
    }

    [Fact]
    public void AProjectWithNoFilesAndNothingCited_SaysSo()
    {
        var rig = new Rig();
        var project = rig.AddProject();
        var session = rig.AddSession(rig.AddTask("Stats problem set", project), Today, Nine, HalfTen);

        var desk = rig.Open(session, Today);

        Assert.Equal("No Files in Schoolwork yet.", desk.MaterialsEmptyText);
    }

    [Fact]
    public void CitedResources_KeepTheProvenanceOrder_AndOnesWhoseFileOrSelfIsGoneAreSkipped()
    {
        var rig = new Rig();
        var project = rig.AddProject();
        var kept = rig.AddFile(project, "Reading notes");
        var doomed = rig.AddFile(project, "Old drafts");
        var second = rig.AddNote(kept, "Ch. 13 notes", "b");
        var first = rig.AddNote(kept, "Ch. 9 notes", "a");
        var orphaned = rig.AddNote(doomed, "Draft 1", "c");
        var removed = rig.AddNote(kept, "Scratch", "d");
        var task = rig.AddTask("Read Jane Eyre", project, first, orphaned, removed, second);
        var session = rig.AddSession(task, Today, Nine, HalfTen);
        rig.Files.Delete(doomed.Id);     // its resources go with it, as ON DELETE CASCADE does
        rig.Resources.Delete(removed.Id);

        var desk = rig.Open(session, Today);

        Assert.Equal([first.Id, second.Id], desk.Cited.Select(c => c.Resource.Id));
        Assert.Equal(["Reading notes"], desk.Materials.Select(m => m.Title));
    }

    // ---- The linked item's attached cards (Slice D) ----

    [Fact]
    public void ATaskLinkedToAnItem_ListsTheItemsAttachedCardsFirst_InItsOrder_ThenTheFilesAsToday()
    {
        var rig = new Rig();
        var project = rig.AddProject("Physics Bridge");
        var reference = rig.AddFile(project, "Reference");
        var photos = rig.AddFile(project, "Photos");
        var template = Resource.CreateStored(
            reference.Id, ResourceKind.Document, "Gusset template", "gusset_template.pdf",
            Path.Combine("bridge", "gusset_template.pdf"), rig.Now);
        rig.Resources.Add(template);
        var glue = rig.AddNote(reference, "Glue cure times", "PVA: clamp 30 min.");
        rig.AddNote(photos, "Joint test", "Held.");
        var sections = TestShell.SectionServiceOf(rig.Shell);
        var procedure = sections.CreateSection(project.Id, SectionKind.Sequence, "Build procedure", null);
        var step = sections.CreateItem(procedure.Id, "Glue the gussets");
        sections.AttachCard(step.Id, glue.Id);
        sections.AttachCard(step.Id, template.Id);
        var task = rig.AddTask("Glue gussets", project);
        task.LinkItem(step.Id, rig.Now);
        rig.Tasks.Update(task);
        var session = rig.AddSession(task, Today, Nine, HalfTen);

        var desk = rig.Open(session, Today);

        Assert.True(desk.HasAttached);
        Assert.Equal(
            [("NOTE", "Glue cure times"), ("PDF", "Gusset template")],
            desk.Attached.Select(a => (a.KindLabel, a.Title)));
        Assert.Equal("Open Glue cure times", desk.Attached[0].OpenActionName);
        Assert.Equal(["Reference", "Photos"], desk.Materials.Select(m => m.Title));

        desk.OpenAttachedCommand.Execute(desk.Attached[1]);

        Assert.Equal(reference.Id, desk.OpenFile?.File.Id);
    }

    [Fact]
    public void DetachingTheCardElsewhere_TakesItOffTheDesk_OnTheNextRefresh()
    {
        var rig = new Rig();
        var project = rig.AddProject("Physics Bridge");
        var reference = rig.AddFile(project, "Reference");
        var glue = rig.AddNote(reference, "Glue cure times", "PVA: clamp 30 min.");
        var sections = TestShell.SectionServiceOf(rig.Shell);
        var tracker = sections.CreateSection(project.Id, SectionKind.Tracker, "Materials", "Qty");
        var item = sections.CreateItem(tracker.Id, "Wood glue");
        sections.AttachCard(item.Id, glue.Id);
        var task = rig.AddTask("Buy glue", project);
        task.LinkItem(item.Id, rig.Now);
        rig.Tasks.Update(task);
        var desk = rig.Open(rig.AddSession(task, Today, Nine, HalfTen), Today);
        Assert.Single(desk.Attached);

        sections.DetachCard(item.Id, glue.Id);
        desk.Refresh();

        Assert.Empty(desk.Attached);
        Assert.False(desk.HasAttached);
    }

    // ---- The right column: one File, read only ----

    [Fact]
    public void OpenMaterial_ReadsThatFile_WithItsNotesContent_InFileOrder()
    {
        var rig = new Rig();
        var project = rig.AddProject();
        var notes = rig.AddFile(project, "Reading notes");
        rig.AddNote(notes, "Ch. 9 notes", "Rochester's first appearance.");
        var link = Resource.CreateLink(notes.Id, "Study guide", "https://example.org/guide", rig.Now.AddMinutes(1));
        rig.Resources.Add(link);
        var session = rig.AddSession(rig.AddTask("Read", project), Today, Nine, HalfTen);
        var desk = rig.Open(session, Today);

        desk.OpenMaterialCommand.Execute(desk.Materials.Single());

        var file = Assert.IsType<DeskFileViewModel>(desk.OpenFile);
        Assert.Equal(notes.Id, file.File.Id);
        Assert.Equal("Reading notes", file.Title);
        Assert.Equal(["Ch. 9 notes", "Study guide"], file.Resources.Select(r => r.Title));
        Assert.Equal(["NOTE", "URL"], file.Resources.Select(r => r.KindChip));
        Assert.Equal("Rochester's first appearance.", file.Resources[0].NoteContent);
        Assert.False(file.Resources[0].CanOpen);
        Assert.True(file.Resources[1].CanOpen);
        Assert.True(file.HasResources);
    }

    [Fact]
    public void AnEmptyFile_SaysItHasNoResources()
    {
        var rig = new Rig();
        var project = rig.AddProject();
        rig.AddFile(project, "Essay prep");
        var session = rig.AddSession(rig.AddTask("Read", project), Today, Nine, HalfTen);
        var desk = rig.Open(session, Today);

        desk.OpenMaterialCommand.Execute(desk.Materials.Single());

        Assert.False(desk.OpenFile?.HasResources);
        Assert.Equal("No resources in this File yet.", desk.OpenFile?.EmptyText);
    }

    [Fact]
    public void OpenCited_OpensTheFileThatHoldsTheResource()
    {
        var rig = new Rig();
        var project = rig.AddProject();
        rig.AddFile(project, "Essay prep");
        var notes = rig.AddFile(project, "Reading notes");
        var cited = rig.AddNote(notes, "Ch. 9 notes", "a");
        var session = rig.AddSession(rig.AddTask("Read", project, cited), Today, Nine, HalfTen);
        var desk = rig.Open(session, Today);

        desk.OpenCitedCommand.Execute(desk.Cited.Single());

        Assert.Equal(notes.Id, desk.OpenFile?.File.Id);
    }

    [Fact]
    public void Open_OnALink_LaunchesItsUrl_AndOnAStoredFileMissingFromDisk_SaysSoAndLaunchesNothing()
    {
        var rig = new Rig();
        var project = rig.AddProject();
        var file = rig.AddFile(project, "Reading notes");
        var stored = Resource.CreateStored(
            file.Id, ResourceKind.Document, "Syllabus", "syllabus.pdf", "Schoolwork/Reading notes/syllabus.pdf", rig.Now);
        rig.Resources.Add(stored);
        var link = Resource.CreateLink(file.Id, "Study guide", "https://example.org/guide", rig.Now.AddMinutes(1));
        rig.Resources.Add(link);
        var session = rig.AddSession(rig.AddTask("Read", project), Today, Nine, HalfTen);
        var desk = rig.Open(session, Today);
        desk.OpenMaterialCommand.Execute(desk.Materials.Single());
        var rows = desk.OpenFile!.Resources;

        rows[0].OpenCommand.Execute(null);

        Assert.Equal("The stored file for 'Syllabus' is missing from disk.", rows[0].OpenNotice);
        Assert.Empty(rig.Reveal.Opened);

        rows[1].OpenCommand.Execute(null);

        Assert.Equal(["https://example.org/guide"], rig.Reveal.Opened);
        Assert.Null(rows[1].OpenNotice);
    }

    [Fact]
    public void OpeningALinkedFileOnTheDesk_StartsNoSync_WhereOpeningItInProjectsDoes()
    {
        var rig = new Rig();
        rig.Drive.Connection.ProtectedRefreshToken = "x";
        rig.Drive.Client.SetItem(FakeDriveClient.Folder("folder123", "Drive notes"));
        var project = rig.AddProject();
        var linked = ProjectFile.CreateLinked(project.Id, "Drive notes", "folder123", rig.Now);
        rig.Files.Add(linked);
        var session = rig.AddSession(rig.AddTask("Read", project), Today, Nine, HalfTen);
        var desk = rig.Open(session, Today);

        desk.OpenMaterialCommand.Execute(desk.Materials.Single());

        Assert.True(desk.OpenFile?.IsLinked);
        Assert.Empty(rig.Drive.Client.ListCalls);

        // The control: the same File opened through Projects does sync on open.
        desk.OpenFile!.OpenInProjectsCommand.Execute(null);
        Assert.Equal(["folder123"], rig.Drive.Client.ListCalls);
    }

    [Fact]
    public void OpenInProjects_ClosesTheDesk_AndLeavesProjectsShowingThatProjectsFile()
    {
        var rig = new Rig();
        var project = rig.AddProject();
        var notes = rig.AddFile(project, "Reading notes");
        var session = rig.AddSession(rig.AddTask("Read", project), Today, Nine, HalfTen);
        var desk = rig.Open(session, Today);
        desk.OpenMaterialCommand.Execute(desk.Materials.Single());

        desk.OpenFile!.OpenInProjectsCommand.Execute(null);

        Assert.Null(rig.Shell.ActiveDesk);
        Assert.False(rig.Shell.IsDeskActive);
        Assert.True(rig.Shell.IsProjectsActive);
        Assert.Equal(project.Id, rig.Shell.Projects.Detail?.Project.Id);
        Assert.Equal(notes.Id, rig.Shell.Projects.FileDetail?.File.Id);
    }

    [Fact]
    public void AnOpenFileDeletedElsewhere_IsClearedQuietlyOnTheNextRefresh()
    {
        var rig = new Rig();
        var project = rig.AddProject();
        var notes = rig.AddFile(project, "Reading notes");
        var session = rig.AddSession(rig.AddTask("Read", project), Today, Nine, HalfTen);
        var desk = rig.Open(session, Today);
        desk.OpenMaterialCommand.Execute(desk.Materials.Single());

        rig.Files.Delete(notes.Id);
        rig.Shell.Calendar.NotifyTasksMutated();

        Assert.Null(desk.OpenFile);
        Assert.Empty(desk.Materials);
        Assert.Same(desk, rig.Shell.ActiveDesk);
        Assert.False(rig.Shell.Failures.HasMessage);
    }

    // ---- Outcomes go through the calendar's funnels ----

    [Fact]
    public void TickingDoneWithADraft_RecordsBoth_AndTheDeskStaysOpen()
    {
        var rig = new Rig();
        var task = rig.AddTask("Read");
        var session = rig.AddSession(task, Today, Nine, HalfTen);
        var desk = rig.Open(session, Today);

        desk.HandoffDraft = Stopped;
        desk.ToggleDoneCommand.Execute(null);

        Assert.Equal(BlockOutcome.Done, rig.Blocks.GetById(session.Id)?.Outcome);
        Assert.Equal(Stopped, rig.Notes.Get(session.Id, Today)?.Note);
        Assert.True(desk.IsDone);
        Assert.Equal(string.Empty, desk.HandoffDraft);
        Assert.Same(desk, rig.Shell.ActiveDesk);
        // H3c: the outcome is an entry; the toast offers it, and the Desk mirrors only plain notices.
        Assert.IsType<OutcomeUndoEntry>(Assert.Single(rig.Shell.Calendar.UndoEntries));
        Assert.True(rig.Shell.Calendar.IsUndoAvailable);
        Assert.Null(desk.CalendarNotice);
    }

    [Fact]
    public void UntickingDone_TakesTheOutcomeBack_TheWayTheRowsCheckboxDoes()
    {
        var rig = new Rig();
        var session = rig.AddSession(rig.AddTask("Read"), Today, Nine, HalfTen);
        var desk = rig.Open(session, Today);
        desk.ToggleDoneCommand.Execute(null);

        desk.ToggleDoneCommand.Execute(null);

        Assert.Equal(BlockOutcome.None, rig.Blocks.GetById(session.Id)?.Outcome);
        Assert.False(desk.IsDone);
        Assert.Same(desk, rig.Shell.ActiveDesk);
    }

    [Fact]
    public void ARepeatingOccurrencesDesk_TicksThatOccurrenceOnly_AndCarriesItsNote()
    {
        var rig = new Rig();
        var task = rig.AddTask("Practice scales");
        var series = rig.AddSession(
            task, Monday, Nine, HalfTen,
            recurrence: RecurrenceRule.Weekly(1, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday));
        var desk = rig.Open(series, Today);

        desk.HandoffDraft = Stopped;
        desk.ToggleDoneCommand.Execute(null);

        Assert.True(rig.Completions.Get(series.Id, Today) is not null);
        Assert.Null(rig.Completions.Get(series.Id, Monday));
        Assert.Null(rig.Completions.Get(series.Id, Wednesday));
        Assert.Equal(Stopped, rig.Notes.Get(series.Id, Today)?.Note);
        Assert.True(desk.IsDone);
        Assert.Equal(string.Empty, desk.HandoffDraft);

        desk.ToggleDoneCommand.Execute(null);

        Assert.Null(rig.Completions.Get(series.Id, Today));
        Assert.False(desk.IsDone);
    }

    [Fact]
    public void NeedsMoreTimeFromTheDesk_RecordsTheNote_ReslotsTheRest_WithOneReloadAndOneAnnouncement()
    {
        var rig = new Rig();
        var task = rig.AddTask("Read");
        var session = rig.AddSession(task, Today, Nine, HalfTen);
        rig.Shell.Calendar.ViewKind = CalendarViewKind.Today;
        rig.Shell.Calendar.Reload();
        var desk = rig.Open(session, Today);
        var reloads = 0;
        var announced = 0;
        rig.Shell.Calendar.Days.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset)
            {
                reloads++;
            }
        };
        rig.Shell.Calendar.DataChanged += () => announced++;

        desk.HandoffDraft = Stopped;
        desk.RecordNeedsMoreTimeCommand.Execute(40);

        Assert.Equal(BlockOutcome.NeedsMoreTime, rig.Blocks.GetById(session.Id)?.Outcome);
        Assert.Equal(Stopped, rig.Notes.Get(session.Id, Today)?.Note);
        var proposal = Assert.Single(
            rig.Shell.Calendar.Daily.ScheduledRows, row => row.Kind == DailyRowKind.Proposal);
        Assert.Equal(task.Id, proposal.TaskId);
        Assert.Equal("Re-slot · 40 min left", proposal.SessionLabel); // DurationText's no-break space
        Assert.Equal(1, reloads);
        Assert.Equal(1, announced);
        Assert.Equal(string.Empty, desk.HandoffDraft);
        Assert.False(desk.ShowOutcomeAction);
        Assert.Same(desk, rig.Shell.ActiveDesk);
    }

    /// <summary>
    /// The Desk covers the calendar's toast, so a re-slot that comes to nothing is said on the
    /// Desk itself, in the toast's words. It is information, never the failure notice.
    /// </summary>
    [Fact]
    public void NeedsMoreTimeFromTheDesk_WithADraftOpen_SaysSoOnTheDesk()
    {
        var rig = new Rig();
        var session = rig.AddSession(rig.AddTask("Read"), Today, Nine, HalfTen);
        rig.AddTask("Unscheduled essay");
        rig.Shell.Calendar.CreateDraft(BeBoosted.Domain.Prioritization.PlanningPeriod.ForToday(Today));
        Assert.True(rig.Shell.Calendar.HasDraft);
        var desk = rig.Open(session, Today);

        desk.RecordNeedsMoreTimeCommand.Execute(40);

        Assert.Equal(BlockOutcome.NeedsMoreTime, rig.Blocks.GetById(session.Id)?.Outcome);
        Assert.Equal(
            "A plan draft is open, so the remaining 40 min stays in your Inbox.", desk.CalendarNotice);
        Assert.False(rig.Shell.Failures.HasMessage);
    }

    [Fact]
    public void DidntHappenFromTheDesk_RecordsIt_WithTheNote()
    {
        var rig = new Rig();
        var session = rig.AddSession(rig.AddTask("Read"), Today, Nine, HalfTen);
        var desk = rig.Open(session, Today);

        desk.HandoffDraft = Stopped;
        desk.RecordDidntHappenCommand.Execute(null);

        Assert.Equal(BlockOutcome.DidntHappen, rig.Blocks.GetById(session.Id)?.Outcome);
        Assert.Equal(Stopped, rig.Notes.Get(session.Id, Today)?.Note);
        Assert.False(desk.ShowCheck);
        Assert.False(desk.ShowOutcomeAction);
        Assert.Equal(string.Empty, desk.HandoffDraft);
    }

    [Fact]
    public void ARefusedOneOffRecord_KeepsTheDesksDraft_AndReportsInTheCalendarsToast()
    {
        var rig = new Rig();
        var task = rig.AddTask("Read");
        var session = rig.AddSession(task, Today, Nine, HalfTen);
        var desk = rig.Open(session, Today);
        rig.Tasks.Delete(task.Id); // gone behind the Desk's back; the session itself remains

        desk.HandoffDraft = Stopped;
        desk.ToggleDoneCommand.Execute(null);

        Assert.True(rig.Shell.Calendar.IsUndoToastVisible);
        Assert.Equal("That session's task no longer exists.", rig.Shell.Calendar.UndoToastText);
        Assert.Equal("That session's task no longer exists.", desk.CalendarNotice); // the toast is under the Desk
        Assert.Equal(BlockOutcome.None, rig.Blocks.GetById(session.Id)?.Outcome);
        Assert.Equal(Stopped, desk.HandoffDraft);
        Assert.False(desk.IsDone);
        Assert.Same(desk, rig.Shell.ActiveDesk);
    }

    [Fact]
    public void ARefusedOccurrenceTick_KeepsTheDesksDraft_ThoughTheCalendarRebuilds()
    {
        var rig = new Rig();
        var series = rig.AddSession(
            rig.AddTask("Practice scales"), Monday, Nine, HalfTen,
            recurrence: RecurrenceRule.Weekly(1, DayOfWeek.Monday, DayOfWeek.Tuesday));
        var desk = rig.Open(series, Today);
        var overLong = new string('x', SessionNote.MaxLength + 1);

        desk.HandoffDraft = overLong;
        desk.ToggleDoneCommand.Execute(null);

        Assert.Equal("A handoff note is one line — keep it under 280 characters.", rig.Shell.Failures.Message);
        Assert.Null(rig.Completions.Get(series.Id, Today));
        Assert.Equal(overLong, desk.HandoffDraft);
        Assert.False(desk.IsDone);
        Assert.Same(desk, rig.Shell.ActiveDesk);
    }

    [Fact]
    public void TheCalendarNotice_FollowsTheToast_ThenStopsWhenTheDeskCloses()
    {
        var rig = new Rig();
        var task = rig.AddTask("Read");
        var session = rig.AddSession(task, Today, Nine, HalfTen);
        var desk = rig.Open(session, Today);
        Assert.Null(desk.CalendarNotice);
        rig.Tasks.Delete(task.Id);

        desk.ToggleDoneCommand.Execute(null);
        Assert.Equal("That session's task no longer exists.", desk.CalendarNotice);

        rig.Shell.Calendar.ExpireUndoToast();
        Assert.Null(desk.CalendarNotice);

        rig.Shell.CloseDesk();
        rig.Shell.Calendar.RecordOutcome(session.Id, BlockOutcome.Done, null); // refused the same way, Desk closed
        Assert.True(rig.Shell.Calendar.IsUndoToastVisible);
        Assert.Null(desk.CalendarNotice);
    }

    [Fact]
    public void AnApprovalsUndoOffer_IsNotMirroredOnTheDesk()
    {
        var rig = new Rig();
        var session = rig.AddSession(rig.AddTask("Read"), Today, new TimeOnly(15, 0), new TimeOnly(16, 0));
        rig.AddTask("Unscheduled essay");
        var desk = rig.Open(session, Today);
        rig.Shell.Calendar.CreateDraft(BeBoosted.Domain.Prioritization.PlanningPeriod.ForToday(Today));
        Assert.True(rig.Shell.Calendar.HasDraft);

        rig.Shell.Calendar.ApproveDraftCommand.Execute(null);

        Assert.True(rig.Shell.Calendar.IsUndoToastVisible);
        Assert.True(rig.Shell.Calendar.IsUndoAvailable);
        Assert.Null(desk.CalendarNotice);
    }

    // ---- Nothing under the Desk takes focus ----

    [Fact]
    public void OpeningTheInbox_WithTheDeskOpen_ClosesTheDesk_AndOpensTheDrawer()
    {
        var rig = new Rig();
        var session = rig.AddSession(rig.AddTask("Read"), Today, Nine, HalfTen);
        rig.Open(session, Today);

        rig.Shell.ToggleInboxCommand.Execute(null);

        Assert.Null(rig.Shell.ActiveDesk);
        Assert.True(rig.Shell.IsInboxOpen);

        rig.Shell.IsInboxOpen = false;
        rig.Open(session, Today);
        rig.Shell.IsInboxOpen = true; // the rail's toggle binds IsInboxOpen directly

        Assert.Null(rig.Shell.ActiveDesk);
    }

    [Fact]
    public void FocusComposer_WithTheDeskOpen_ClosesTheDesk_AndStillAsksForTheComposer()
    {
        var rig = new Rig();
        var session = rig.AddSession(rig.AddTask("Read"), Today, Nine, HalfTen);
        rig.Open(session, Today);
        var asked = 0;
        rig.Shell.ComposerFocusRequested += () => asked++;

        rig.Shell.FocusComposerCommand.Execute(null);

        Assert.Null(rig.Shell.ActiveDesk);
        Assert.Equal(1, asked);
    }

    // ---- What opens it, and what closes it ----

    [Fact]
    public void ADeskOpensOnlyForALocalTaskSessionOnADayItOccurs()
    {
        var rig = new Rig();
        var session = rig.AddSession(rig.AddTask("Read"), Today, Nine, HalfTen);
        var task = rig.AddTask("Synced class");
        var external = CalendarBlock.Rehydrate(
            CalendarBlockId.New(), task.Id, "Synced class", Today, new TimeOnly(11, 0), new TimeOnly(12, 0),
            BlockKind.TaskSession, null, "google", "evt-1", 0, BlockOutcome.None, null, rig.Now, rig.Now);
        rig.Blocks.Add(external);

        rig.Shell.OpenDesk(external.Id, Today);
        Assert.Null(rig.Shell.ActiveDesk);

        rig.Shell.OpenDesk(session.Id, Wednesday);
        Assert.Null(rig.Shell.ActiveDesk);

        rig.Shell.OpenDesk(CalendarBlockId.New(), Today);
        Assert.Null(rig.Shell.ActiveDesk);

        rig.Shell.OpenDesk(session.Id, Today);
        Assert.True(rig.Shell.IsDeskActive);
    }

    [Fact]
    public void TheRowsAndBlocksAction_OpensTheirSessionsDesk_AndNamesItForTheSession()
    {
        var rig = new Rig();
        var session = rig.AddSession(rig.AddTask("Read"), Today, Nine, HalfTen);
        rig.Shell.Calendar.ViewKind = CalendarViewKind.Today;
        rig.Shell.Calendar.Reload();
        var row = rig.Shell.Calendar.Daily.ScheduledRows.Single(r => r.BlockId == session.Id);

        Assert.True(row.CanOpenDesk);
        Assert.Equal("Open desk for Read", row.OpenDeskActionName);
        row.OpenDeskCommand.Execute(null);
        Assert.Equal(session.Id, rig.Shell.ActiveDesk?.BlockId);

        rig.Shell.CloseDesk();
        rig.Shell.Calendar.ViewKind = CalendarViewKind.Week;
        rig.Shell.Calendar.Reload();
        var block = rig.Shell.Calendar.Days.SelectMany(d => d.Blocks).Single(b => b.Id == session.Id);

        Assert.True(block.CanOpenDesk);
        Assert.Equal("Open desk for Read", block.OpenDeskActionName);
        block.OpenDeskCommand.Execute(null);
        Assert.Equal(session.Id, rig.Shell.ActiveDesk?.BlockId);
        Assert.Equal(Today, rig.Shell.ActiveDesk?.OccurrenceDate);
    }

    [Fact]
    public void OpeningADeskWhileOneIsOpen_ReplacesIt()
    {
        var rig = new Rig();
        var first = rig.AddSession(rig.AddTask("Read"), Today, Nine, HalfTen);
        var second = rig.AddSession(rig.AddTask("Write"), Today, new TimeOnly(11, 0), new TimeOnly(12, 0));
        var old = rig.Open(first, Today);

        var replacement = rig.Open(second, Today);
        old.CloseCommand.Execute(null); // a stale Desk's close must not close its replacement

        Assert.NotSame(old, replacement);
        Assert.Same(replacement, rig.Shell.ActiveDesk);
    }

    [Fact]
    public void Escape_ClosesAnEditorOverTheDeskFirst_ThenTheDesk_BeforeChatAndTheInbox()
    {
        var rig = new Rig();
        var session = rig.AddSession(rig.AddTask("Read"), Today, Nine, HalfTen);
        rig.Shell.ToggleInboxCommand.Execute(null);
        var desk = rig.Open(session, Today);
        rig.Shell.Calendar.OpenTaskEditorForBlock(session.Id, Today);
        Assert.NotNull(rig.Shell.Calendar.ActiveTaskEditor);

        rig.Shell.EscapePressedCommand.Execute(null);

        Assert.Null(rig.Shell.Calendar.ActiveTaskEditor);
        Assert.Same(desk, rig.Shell.ActiveDesk);

        rig.Shell.EscapePressedCommand.Execute(null);

        Assert.Null(rig.Shell.ActiveDesk);
        Assert.True(rig.Shell.IsInboxOpen);

        rig.Shell.EscapePressedCommand.Execute(null);

        Assert.False(rig.Shell.IsInboxOpen);
    }

    [Fact]
    public void TheSessionCeasingToExist_ClosesTheDeskQuietly()
    {
        var rig = new Rig();
        var session = rig.AddSession(rig.AddTask("Read"), Today, Nine, HalfTen);
        rig.Open(session, Today);

        rig.Shell.Calendar.UnscheduleBlock(session.Id);

        Assert.Null(rig.Shell.ActiveDesk);
        Assert.False(rig.Shell.Failures.HasMessage);
        // H3c: the removal is an entry, and the toast offers it.
        Assert.IsType<RemovalUndoEntry>(Assert.Single(rig.Shell.Calendar.UndoEntries));
        Assert.True(rig.Shell.Calendar.IsUndoAvailable);
    }

    [Fact]
    public void Navigating_ClosesTheDesk()
    {
        var rig = new Rig();
        var session = rig.AddSession(rig.AddTask("Read"), Today, Nine, HalfTen);
        rig.Open(session, Today);

        rig.Shell.NavigateCommand.Execute(AppSection.Settings);

        Assert.Null(rig.Shell.ActiveDesk);
    }

    // ---- The now-dot on the ruled strip ----

    [Fact]
    public void TheNowDot_IsAbsentBeforeTheSession_PresentInside_AndAbsentAfter()
    {
        using var culture = new EnglishCulture();
        var rig = new Rig(new TimeOnly(8, 59));
        var session = rig.AddSession(rig.AddTask("Read"), Today, Nine, HalfTen);
        var desk = rig.Open(session, Today);

        Assert.False(desk.IsNowInSession);
        Assert.Equal(0, desk.NowFraction);
        Assert.Equal("9:00 AM", desk.StartText);
        Assert.Equal("10:30 AM", desk.EndText);

        rig.Clock.Time = new TimeOnly(9, 30);
        rig.Shell.Calendar.RefreshNow(); // the calendar's 60-second tick

        Assert.True(desk.IsNowInSession);
        Assert.Equal(1.0 / 3, desk.NowFraction, 6);
        Assert.Equal("9:30 AM", desk.NowText);

        rig.Clock.Time = new TimeOnly(10, 31);
        rig.Shell.Calendar.RefreshNow();

        Assert.False(desk.IsNowInSession);
        Assert.Equal(1, desk.NowFraction);
    }

    [Fact]
    public void TheNowDot_IsAbsentOnAnotherDay_EvenInsideTheSessionsHours()
    {
        var rig = new Rig(new TimeOnly(9, 30));
        var series = rig.AddSession(
            rig.AddTask("Practice scales"), Monday, Nine, HalfTen,
            recurrence: RecurrenceRule.Weekly(1, DayOfWeek.Monday, DayOfWeek.Wednesday));

        var desk = rig.Open(series, Wednesday);

        Assert.False(desk.IsNowInSession);
    }

    /// <summary>
    /// The owner's ruling on the completion offer (C6): the Desk mirrors the Calendar's plain
    /// notices, but a toast carrying the offer is not one. The Desk stays silent on a completion,
    /// as it always was, while the Calendar's toast carries the offer underneath.
    /// </summary>
    [Fact]
    public void ACompletionOfferOnTheCalendarsToast_IsNotMirroredOnTheDesk()
    {
        var rig = new Rig();
        var overgrome = rig.AddProject("Overgrome");
        var sections = TestShell.SectionServiceOf(rig.Shell);
        var mobs = sections.CreateSection(overgrome.Id, SectionKind.Tracker, "Mobs", "HP");
        var crawler = sections.CreateItem(mobs.Id, "Spore Crawler");
        var sketch = rig.AddTask("Sketch the Spore Crawler", overgrome);
        sections.LinkTaskToItem(sketch.Id, crawler.Id);
        var desk = rig.Open(rig.AddSession(rig.AddTask("Read"), Today, Nine, HalfTen), Today);
        var mirrored = new List<string?>();
        desk.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DeskViewModel.CalendarNotice))
            {
                mirrored.Add(desk.CalendarNotice);
            }
        };
        rig.Shell.Calendar.ViewKind = CalendarViewKind.Today;
        rig.Shell.Calendar.Reload();

        rig.Shell.Calendar.Daily.UnscheduledRows.Single(r => r.TaskId == sketch.Id).ToggleDoneCommand.Execute(null);

        // The premise: the offer is on the Calendar's toast, under the Desk.
        Assert.Equal("Mark \"Spore Crawler\" done", rig.Shell.Calendar.ToastActionText);
        Assert.True(rig.Shell.Calendar.IsUndoToastVisible);
        Assert.Null(desk.CalendarNotice);
        Assert.All(mirrored, Assert.Null);
    }
}
