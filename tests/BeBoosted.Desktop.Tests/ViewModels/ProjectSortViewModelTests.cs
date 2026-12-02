using System.Collections.Specialized;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// The weekly project sort (Task E3, part 2): the Week action, the overlay it opens over the
/// Priority Sort surface, and what completing it writes. Design date: Tuesday 11 August 2026,
/// the clock at 14:10; its week runs Monday 10 to Sunday 16 August.
/// </summary>
public sealed class ShellProjectSortTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;
    private static readonly DateOnly Monday = new(2026, 8, 10);

    private const string Prompt = "If only one project moves forward this week,\nwhich should it be?";
    private const string SaveFailed = "Couldn't save the project order — nothing was changed. Try again.";

    internal sealed record Scene(
        ShellViewModel Shell,
        InMemoryTaskRepository Tasks,
        InMemoryCalendarBlockRepository Blocks,
        InMemoryProjectRepository Projects,
        IProjectPrioritizationRepository Ranks,
        FakeClock Clock,
        Project Deca,
        Project Thesis);

    /// <summary>
    /// DECA and Thesis, each with one open task, on the Week view. Pass
    /// <paramref name="thesisOpen"/> false to leave Thesis with only a finished task.
    /// </summary>
    internal static Scene Create(
        bool thesisOpen = true, IProjectPrioritizationRepository? ranks = null, bool week = true)
    {
        var clock = new FakeClock(Today);
        var tasks = new InMemoryTaskRepository();
        var blocks = new InMemoryCalendarBlockRepository();
        var projects = new InMemoryProjectRepository();
        var deca = Project.Create("DECA", "#C2803F", clock.Now);
        var thesis = Project.Create("Thesis", "#7B8FA6", clock.Now);
        projects.Add(deca);
        projects.Add(thesis);
        tasks.Add(TaskItem.Create("DECA slides", clock.Now, projectId: deca.Id));
        var thesisTask = TaskItem.Create("Thesis §2.1", clock.Now, projectId: thesis.Id);
        if (!thesisOpen)
        {
            thesisTask.Complete(clock.Now);
        }

        tasks.Add(thesisTask);
        var store = ranks ?? new InMemoryProjectPrioritizationRepository();
        var shell = TestShell.Create(
            tasks: tasks, blocks: blocks, projects: projects, clock: clock, projectRanks: store);
        if (week)
        {
            shell.Calendar.ViewKind = CalendarViewKind.Week;
        }

        return new Scene(shell, tasks, blocks, projects, store, clock, deca, thesis);
    }

    internal static ProjectSortCardViewModel Card(ProjectSortViewModel sort, string title)
        => new[] { sort.LeftCard, sort.RightCard }.OfType<ProjectSortCardViewModel>().Single(c => c.Title == title);

    /// <summary>Answers every question for <paramref name="winner"/> when it is on screen.</summary>
    /// <remarks>Bounded: a save that fails leaves the sort unfinished, and must not spin.</remarks>
    internal static void Finish(ProjectSortViewModel sort, string winner, int maxAnswers = 12)
    {
        for (var answered = 0; !sort.IsFinished && answered < maxAnswers; answered++)
        {
            if (sort.LeftCard?.Title == winner)
            {
                sort.ChooseLeftCommand.Execute(null);
            }
            else
            {
                sort.ChooseRightCommand.Execute(null);
            }
        }
    }

    private static ProjectSortViewModel Open(Scene scene)
    {
        scene.Shell.StartProjectSortCommand.Execute(null);
        return Assert.IsType<ProjectSortViewModel>(scene.Shell.ActiveProjectSort);
    }

    private static void Complete(Scene scene, string winner)
    {
        var sort = Open(scene);
        Finish(sort, winner);
        sort.CloseCommand.Execute(null);
    }

    // ---- The Week action ----

    [Fact]
    public void TheAction_IsDisabled_UntilTwoProjectsHaveAnOpenTask()
    {
        var empty = TestShell.Create();
        empty.Calendar.ViewKind = CalendarViewKind.Week;
        Assert.False(empty.StartProjectSortCommand.CanExecute(null));

        var scene = Create(thesisOpen: false); // Thesis's only task is done
        Assert.False(scene.Shell.StartProjectSortCommand.CanExecute(null));

        scene.Tasks.Add(TaskItem.Create("Thesis §2.2", scene.Clock.Now, projectId: scene.Thesis.Id));
        scene.Shell.Calendar.NotifyTasksMutated();

        Assert.True(scene.Shell.StartProjectSortCommand.CanExecute(null));
    }

    [Fact]
    public void TasksWithoutAProject_NeverMakeACandidate()
    {
        var scene = Create(thesisOpen: false);
        scene.Tasks.Add(TaskItem.Create("Loose errand", scene.Clock.Now));
        scene.Tasks.Add(TaskItem.Create("Another errand", scene.Clock.Now));
        scene.Shell.Calendar.NotifyTasksMutated();

        Assert.False(scene.Shell.StartProjectSortCommand.CanExecute(null));
    }

    /// <summary>
    /// Changing which project matters this week is a normal mid-week move: with nothing new to
    /// ask about, the action stays enabled and reads Re-sort.
    /// </summary>
    [Fact]
    public void TheAction_StaysEnabled_WhenNothingIsNew_AndThenReadsReSort()
    {
        var scene = Create();
        Assert.Equal("Sort projects", scene.Shell.Calendar.ProjectSortActionText);

        Complete(scene, "DECA");

        Assert.True(scene.Shell.StartProjectSortCommand.CanExecute(null));
        Assert.Equal("Re-sort projects", scene.Shell.Calendar.ProjectSortActionText);
    }

    [Fact]
    public void WhenAProjectGainsItsFirstOpenTask_TheReSortOnlyAsksAboutIt()
    {
        var scene = Create();
        Complete(scene, "DECA");
        var lab = Project.Create("Lab", "#5B8DEF", scene.Clock.Now);
        scene.Projects.Add(lab);
        scene.Shell.Calendar.NotifyTasksMutated();

        scene.Tasks.Add(TaskItem.Create("Lab report", scene.Clock.Now, projectId: lab.Id));
        scene.Shell.Calendar.NotifyTasksMutated();

        Assert.True(scene.Shell.StartProjectSortCommand.CanExecute(null));
        var sort = Open(scene);
        var asked = 0;
        while (!sort.IsFinished)
        {
            Assert.Contains("Lab", new[] { sort.LeftCard?.Title, sort.RightCard?.Title });
            asked++;
            sort.ChooseRightCommand.Execute(null);
        }

        Assert.True(asked is >= 1 and <= 2);
    }

    [Fact]
    public void TheActionText_AndGate_FollowTheVisibleWeek()
    {
        var scene = Create();
        Complete(scene, "DECA");

        scene.Shell.Calendar.GoNextCommand.Execute(null); // next week holds no project order

        Assert.Equal("Sort projects", scene.Shell.Calendar.ProjectSortActionText);
        Assert.True(scene.Shell.StartProjectSortCommand.CanExecute(null));
        var sort = Open(scene);
        Assert.Equal(PlanningPeriod.ForWeek(Monday.AddDays(7)), sort.Period);
    }

    [Fact]
    public void TheGate_IsReAsked_OnTheTaskSortsTriggers_AndOnCalendarChanges()
    {
        var scene = Create();
        var notified = 0;
        scene.Shell.StartProjectSortCommand.CanExecuteChanged += (_, _) => notified++;

        scene.Shell.Calendar.NotifyTasksMutated();
        Assert.True(notified > 0, "a calendar mutation must re-ask the gate");

        notified = 0;
        scene.Shell.Calendar.GoNextCommand.Execute(null);
        Assert.True(notified > 0, "navigation must re-ask the gate");

        notified = 0;
        scene.Shell.Inbox.CaptureText = "New errand";
        scene.Shell.Inbox.CaptureCommand.Execute(null);
        Assert.True(notified > 0, "a change in the open count must re-ask the gate");
    }

    // ---- The session ----

    [Fact]
    public void TheCards_ShowTheNameTheAccentAndTheCopysMetadata()
    {
        var scene = Create();
        var now = scene.Clock.Now;
        // DECA: four open tasks and six approved hours this week. Its sessions next week,
        // and the draft proposals below, are not this week's scheduled hours.
        var slides = scene.Tasks.GetAll().Single(t => t.Title == "DECA slides");
        scene.Blocks.Add(CalendarBlock.CreateTaskSession(
            slides.Id, Monday, new TimeOnly(9, 0), new TimeOnly(12, 0), now));
        scene.Blocks.Add(CalendarBlock.CreateTaskSession(
            slides.Id, Monday.AddDays(2), new TimeOnly(14, 0), new TimeOnly(17, 0), now));
        scene.Blocks.Add(CalendarBlock.CreateTaskSession(
            slides.Id, Monday.AddDays(7), new TimeOnly(9, 0), new TimeOnly(11, 0), now));
        foreach (var title in new[] { "DECA script", "DECA rehearsal", "DECA binder" })
        {
            scene.Tasks.Add(TaskItem.Create(
                title, now, estimatedDuration: TimeSpan.FromMinutes(60), projectId: scene.Deca.Id));
        }

        scene.Blocks.Add(CalendarBlock.Rehydrate(
            CalendarBlockId.New(), null, "Imported standup", Today,
            new TimeOnly(15, 0), new TimeOnly(16, 0), BlockKind.ExternalEvent, null,
            "google", "evt-1", 0, BlockOutcome.None, null, now, now));
        scene.Shell.Calendar.CreateDraft(PlanningPeriod.ForWeek(Today));
        Assert.True(scene.Shell.Calendar.HasDraft);

        var sort = Open(scene);

        var deca = Card(sort, "DECA");
        var thesis = Card(sort, "Thesis");
        Assert.Equal("4 open tasks · 6 h scheduled", deca.MetadataText);
        Assert.Equal("1 open task · nothing scheduled", thesis.MetadataText);
        // The brush itself is checked as rendered (ProjectSortUiTests): building one here,
        // off the headless UI thread, would hand the Avalonia dispatcher to this thread.
        Assert.Equal("#C2803F", deca.AccentColor);
        Assert.Equal("#7B8FA6", thesis.AccentColor);
    }

    [Fact]
    public void ScheduledHours_UseTheDurationFormatter()
    {
        var scene = Create();
        var slides = scene.Tasks.GetAll().Single(t => t.Title == "DECA slides");
        scene.Blocks.Add(CalendarBlock.CreateTaskSession(
            slides.Id, Monday, new TimeOnly(9, 0), new TimeOnly(10, 30), scene.Clock.Now));

        var sort = Open(scene);

        Assert.Equal("1 open task · 1 h 30 min scheduled", Card(sort, "DECA").MetadataText);
    }

    [Fact]
    public void TheSession_UsesTheCopysPromptAndStatus_AndOffersNoEarlyExit()
    {
        var scene = Create();

        var sort = Open(scene);

        Assert.Equal(Prompt, sort.Prompt);
        Assert.Equal("Project Sort · This week · Comparison 1", sort.StatusLabel);
        Assert.False(sort.ShowBuildPlanNow);
        Assert.Equal(PlanningPeriod.ForWeek(Today), sort.Period);

        sort.BuildPlanNowCommand.Execute(null); // the exit the project sort must not offer
        Assert.False(sort.IsFinished);
        Assert.Empty(scene.Ranks.GetRanks(sort.Period.Key));
    }

    [Fact]
    public void TooToughToDecide_RecordsATie_AndBackReturnsToTheQuestion()
    {
        var scene = Create();
        var lab = Project.Create("Lab", "#5B8DEF", scene.Clock.Now);
        scene.Projects.Add(lab);
        scene.Tasks.Add(TaskItem.Create("Lab report", scene.Clock.Now, projectId: lab.Id));
        scene.Shell.Calendar.NotifyTasksMutated();
        var sort = Open(scene);
        Assert.False(sort.CanUndo);
        var first = (sort.LeftCard?.Title, sort.RightCard?.Title);

        sort.ChooseTieCommand.Execute(null);

        Assert.False(sort.IsFinished);
        Assert.True(sort.CanUndo);
        Assert.Equal("Project Sort · This week · Comparison 2", sort.StatusLabel);
        Assert.True(sort.Progress > 0);

        sort.UndoCommand.Execute(null);

        Assert.Equal(first, (sort.LeftCard?.Title, sort.RightCard?.Title));
        Assert.Equal("Project Sort · This week · Comparison 1", sort.StatusLabel);
        Assert.False(sort.CanUndo);
    }

    /// <summary>S3 (the owner's plural fix on both sorts, which closes B29): one comparison, then comparisons.</summary>
    [Fact]
    public void TheFinishedStatus_CountsOneComparison_InTheSingular()
    {
        var scene = Create();
        var sort = Open(scene);

        sort.ChooseLeftCommand.Execute(null);

        Assert.True(sort.IsFinished);
        Assert.Equal("Project Sort · This week · 1 comparison", sort.StatusLabel);
    }

    [Fact]
    public void TheFinishedStatus_CountsSeveralComparisons_InThePlural()
    {
        var scene = Create();
        var lab = Project.Create("Lab", "#5B8DEF", scene.Clock.Now);
        scene.Projects.Add(lab);
        scene.Tasks.Add(TaskItem.Create("Lab report", scene.Clock.Now, projectId: lab.Id));
        scene.Shell.Calendar.NotifyTasksMutated();
        var sort = Open(scene);
        var answered = 0;
        while (!sort.IsFinished && answered < 12)
        {
            sort.ChooseLeftCommand.Execute(null);
            answered++;
        }

        Assert.True(answered >= 2, $"three projects took {answered} comparison(s)");
        Assert.Equal($"Project Sort · This week · {answered} comparisons", sort.StatusLabel);
    }

    [Fact]
    public void Escape_AbandonsTheProjectSort_AndWritesNothing()
    {
        var store = new InMemoryProjectPrioritizationRepository();
        var scene = Create(ranks: store);
        var sort = Open(scene);
        Assert.Contains("DECA", new[] { sort.LeftCard?.Title, sort.RightCard?.Title });

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Null(scene.Shell.ActiveProjectSort);
        Assert.False(scene.Shell.IsProjectSortActive);
        Assert.Equal(0, store.SaveCount);
        Assert.Empty(store.GetRanks(PlanningPeriod.ForWeek(Today).Key));
    }

    [Fact]
    public void Escape_ClosesTheProjectSortBeforeTheDrawer()
    {
        var scene = Create();
        scene.Shell.ToggleInboxCommand.Execute(null);
        Open(scene);

        scene.Shell.EscapePressedCommand.Execute(null);
        Assert.Null(scene.Shell.ActiveProjectSort);
        Assert.True(scene.Shell.IsInboxOpen);

        scene.Shell.EscapePressedCommand.Execute(null);
        Assert.False(scene.Shell.IsInboxOpen);
    }

    [Fact]
    public void Completing_WritesOnce_ReloadsTheCalendarOnce_AndShowsTheTieredResult()
    {
        var store = new InMemoryProjectPrioritizationRepository();
        var scene = Create(ranks: store);
        var sort = Open(scene);
        var reloads = 0;
        scene.Shell.Calendar.Days.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                reloads++;
            }
        };

        Finish(sort, "DECA");

        Assert.Equal(1, store.SaveCount);
        Assert.Equal(1, reloads);
        Assert.Equal(1, sort.Progress);
        Assert.Equal(
            [("Protect now", "#1 DECA"), ("Advance next", "#2 Thesis")],
            sort.ResultGroups.SelectMany(g => g.Entries.Select(e => (g.TierLabel, $"{e.RankText} {e.Title}"))));
        var ranks = store.GetRanks(PlanningPeriod.ForWeek(Today).Key);
        Assert.Equal(PlanningTier.ProtectNow, ranks.Single(r => r.ProjectId == scene.Deca.Id).Tier);

        sort.CloseCommand.Execute(null);
        Assert.Null(scene.Shell.ActiveProjectSort);
        Assert.Equal(1, store.SaveCount); // closing the result stage writes nothing more
    }

    [Fact]
    public void ASaveFailure_ShowsTheProjectSentence_AndKeepsThePreviousOrder()
    {
        var store = new FailingProjectRanks(new InMemoryProjectPrioritizationRepository());
        var scene = Create(ranks: store);
        Complete(scene, "DECA");
        var key = PlanningPeriod.ForWeek(Today).Key;
        var before = store.GetRanks(key);
        var lab = Project.Create("Lab", "#5B8DEF", scene.Clock.Now);
        scene.Projects.Add(lab);
        scene.Tasks.Add(TaskItem.Create("Lab report", scene.Clock.Now, projectId: lab.Id));
        scene.Shell.Calendar.NotifyTasksMutated();
        var sort = Open(scene);
        store.FailNextSave = true;

        var exception = Record.Exception(() => Finish(sort, "Lab", maxAnswers: 2));

        Assert.Null(exception);
        Assert.Equal(SaveFailed, scene.Shell.Failures.Message);
        Assert.False(sort.IsFinished);
        Assert.Same(sort, scene.Shell.ActiveProjectSort);
        Assert.Equal(before, store.GetRanks(key));
    }

    [Fact]
    public void AFailedSave_PutsTheLastQuestionBack_AndAnsweringItAgainSaves()
    {
        // "Try again." must be something the person can do: in a two-project sort (one
        // question) the failed save has to leave that question answerable.
        var inner = new InMemoryProjectPrioritizationRepository();
        var store = new FailingProjectRanks(inner);
        var scene = Create(ranks: store);
        var sort = Open(scene);
        var pair = (sort.LeftCard?.Title, sort.RightCard?.Title);
        var reloads = 0;
        scene.Shell.Calendar.Days.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                reloads++;
            }
        };
        var sentences = 0;
        scene.Shell.Failures.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FailureNotice.Message) && scene.Shell.Failures.Message == SaveFailed)
            {
                sentences++;
            }
        };
        store.FailNextSave = true;

        Finish(sort, "DECA", maxAnswers: 1);

        Assert.Equal(SaveFailed, scene.Shell.Failures.Message);
        Assert.Equal(1, sentences);
        Assert.False(sort.IsFinished);
        Assert.Equal(pair, (sort.LeftCard?.Title, sort.RightCard?.Title));
        Assert.True(sort.Progress < 1);
        Assert.Equal("Project Sort · This week · Comparison 1", sort.StatusLabel);
        Assert.Equal(0, inner.SaveCount);
        Assert.Equal(0, reloads);

        Finish(sort, "DECA", maxAnswers: 1);

        Assert.True(sort.IsFinished);
        Assert.Equal(1, inner.SaveCount);
        Assert.Equal(1, reloads);
        Assert.Equal(1, sentences);
        Assert.Equal(
            [("Protect now", "#1 DECA"), ("Advance next", "#2 Thesis")],
            sort.ResultGroups.SelectMany(g => g.Entries.Select(e => (g.TierLabel, $"{e.RankText} {e.Title}"))));
        Assert.Equal(PlanningTier.ProtectNow, inner.GetRanks(sort.Period.Key).Single(r => r.ProjectId == scene.Deca.Id).Tier);
    }

    [Fact]
    public void ASessionThatArrivesCompleteAndFailsToSave_ReportsTheSentence_AndOpensNothing()
    {
        // Two projects, one already in the saved order: the session has a seed of one and one
        // new candidate. A stale saved project keeps the order non-empty while the candidate
        // is the only live one — that session is complete before the first question.
        var store = new FailingProjectRanks(new InMemoryProjectPrioritizationRepository());
        var scene = Create(ranks: store);
        var key = PlanningPeriod.ForWeek(Today).Key;
        var stale = Project.Create("Old club", "#5B8DEF", scene.Clock.Now);
        scene.Projects.Add(stale);
        store.ReplaceRanks(key, [new ProjectRank(stale.Id, 1, PlanningTier.ProtectNow)]);
        var session = new ProjectSortService(store, scene.Clock)
            .StartIncrementalSession(PlanningPeriod.ForWeek(Today), [scene.Deca.Id]);
        Assert.NotNull(session);
        Assert.True(session.IsComplete);
        store.FailNextSave = true;
        var notices = new FailureNotice();

        var exception = Record.Exception(() => new ProjectSortViewModel(
            session, [], new ProjectSortService(store, scene.Clock), notices, () => { }, _ => { }));

        // The constructor throws the sentence; the shell's guard around construction reports it.
        Assert.IsType<DomainException>(exception);
        Assert.Equal(SaveFailed, exception.Message);
        Assert.Equal([new ProjectRank(stale.Id, 1, PlanningTier.ProtectNow)], store.GetRanks(key));
    }

    [Fact]
    public void OpeningTheProjectSort_ClosesAnOpenDesk()
    {
        var scene = Create();
        var slides = scene.Tasks.GetAll().Single(t => t.Title == "DECA slides");
        var session = CalendarBlock.CreateTaskSession(
            slides.Id, Today, new TimeOnly(15, 0), new TimeOnly(16, 0), scene.Clock.Now);
        scene.Blocks.Add(session);
        scene.Shell.Calendar.Reload();
        scene.Shell.OpenDesk(session.Id, Today);
        Assert.True(scene.Shell.IsDeskActive);

        Open(scene);

        Assert.False(scene.Shell.IsDeskActive);
        Assert.True(scene.Shell.IsProjectSortActive);
    }

    [Fact]
    public void OnlyOneSortIsOpenAtATime()
    {
        var scene = Create();
        scene.Shell.Inbox.CaptureText = "Alpha";
        scene.Shell.Inbox.CaptureCommand.Execute(null);
        scene.Shell.StartPrioritySortCommand.Execute(null);
        Assert.NotNull(scene.Shell.ActiveSort);

        Assert.False(scene.Shell.StartProjectSortCommand.CanExecute(null));
        scene.Shell.StartProjectSortCommand.Execute(null);
        Assert.Null(scene.Shell.ActiveProjectSort);

        scene.Shell.ActiveSort.CloseCommand.Execute(null);
        Open(scene);
        scene.Shell.StartPrioritySortCommand.Execute(null);
        Assert.Null(scene.Shell.ActiveSort);
    }

    [Fact]
    public void AfterAProjectSort_TheNextWeekDraftOrdersTwoUnrankedTasksByTier()
    {
        var scene = Create();
        foreach (var task in scene.Tasks.GetAll().ToList())
        {
            scene.Tasks.Delete(task.Id);
        }

        // Without a tier the earlier deadline (Thesis) would be planned first.
        scene.Tasks.Add(TaskItem.Create(
            "Thesis §2.1", scene.Clock.Now, estimatedDuration: TimeSpan.FromMinutes(60),
            deadline: Today.AddDays(1), projectId: scene.Thesis.Id));
        scene.Tasks.Add(TaskItem.Create(
            "DECA slides", scene.Clock.Now, estimatedDuration: TimeSpan.FromMinutes(60),
            deadline: Today.AddDays(4), projectId: scene.Deca.Id));
        scene.Shell.Calendar.NotifyTasksMutated();
        Complete(scene, "DECA");

        scene.Shell.Calendar.CreateDraft(PlanningPeriod.ForWeek(Today));

        var first = scene.Shell.Calendar.Days
            .SelectMany(d => d.Blocks)
            .Where(b => b.IsProposal)
            .OrderBy(b => b.Date).ThenBy(b => b.StartTime)
            .First();
        Assert.Equal("DECA slides", first.Title);
        Assert.Equal("DECA protected this week", first.Why?.Priority);
    }

    // ---- Paused and Done projects (Slice B) ----

    private static void SetStatus(Scene scene, Project project, ProjectStatus status)
    {
        TestShell.ProjectServiceOf(scene.Shell).SetProjectStatus(project.Id, status);
        scene.Shell.Calendar.NotifyTasksMutated();
    }

    [Theory]
    [InlineData(ProjectStatus.Paused)]
    [InlineData(ProjectStatus.Done)]
    public void APausedOrDoneProject_NeverMakesACandidate_EvenWithOpenTasks(ProjectStatus status)
    {
        var scene = Create();
        Assert.True(scene.Shell.StartProjectSortCommand.CanExecute(null));

        SetStatus(scene, scene.Thesis, status);

        Assert.False(scene.Shell.StartProjectSortCommand.CanExecute(null));
    }

    [Fact]
    public void ANewSort_AsksOnlyAboutActiveProjects()
    {
        var scene = Create();
        AddLab(scene);
        SetStatus(scene, scene.Thesis, ProjectStatus.Paused);

        var sort = Open(scene);
        var shown = new HashSet<string?>();
        while (!sort.IsFinished)
        {
            shown.Add(sort.LeftCard?.Title);
            shown.Add(sort.RightCard?.Title);
            sort.ChooseLeftCommand.Execute(null);
        }

        Assert.Equal(["DECA", "Lab"], shown.OrderBy(title => title, StringComparer.Ordinal));
    }

    [Fact]
    public void PausingAndFinishingRankedProjects_KeepsTheWeeksExistingRanks()
    {
        var store = new InMemoryProjectPrioritizationRepository();
        var scene = Create(ranks: store);
        Complete(scene, "DECA");
        var week = PlanningPeriod.ForWeek(Today);
        var before = store.GetRanks(week.Key).ToList();
        var saves = store.SaveCount;

        SetStatus(scene, scene.Thesis, ProjectStatus.Paused);
        SetStatus(scene, scene.Deca, ProjectStatus.Done);

        Assert.Equal(before, store.GetRanks(week.Key));
        Assert.Equal(saves, store.SaveCount);
        var tiers = new ProjectSortService(store, scene.Clock).GetTierLookup(week);
        Assert.Equal(PlanningTier.ProtectNow, tiers[scene.Deca.Id]);
        Assert.True(tiers.ContainsKey(scene.Thesis.Id));
        Assert.Equal("Re-sort projects", scene.Shell.Calendar.ProjectSortActionText);
    }

    // ---- A re-sort from scratch ----

    /// <summary>A third project with an open task, so a sort asks more than one question.</summary>
    private static Project AddLab(Scene scene)
    {
        var lab = Project.Create("Lab", "#5B8DEF", scene.Clock.Now);
        scene.Projects.Add(lab);
        scene.Tasks.Add(TaskItem.Create("Lab report", scene.Clock.Now, projectId: lab.Id));
        scene.Shell.Calendar.NotifyTasksMutated();
        return lab;
    }

    [Fact]
    public void WithASavedOrderAndNothingNew_ReSortingAsksAgainFromScratch_AndReplacesTheWeeksOrder()
    {
        var store = new InMemoryProjectPrioritizationRepository();
        var scene = Create(ranks: store);
        Complete(scene, "DECA");
        var week = PlanningPeriod.ForWeek(Today);
        Assert.Equal(PlanningTier.ProtectNow, store.GetRanks(week.Key).Single(r => r.ProjectId == scene.Deca.Id).Tier);
        Assert.True(scene.Shell.StartProjectSortCommand.CanExecute(null));

        var sort = Open(scene);

        // Both projects were already ranked; the question is asked again all the same.
        Assert.Equal(
            ["DECA", "Thesis"],
            new[] { sort.LeftCard?.Title, sort.RightCard?.Title }.OrderBy(title => title, StringComparer.Ordinal));
        Assert.Equal("Project Sort · This week · Comparison 1", sort.StatusLabel);
        var reloads = 0;
        scene.Shell.Calendar.Days.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                reloads++;
            }
        };

        Finish(sort, "Thesis");

        Assert.True(sort.IsFinished);
        Assert.Equal(1, reloads);
        Assert.Equal(2, store.SaveCount);
        var tiers = new ProjectSortService(store, scene.Clock).GetTierLookup(week);
        Assert.Equal(PlanningTier.ProtectNow, tiers[scene.Thesis.Id]);
        Assert.Equal(PlanningTier.AdvanceNext, tiers[scene.Deca.Id]);
        // The earlier answer is gone; only the re-sort's own remains.
        var decision = Assert.Single(store.GetDecisions(week.Key));
        Assert.Equal(
            [scene.Deca.Id, scene.Thesis.Id],
            new[] { decision.LeftProjectId, decision.RightProjectId }.OrderBy(id => id == scene.Deca.Id ? 0 : 1));
        Assert.Equal("Re-sort projects", scene.Shell.Calendar.ProjectSortActionText);

        sort.CloseCommand.Execute(null);
        Assert.True(scene.Shell.StartProjectSortCommand.CanExecute(null)); // and it can be redone again
    }

    [Fact]
    public void EscapingAReSortFromScratch_KeepsTheEarlierOrderExactlyAsItWas()
    {
        var store = new InMemoryProjectPrioritizationRepository();
        var scene = Create(ranks: store);
        AddLab(scene);
        Complete(scene, "DECA");
        var key = PlanningPeriod.ForWeek(Today).Key;
        var ranks = store.GetRanks(key);
        var decisions = store.GetDecisions(key);
        var sort = Open(scene);
        sort.ChooseLeftCommand.Execute(null);
        Assert.False(sort.IsFinished);

        scene.Shell.EscapePressedCommand.Execute(null);

        Assert.Null(scene.Shell.ActiveProjectSort);
        Assert.Equal(1, store.SaveCount);
        Assert.Equal(ranks, store.GetRanks(key));
        Assert.Equal(decisions, store.GetDecisions(key));
    }

    [Fact]
    public void AReSortFromScratchThatFailsToSave_KeepsTheEarlierOrder_AndAnsweringAgainSaves()
    {
        var inner = new InMemoryProjectPrioritizationRepository();
        var store = new FailingProjectRanks(inner);
        var scene = Create(ranks: store);
        Complete(scene, "DECA");
        var key = PlanningPeriod.ForWeek(Today).Key;
        var ranks = store.GetRanks(key);
        var decisions = store.GetDecisions(key);
        var sort = Open(scene);
        var pair = (sort.LeftCard?.Title, sort.RightCard?.Title);
        store.FailNextSave = true;

        Finish(sort, "Thesis", maxAnswers: 1);

        Assert.Equal(SaveFailed, scene.Shell.Failures.Message);
        Assert.False(sort.IsFinished);
        Assert.Equal(pair, (sort.LeftCard?.Title, sort.RightCard?.Title));
        Assert.Equal(ranks, store.GetRanks(key));
        Assert.Equal(decisions, store.GetDecisions(key));
        Assert.Equal(1, inner.SaveCount);

        Finish(sort, "Thesis", maxAnswers: 1);

        Assert.True(sort.IsFinished);
        Assert.Equal(2, inner.SaveCount);
        Assert.Equal(PlanningTier.ProtectNow, store.GetRanks(key).Single(r => r.ProjectId == scene.Thesis.Id).Tier);
        Assert.Single(store.GetDecisions(key));
    }

    /// <summary>
    /// Delegates to an in-memory store; a save (<c>SaveSessionResult</c> or, for a sort from
    /// scratch, <c>ReplaceSessionResult</c>) throws a SqliteException once while armed.
    /// </summary>
    internal sealed class FailingProjectRanks(InMemoryProjectPrioritizationRepository inner)
        : IProjectPrioritizationRepository
    {
        public bool FailNextSave { get; set; }

        public void SaveSessionResult(
            string periodKey, IReadOnlyList<ProjectComparisonDecision> decisions, IReadOnlyList<ProjectRank> ranks)
        {
            ThrowIfArmed();
            inner.SaveSessionResult(periodKey, decisions, ranks);
        }

        public void ReplaceSessionResult(
            string periodKey, IReadOnlyList<ProjectComparisonDecision> decisions, IReadOnlyList<ProjectRank> ranks)
        {
            ThrowIfArmed();
            inner.ReplaceSessionResult(periodKey, decisions, ranks);
        }

        private void ThrowIfArmed()
        {
            if (FailNextSave)
            {
                FailNextSave = false;
                throw new SqliteException("database is locked", 5);
            }
        }

        public void AppendDecisions(IReadOnlyList<ProjectComparisonDecision> decisions)
            => inner.AppendDecisions(decisions);

        public IReadOnlyList<ProjectComparisonDecision> GetDecisions(string periodKey)
            => inner.GetDecisions(periodKey);

        public void ReplaceRanks(string periodKey, IReadOnlyList<ProjectRank> ranks)
            => inner.ReplaceRanks(periodKey, ranks);

        public IReadOnlyList<ProjectRank> GetRanks(string periodKey) => inner.GetRanks(periodKey);
    }
}
