using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Calendar;
using BeBoosted.Application.Planning;
using BeBoosted.Application.Prioritization;
using BeBoosted.Application.Settings;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The rank flyout (Task E2): the chip on an Inbox row and the marker on a Today row open
/// the comparisons that placed the task, in the Copy's wording, with the Re-rank action at
/// the bottom. Design date: Tuesday 11 August 2026; its week starts Monday 10 August.
/// </summary>
public sealed class RankFlyoutTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;

    private const string EmptySentence = "Placed from an earlier sort; no comparisons this time.";

    /// <summary>The design frame's four tasks: Lab app sits #2, tied with Read 1 paper.</summary>
    private sealed record Trail(
        InMemoryTaskRepository Tasks,
        InMemoryPrioritizationRepository Ranks,
        TaskItem Draft,
        TaskItem Lab,
        TaskItem Read,
        TaskItem Email);

    private static Trail SeedTasks()
    {
        var now = new FakeClock(Today).Now;
        var tasks = new InMemoryTaskRepository();

        TaskItem Add(string title, int minutes, DateOnly deadline)
        {
            var task = TaskItem.Create(
                title, now, estimatedDuration: TimeSpan.FromMinutes(minutes), deadline: deadline);
            tasks.Add(task);
            return task;
        }

        var draft = Add("Draft §2.1", 90, Today.AddDays(3));
        var lab = Add("Lab app", 45, Today.AddDays(2));
        var read = Add("Read 1 paper", 60, Today.AddDays(2));
        var email = Add("Email Ms. Rivera", 15, Today.AddDays(6));
        return new Trail(tasks, new InMemoryPrioritizationRepository(), draft, lab, read, email);
    }

    /// <summary>Ranks for the period: Draft #1, Lab #2, Read #2, Email #3.</summary>
    private static void Rank(Trail trail, PlanningPeriod period, params ComparisonDecision[] decisions)
        => trail.Ranks.SaveSessionResult(
            period.Key,
            decisions,
            [
                new PriorityRank(trail.Draft.Id, 1, PlanningTier.ProtectNow),
                new PriorityRank(trail.Lab.Id, 2, PlanningTier.AdvanceNext),
                new PriorityRank(trail.Read.Id, 2, PlanningTier.AdvanceNext),
                new PriorityRank(trail.Email.Id, 3, PlanningTier.CanWait),
            ]);

    private static ComparisonDecision Decide(
        PlanningPeriod period, TaskItem left, TaskItem right, ComparisonResult result, int minute)
        => new(
            ComparisonId.New(), period, left.Id, right.Id, result,
            new DateTimeOffset(2026, 8, 10, 9, minute, 0, TimeSpan.Zero));

    /// <summary>Lab app above Email, below Draft, tied with Read — decided in that order.</summary>
    private static ComparisonDecision[] LabDecisions(Trail trail, PlanningPeriod period) =>
    [
        Decide(period, trail.Lab, trail.Email, ComparisonResult.LeftWins, 1),
        Decide(period, trail.Draft, trail.Lab, ComparisonResult.LeftWins, 2),
        Decide(period, trail.Read, trail.Lab, ComparisonResult.Tie, 3),
    ];

    private static Trail SeedTrail(PlanningPeriod period)
    {
        var trail = SeedTasks();
        Rank(trail, period, LabDecisions(trail, period));
        return trail;
    }

    private sealed class CountingSink : INoticeSink
    {
        public List<string> Messages { get; } = [];

        public void Report(string message) => Messages.Add(message);
    }

    /// <summary>The comparisons table, unreadable on demand with the exception given.</summary>
    private sealed class ReadFailingRanks(InMemoryPrioritizationRepository inner) : IPrioritizationRepository
    {
        public Exception? FailReadsWith { get; set; }

        public void SaveSessionResult(
            string periodKey, IReadOnlyList<ComparisonDecision> decisions, IReadOnlyList<PriorityRank> ranks)
            => inner.SaveSessionResult(periodKey, decisions, ranks);

        public void SaveDecisions(IReadOnlyList<ComparisonDecision> decisions) => inner.SaveDecisions(decisions);

        public IReadOnlyList<ComparisonDecision> GetDecisions(string periodKey)
            => FailReadsWith is { } error ? throw error : inner.GetDecisions(periodKey);

        public void ReplaceRanks(string periodKey, IReadOnlyList<PriorityRank> ranks)
            => inner.ReplaceRanks(periodKey, ranks);

        public IReadOnlyList<PriorityRank> GetRanks(string periodKey) => inner.GetRanks(periodKey);
    }

    /// <summary>An Inbox over its own sink, showing the week's ranks.</summary>
    private static InboxViewModel CreateInbox(
        InMemoryTaskRepository tasks, IPrioritizationRepository ranks, INoticeSink notices, PlanningPeriod period)
    {
        var clock = new FakeClock(Today);
        var blocks = new InMemoryCalendarBlockRepository { Tasks = tasks };
        var completions = new InMemoryOccurrenceCompletionRepository();
        var mutations = new InMemoryCalendarMutations(blocks, completions, tasks);
        var calendar = new CalendarService(
            blocks, completions, mutations,
            tasks, clock, new InMemorySessionNoteRepository(blocks),
            mutations.Exceptions);
        var projects = new InMemoryProjectRepository();
        var ai = new AiService(
            new BeBoosted.Infrastructure.Ai.LocalHeuristicAiProvider(new InMemoryResourceRepository(), projects),
            new InMemoryAiProvenanceRepository(), tasks,
            new AiPermissionSettings(new InMemorySettingsStore()), clock);
        var sort = new PrioritySortService(ranks, clock);
        var inbox = new InboxViewModel(
            new TaskService(tasks, clock), calendar, new InboxQueryService(tasks, blocks), projects, ai,
            new CoverageService(blocks, completions, mutations.Exceptions, clock), sort, tasks, clock, notices);
        inbox.SetRanks(period, sort.GetRankLookup(period));
        return inbox;
    }

    /// <summary>A calendar on Today over its own sink and rank store.</summary>
    private static CalendarViewModel CreateCalendar(
        InMemoryTaskRepository tasks, IPrioritizationRepository ranks, INoticeSink notices)
    {
        var clock = new FakeClock(Today);
        var store = new InMemorySettingsStore();
        var blocks = new InMemoryCalendarBlockRepository { Tasks = tasks };
        var completions = new InMemoryOccurrenceCompletionRepository();
        var proposals = new InMemoryPlanningProposalRepository();
        var mutations = new InMemoryCalendarMutations(blocks, completions, tasks, proposals);
        var service = new CalendarService(blocks, completions, mutations, tasks, clock, mutations.Notes, mutations.Exceptions);
        var inboxQuery = new InboxQueryService(tasks, blocks);
        var planning = new PlanningService(proposals, inboxQuery, ranks, service, mutations, clock);
        var projects = new InMemoryProjectRepository();
        var ai = new AiService(
            new BeBoosted.Infrastructure.Ai.LocalHeuristicAiProvider(new InMemoryResourceRepository(), projects),
            new InMemoryAiProvenanceRepository(), tasks, new AiPermissionSettings(store), clock);
        var calendar = new CalendarViewModel(
            new AppSettings(store), clock, service, tasks, planning, projects,
            TestShell.EmptySectionService(projects, tasks, blocks, clock), inboxQuery,
            new PrioritySortService(ranks, clock), ai,
            new CoverageService(blocks, completions, mutations.Exceptions, clock), notices)
        {
            ViewKind = CalendarViewKind.Today,
        };
        return calendar;
    }

    private static IReadOnlyList<string> Phrases(IEnumerable<RankTrailRowViewModel> trail)
        => [.. trail.Select(row => row.AccessibleName)];

    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    // ---- The trail, as the view models hold it ----

    [Fact]
    public void TheInboxTrail_ListsAboveThenTiedThenBelow_InTheCopysWording()
    {
        var week = PlanningPeriod.ForWeek(Today);
        var trail = SeedTrail(week);
        var inbox = CreateInbox(trail.Tasks, trail.Ranks, new CountingSink(), week);
        var row = inbox.Tasks.Single(r => r.Title == "Lab app");

        row.LoadTrailCommand.Execute(null);

        Assert.True(row.HasTrail);
        Assert.Equal(
            ["Above Email Ms. Rivera", "Tied with Read 1 paper", "Below Draft §2.1"],
            Phrases(row.Trail));
        Assert.Equal(["Above", "Tied with", "Below"], row.Trail.Select(r => r.RelationText));
        Assert.Equal(["Email Ms. Rivera", "Read 1 paper", "Draft §2.1"], row.Trail.Select(r => r.Title));
        Assert.Equal([false, true, false], row.Trail.Select(r => r.IsTied));
    }

    [Fact]
    public void TheTodayTrail_ListsAboveThenTiedThenBelow_InTheCopysWording()
    {
        var day = PlanningPeriod.ForToday(Today);
        var trail = SeedTrail(day);
        var calendar = CreateCalendar(trail.Tasks, trail.Ranks, new CountingSink());
        var row = calendar.Daily.UnscheduledRows.Single(r => r.Title == "Lab app");

        row.LoadTrailCommand.Execute(null);

        Assert.True(row.HasTrail);
        Assert.Equal(
            ["Above Email Ms. Rivera", "Tied with Read 1 paper", "Below Draft §2.1"],
            Phrases(row.Trail));
    }

    [Fact]
    public void WithinAGroup_TheTrailOrdersByTitle_NotByWhenItWasDecided()
    {
        var week = PlanningPeriod.ForWeek(Today);
        var trail = SeedTasks();
        // Lab app wins both: Email first (older), Draft second (newer). The service lists the
        // newer decision first; the flyout reads by title.
        Rank(
            trail, week,
            Decide(week, trail.Lab, trail.Email, ComparisonResult.LeftWins, 1),
            Decide(week, trail.Lab, trail.Draft, ComparisonResult.LeftWins, 2),
            Decide(week, trail.Read, trail.Lab, ComparisonResult.LeftWins, 3),
            Decide(week, trail.Email, trail.Lab, ComparisonResult.RightWins, 4));
        var inbox = CreateInbox(trail.Tasks, trail.Ranks, new CountingSink(), week);
        var row = inbox.Tasks.Single(r => r.Title == "Lab app");

        row.LoadTrailCommand.Execute(null);

        Assert.Equal(
            ["Above Draft §2.1", "Above Email Ms. Rivera", "Below Read 1 paper"],
            Phrases(row.Trail));
    }

    [Fact]
    public void ADecisionAgainstADeletedTask_IsSkipped()
    {
        var week = PlanningPeriod.ForWeek(Today);
        var trail = SeedTrail(week);
        trail.Tasks.Delete(trail.Email.Id);
        var inbox = CreateInbox(trail.Tasks, trail.Ranks, new CountingSink(), week);
        var row = inbox.Tasks.Single(r => r.Title == "Lab app");

        row.LoadTrailCommand.Execute(null);

        Assert.Equal(["Tied with Read 1 paper", "Below Draft §2.1"], Phrases(row.Trail));
    }

    [Fact]
    public void ASeededRank_ShowsTheEmptySentence()
    {
        var week = PlanningPeriod.ForWeek(Today);
        var trail = SeedTasks();
        Rank(trail, week); // ranked, never compared
        var inbox = CreateInbox(trail.Tasks, trail.Ranks, new CountingSink(), week);
        var row = inbox.Tasks.Single(r => r.Title == "Lab app");

        row.LoadTrailCommand.Execute(null);

        Assert.Empty(row.Trail);
        Assert.False(row.HasTrail);
        Assert.Equal(EmptySentence, row.TrailEmptyText);
    }

    [Fact]
    public void EachOpen_ReadsTheTrailAgain()
    {
        var week = PlanningPeriod.ForWeek(Today);
        var trail = SeedTasks();
        Rank(trail, week, Decide(week, trail.Lab, trail.Email, ComparisonResult.LeftWins, 1));
        var inbox = CreateInbox(trail.Tasks, trail.Ranks, new CountingSink(), week);
        var row = inbox.Tasks.Single(r => r.Title == "Lab app");
        row.LoadTrailCommand.Execute(null);
        Assert.Equal(["Above Email Ms. Rivera"], Phrases(row.Trail));

        trail.Ranks.SaveDecisions([Decide(week, trail.Draft, trail.Lab, ComparisonResult.LeftWins, 2)]);
        row.LoadTrailCommand.Execute(null);

        Assert.Equal(["Above Email Ms. Rivera", "Below Draft §2.1"], Phrases(row.Trail));
    }

    private const string ReadFailedSentence = "Couldn't load the comparisons for this rank.";

    /// <summary>
    /// A read saved nothing, so its failure has its own sentence, never the guard's "That didn't
    /// save…". A DomainException is already a sentence for a person and passes through as written.
    /// </summary>
    private static (Exception Error, string Sentence) ReadFailure(string kind) => kind switch
    {
        "storage" => (new SqliteException("database is locked", 5), ReadFailedSentence),
        "other" => (new InvalidOperationException("The comparisons could not be read."), ReadFailedSentence),
        _ => (new DomainException("That task no longer exists."), "That task no longer exists."),
    };

    [Theory]
    [InlineData("storage")]
    [InlineData("other")]
    [InlineData("domain")]
    public void AnInboxReadFailure_LeavesTheTrailEmpty_AndReportsTheReadsOwnSentenceOnce(string kind)
    {
        var week = PlanningPeriod.ForWeek(Today);
        var trail = SeedTrail(week);
        var ranks = new ReadFailingRanks(trail.Ranks);
        var sink = new CountingSink();
        var inbox = CreateInbox(trail.Tasks, ranks, sink, week);
        var row = inbox.Tasks.Single(r => r.Title == "Lab app");
        row.LoadTrailCommand.Execute(null);
        Assert.True(row.HasTrail);
        var (error, sentence) = ReadFailure(kind);

        ranks.FailReadsWith = error;
        var exception = Record.Exception(() => row.LoadTrailCommand.Execute(null));

        Assert.Null(exception);
        Assert.Empty(row.Trail);
        Assert.False(row.HasTrail);
        Assert.False(row.ShowsTrailEmptyText);
        Assert.Equal([sentence], sink.Messages);
    }

    [Theory]
    [InlineData("storage")]
    [InlineData("other")]
    [InlineData("domain")]
    public void ATodayReadFailure_LeavesTheTrailEmpty_AndReportsTheReadsOwnSentenceOnce(string kind)
    {
        var day = PlanningPeriod.ForToday(Today);
        var trail = SeedTrail(day);
        var ranks = new ReadFailingRanks(trail.Ranks);
        var sink = new CountingSink();
        var calendar = CreateCalendar(trail.Tasks, ranks, sink);
        var row = calendar.Daily.UnscheduledRows.Single(r => r.Title == "Lab app");
        row.LoadTrailCommand.Execute(null);
        Assert.True(row.HasTrail);
        var (error, sentence) = ReadFailure(kind);

        ranks.FailReadsWith = error;
        var exception = Record.Exception(() => row.LoadTrailCommand.Execute(null));

        Assert.Null(exception);
        Assert.Empty(row.Trail);
        Assert.False(row.HasTrail);
        Assert.False(row.ShowsTrailEmptyText);
        Assert.Equal([sentence], sink.Messages);
    }

    // ---- The heading: the period the rank came from ----

    [Fact]
    public void TheInboxHeading_NamesThisWeek_TodayOrTheNavigatedPeriod()
    {
        using var english = new EnglishCulture();
        var trail = SeedTasks();
        var nextWeek = PlanningPeriod.ForWeek(Today.AddDays(7));
        var tomorrow = PlanningPeriod.ForToday(Today.AddDays(1));
        Rank(trail, PlanningPeriod.ForWeek(Today));
        Rank(trail, nextWeek);
        Rank(trail, PlanningPeriod.ForToday(Today));
        Rank(trail, tomorrow);
        var shell = TestShell.Create(tasks: trail.Tasks, ranks: trail.Ranks);
        TaskRowViewModel Lab() => shell.Inbox.Tasks.Single(r => r.Title == "Lab app");

        shell.Calendar.ViewKind = CalendarViewKind.Week;
        Assert.Equal("Why #2 · This week", Lab().TrailHeading);
        Assert.Equal("Why Lab app is rank 2 this week", Lab().RankAccessibleName);

        shell.Calendar.VisibleDate = Today.AddDays(7);
        Assert.Equal("Why #2 · Week of Aug 17", Lab().TrailHeading);

        shell.Calendar.ViewKind = CalendarViewKind.Today;
        shell.Calendar.VisibleDate = Today;
        Assert.Equal("Why #2 · Today", Lab().TrailHeading);

        shell.Calendar.VisibleDate = Today.AddDays(1);
        Assert.Equal("Why #2 · Wed, Aug 12", Lab().TrailHeading);
    }

    [Fact]
    public void TheTodayHeading_NamesTodayOrTheNavigatedDay()
    {
        using var english = new EnglishCulture();
        var trail = SeedTasks();
        Rank(trail, PlanningPeriod.ForToday(Today));
        Rank(trail, PlanningPeriod.ForToday(Today.AddDays(1)));
        var shell = TestShell.Create(tasks: trail.Tasks, ranks: trail.Ranks);
        shell.Calendar.ViewKind = CalendarViewKind.Today;
        DailyRowViewModel Lab() => shell.Calendar.Daily.UnscheduledRows.Single(r => r.Title == "Lab app");

        Assert.Equal("Why #2 · Today", Lab().TrailHeading);
        Assert.Equal("Why Lab app is rank 2 today", Lab().RankAccessibleName);

        shell.Calendar.VisibleDate = Today.AddDays(1);
        Assert.Equal("Why #2 · Wed, Aug 12", Lab().TrailHeading);
    }

    /// <summary>
    /// S7, the owner's words: the chip's spoken name is <c>Why {title} is rank {2} this week</c>, and
    /// for a navigated period <c>… on {Tue, Nov 4}</c> or <c>… in the week of {Nov 3}</c>, in words,
    /// with no '#' or '·', in the trail heading's date formats. The visible heading does not change.
    /// </summary>
    [Fact]
    public void TheInboxChipsSpokenName_SaysTheRankAndThePeriodInWords()
    {
        using var english = new EnglishCulture();
        var trail = SeedTasks();
        Rank(trail, PlanningPeriod.ForWeek(Today));
        Rank(trail, PlanningPeriod.ForWeek(Today.AddDays(7)));
        Rank(trail, PlanningPeriod.ForToday(Today.AddDays(1)));
        var shell = TestShell.Create(tasks: trail.Tasks, ranks: trail.Ranks);
        TaskRowViewModel Lab() => shell.Inbox.Tasks.Single(r => r.Title == "Lab app");

        shell.Calendar.ViewKind = CalendarViewKind.Week;
        Assert.Equal("Why Lab app is rank 2 this week", Lab().RankAccessibleName);

        shell.Calendar.VisibleDate = Today.AddDays(7);
        Assert.Equal("Why Lab app is rank 2 in the week of Aug 17", Lab().RankAccessibleName);
        Assert.Equal("Why #2 · Week of Aug 17", Lab().TrailHeading);

        shell.Calendar.ViewKind = CalendarViewKind.Today;
        shell.Calendar.VisibleDate = Today.AddDays(1);
        Assert.Equal("Why Lab app is rank 2 on Wed, Aug 12", Lab().RankAccessibleName);
        Assert.Equal("Why #2 · Wed, Aug 12", Lab().TrailHeading);
    }

    [Fact]
    public void TheTodayMarkersSpokenName_SaysTheRankAndTheDayInWords()
    {
        using var english = new EnglishCulture();
        var trail = SeedTasks();
        Rank(trail, PlanningPeriod.ForToday(Today.AddDays(1)));
        var shell = TestShell.Create(tasks: trail.Tasks, ranks: trail.Ranks);
        shell.Calendar.ViewKind = CalendarViewKind.Today;
        shell.Calendar.VisibleDate = Today.AddDays(1);

        var lab = shell.Calendar.Daily.UnscheduledRows.Single(r => r.Title == "Lab app");

        Assert.Equal("Why Lab app is rank 2 on Wed, Aug 12", lab.RankAccessibleName);
        Assert.Equal("Why #2 · Wed, Aug 12", lab.TrailHeading);
    }

    [Fact]
    public void TheTodayTrail_IsForTheDayShown()
    {
        var tomorrow = PlanningPeriod.ForToday(Today.AddDays(1));
        var trail = SeedTasks();
        Rank(trail, PlanningPeriod.ForToday(Today));
        Rank(trail, tomorrow, Decide(tomorrow, trail.Lab, trail.Email, ComparisonResult.LeftWins, 1));
        var shell = TestShell.Create(tasks: trail.Tasks, ranks: trail.Ranks);
        shell.Calendar.ViewKind = CalendarViewKind.Today;
        var today = shell.Calendar.Daily.UnscheduledRows.Single(r => r.Title == "Lab app");
        today.LoadTrailCommand.Execute(null);
        Assert.Empty(today.Trail);

        shell.Calendar.VisibleDate = Today.AddDays(1);
        var next = shell.Calendar.Daily.UnscheduledRows.Single(r => r.Title == "Lab app");
        next.LoadTrailCommand.Execute(null);

        Assert.Equal(["Above Email Ms. Rivera"], Phrases(next.Trail));
    }

    // ---- The flyout, as it renders and as it is clicked ----

    private sealed record Scene(MainWindow Window, ShellViewModel Shell);

    private static Scene ShowInbox(Trail trail, int width = 1440, int height = 960)
    {
        var shell = TestShell.Create(tasks: trail.Tasks, ranks: trail.Ranks);
        shell.Calendar.ViewKind = CalendarViewKind.Week;
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        shell.ToggleInboxCommand.Execute(null);
        Render(window);
        return new Scene(window, shell);
    }

    private static Scene ShowToday(Trail trail, int width = 1440, int height = 960)
    {
        var shell = TestShell.Create(tasks: trail.Tasks, ranks: trail.Ranks);
        shell.Calendar.ViewKind = CalendarViewKind.Today;
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        Render(window);
        return new Scene(window, shell);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>A real press and release over the control's centre.</summary>
    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.NotNull(centre);
        window.MouseDown(centre.Value, MouseButton.Left);
        window.MouseUp(centre.Value, MouseButton.Left);
        Render(window);
    }

    private static Button InboxChip(Window window, string title)
        => window.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("rankChip")
            && button.IsEffectivelyVisible && button.DataContext is TaskRowViewModel row && row.Title == title);

    private static Button TodayMarker(Window window, string title)
        => window.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("priorityMarker")
            && button.IsEffectivelyVisible && button.DataContext is DailyRowViewModel row && row.Title == title);

    private static TextBlock? VisibleText(Window window, string text)
        => window.GetVisualDescendants().OfType<TextBlock>()
            .FirstOrDefault(block => block.IsEffectivelyVisible && block.Text == text);

    private static Control? VisibleNamed(Window window, string name)
        => window.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(control => control.IsEffectivelyVisible && AutomationProperties.GetName(control) == name);

    /// <summary>The flyout reads as paper, as the Why evidence does (ruling 9).</summary>
    private static void AssertOnPaper(TextBlock heading)
    {
        var presenter = heading.FindAncestorOfType<FlyoutPresenter>();
        Assert.NotNull(presenter);
        Assert.Same(Avalonia.Application.Current?.FindResource("BrushPaperWhite"), presenter.Background);
    }

    private static Button RerankButton(Window window)
        => window.GetVisualDescendants().OfType<Button>()
            .Single(button => button.IsEffectivelyVisible && button.Content as string == "Re-rank");

    [AvaloniaFact]
    public void TheInboxChip_OpensTheTrail_OnARealClick()
    {
        var scene = ShowInbox(SeedTrail(PlanningPeriod.ForWeek(Today)));
        var chip = InboxChip(scene.Window, "Lab app");
        Assert.Equal("Why Lab app is rank 2 this week", AutomationProperties.GetName(chip));

        Click(scene.Window, chip);

        Assert.True(chip.Flyout?.IsOpen);
        var heading = VisibleText(scene.Window, "Why #2 · This week");
        Assert.NotNull(heading);
        AssertOnPaper(heading);
        foreach (var phrase in new[] { "Above Email Ms. Rivera", "Tied with Read 1 paper", "Below Draft §2.1" })
        {
            Assert.NotNull(VisibleNamed(scene.Window, phrase));
        }

        Assert.NotNull(VisibleText(scene.Window, "Tied with"));
        Assert.Null(VisibleText(scene.Window, EmptySentence));
        Assert.Null(scene.Shell.ActiveSort); // opening the trail is not a re-rank
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void OnlyTheTiedRow_CarriesTheLimeWashBar()
    {
        var scene = ShowInbox(SeedTrail(PlanningPeriod.ForWeek(Today)));
        Click(scene.Window, InboxChip(scene.Window, "Lab app"));

        Border? Bar(string phrase)
        {
            var row = VisibleNamed(scene.Window, phrase);
            Assert.NotNull(row);
            return row.GetVisualDescendants().OfType<Border>()
                .FirstOrDefault(border => border.IsEffectivelyVisible && border.Classes.Contains("trailTie"));
        }

        var tied = Bar("Tied with Read 1 paper");
        Assert.NotNull(tied);
        Assert.Equal(3, tied.Bounds.Width);
        Assert.Same(Avalonia.Application.Current?.FindResource("BrushLimeWash"), tied.Background);
        Assert.Null(Bar("Above Email Ms. Rivera"));
        Assert.Null(Bar("Below Draft §2.1"));
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheInboxFlyoutsRerank_StartsTheRerankAndClosesTheFlyout_OnARealClick()
    {
        var scene = ShowInbox(SeedTrail(PlanningPeriod.ForWeek(Today)));
        var chip = InboxChip(scene.Window, "Lab app");
        Click(scene.Window, chip);

        Click(scene.Window, RerankButton(scene.Window));

        Assert.NotNull(scene.Shell.ActiveSort);
        Assert.True(scene.Shell.ActiveSort.IsRerank);
        Assert.False(chip.Flyout?.IsOpen);
        scene.Window.Close();
    }

    /// <summary>
    /// Fix round 1: the trail is read for the week the chip's rank came from — the
    /// navigated week — not the clock's week. Each week holds a different decision.
    /// </summary>
    [AvaloniaFact]
    public void TheInboxTrail_FollowsTheNavigatedWeek_OnARealClick()
    {
        using var english = new EnglishCulture();
        var thisWeek = PlanningPeriod.ForWeek(Today);
        var nextWeek = PlanningPeriod.ForWeek(Today.AddDays(7));
        var trail = SeedTasks();
        Rank(trail, thisWeek, Decide(thisWeek, trail.Lab, trail.Email, ComparisonResult.LeftWins, 1));
        Rank(trail, nextWeek, Decide(nextWeek, trail.Draft, trail.Lab, ComparisonResult.LeftWins, 2));
        var scene = ShowInbox(trail);
        scene.Shell.Calendar.VisibleDate = Today.AddDays(7);
        Render(scene.Window);
        var chip = InboxChip(scene.Window, "Lab app");
        Assert.Equal("Why Lab app is rank 2 in the week of Aug 17", AutomationProperties.GetName(chip));

        Click(scene.Window, chip);

        Assert.True(chip.Flyout?.IsOpen);
        Assert.NotNull(VisibleText(scene.Window, "Why #2 · Week of Aug 17"));
        Assert.NotNull(VisibleNamed(scene.Window, "Below Draft §2.1"));
        Assert.Null(VisibleNamed(scene.Window, "Above Email Ms. Rivera"));
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ASeededInboxRank_ShowsTheEmptySentenceAndTheRerank_OnARealClick()
    {
        var trail = SeedTasks();
        Rank(trail, PlanningPeriod.ForWeek(Today));
        var scene = ShowInbox(trail);

        Click(scene.Window, InboxChip(scene.Window, "Lab app"));

        Assert.NotNull(VisibleText(scene.Window, EmptySentence));
        Assert.NotNull(RerankButton(scene.Window));
        scene.Window.Close();
    }

    /// <summary>
    /// B38, the owner's words: after a failed trail read the flyout said "Placed from an earlier
    /// sort", which is false; the failure notice is enough there, so that line is not shown. The
    /// heading and Re-rank stay, and a read that works again brings the line back for a seeded rank.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("inbox")]
    [InlineData("today")]
    public void AfterAFailedTrailRead_TheFlyoutLeavesOutTheEarlierSortLine_AndTheNoticeSaysWhy(string surface)
    {
        var trail = SeedTasks();
        var inbox = surface == "inbox";
        Rank(trail, inbox ? PlanningPeriod.ForWeek(Today) : PlanningPeriod.ForToday(Today)); // seeded, never compared
        var ranks = new ReadFailingRanks(trail.Ranks);
        var shell = TestShell.Create(tasks: trail.Tasks, ranks: ranks);
        shell.Calendar.ViewKind = inbox ? CalendarViewKind.Week : CalendarViewKind.Today;
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        if (inbox)
        {
            shell.ToggleInboxCommand.Execute(null);
        }

        Render(window);
        var opener = inbox ? InboxChip(window, "Lab app") : TodayMarker(window, "Lab app");
        ranks.FailReadsWith = new SqliteException("database is locked", 5);

        Click(window, opener);

        Assert.True(opener.Flyout?.IsOpen);
        Assert.Equal(ReadFailedSentence, shell.Failures.Message);
        Assert.Null(VisibleText(window, EmptySentence));
        Assert.NotNull(VisibleText(window, inbox ? "Why #2 · This week" : "Why #2 · Today"));
        Assert.NotNull(RerankButton(window));

        opener.Flyout?.Hide();
        Render(window);
        ranks.FailReadsWith = null;
        Click(window, opener);

        Assert.True(opener.Flyout?.IsOpen);
        Assert.NotNull(VisibleText(window, EmptySentence));
        window.Close();
    }

    [AvaloniaFact]
    public void TheTodayMarker_OpensTheTrail_OnARealClick()
    {
        var scene = ShowToday(SeedTrail(PlanningPeriod.ForToday(Today)));
        var marker = TodayMarker(scene.Window, "Lab app");
        Assert.Equal("Why Lab app is rank 2 today", AutomationProperties.GetName(marker));

        Click(scene.Window, marker);

        Assert.True(marker.Flyout?.IsOpen);
        var heading = VisibleText(scene.Window, "Why #2 · Today");
        Assert.NotNull(heading);
        AssertOnPaper(heading);
        foreach (var phrase in new[] { "Above Email Ms. Rivera", "Tied with Read 1 paper", "Below Draft §2.1" })
        {
            Assert.NotNull(VisibleNamed(scene.Window, phrase));
        }

        Assert.Null(scene.Shell.ActiveSort);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheTodayFlyoutsRerank_StartsTheRerankAndClosesTheFlyout_OnARealClick()
    {
        var scene = ShowToday(SeedTrail(PlanningPeriod.ForToday(Today)));
        var marker = TodayMarker(scene.Window, "Lab app");
        Click(scene.Window, marker);

        Click(scene.Window, RerankButton(scene.Window));

        Assert.NotNull(scene.Shell.ActiveSort);
        Assert.True(scene.Shell.ActiveSort.IsRerank);
        Assert.False(marker.Flyout?.IsOpen);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void AnUnrankedTodayMarker_StaysDisabled_AndOpensNothing()
    {
        var trail = SeedTasks();
        var scene = ShowToday(trail); // no ranks at all
        var marker = TodayMarker(scene.Window, "Lab app");

        Click(scene.Window, marker);

        Assert.False(marker.IsEnabled);
        Assert.NotEqual(true, marker.Flyout?.IsOpen);
        Assert.Null(VisibleText(scene.Window, EmptySentence));
        scene.Window.Close();
    }

    // ---- Opt-in captures ----

    [AvaloniaFact]
    public void CaptureRankFlyoutScreens()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);
        using var english = new EnglishCulture();

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var scene = ShowInbox(SeedTrail(PlanningPeriod.ForWeek(Today)), width, height);
            Click(scene.Window, InboxChip(scene.Window, "Lab app"));
            Capture(scene.Window, directory!, $"rank-flyout-{width}x{height}.png");
            scene.Window.Close();
        }

        var today = ShowToday(SeedTrail(PlanningPeriod.ForToday(Today)), 1280, 800);
        Click(today.Window, TodayMarker(today.Window, "Lab app"));
        Capture(today.Window, directory!, "rank-flyout-today-1280x800.png");
        today.Window.Close();
    }

    private static void Capture(Window window, string directory, string fileName)
    {
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, fileName), new PngBitmapEncoderOptions());
    }
}
