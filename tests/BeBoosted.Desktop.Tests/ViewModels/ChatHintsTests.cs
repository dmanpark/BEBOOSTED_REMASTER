using System.ComponentModel;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Slice D: the composer previews what the built-in parser sees as removable chips, and a
/// removed chip keeps that attribute off every draft the capture produces.
/// </summary>
public sealed class ChatHintsTests
{
    private const string DecaSentence = "Finish the DECA deck before Friday, about 2 hours";

    private const string FirstRunPlaceholder =
        "Type what you need to do, e.g. “Finish the DECA deck before Friday, about 2 hours”";

    /// <summary>Friday after the design date (Tuesday, August 11, 2026).</summary>
    private static readonly DateOnly DesignFriday = new(2026, 8, 14);

    private static (ShellViewModel Shell, Project Deca) ShellWithDeca(
        InMemorySettingsStore? store = null, InMemoryTaskRepository? tasks = null)
    {
        var projects = new InMemoryProjectRepository();
        var deca = Project.Create("DECA", "#C2803F", new FakeClock(TestShell.DesignDate).Now);
        projects.Add(deca);
        return (TestShell.Create(store: store, projects: projects, tasks: tasks), deca);
    }

    private static CaptureHintViewModel Hint(ChatViewModel chat, CaptureHintKind kind)
        => Assert.Single(chat.Hints, hint => hint.Kind == kind);

    [Fact]
    public void TypingTheDecaSentence_ShowsDeadlineEstimateAndProjectHints_WithTheirChipLabels()
    {
        var (shell, _) = ShellWithDeca();

        shell.Chat.InputText = DecaSentence;

        Assert.Equal(
            [CaptureHintKind.Deadline, CaptureHintKind.Duration, CaptureHintKind.Project],
            shell.Chat.Hints.Select(hint => hint.Kind));
        Assert.Equal(["Fri", "2 h", "DECA"], shell.Chat.Hints.Select(hint => hint.Label));
    }

    [Fact]
    public void EachHint_HasItsExactAccessibleName()
    {
        var (shell, _) = ShellWithDeca();

        shell.Chat.InputText = DecaSentence;

        Assert.Equal(
            ["Deadline Friday, remove", "Estimate 2 hours, remove", "Project DECA, remove"],
            shell.Chat.Hints.Select(hint => hint.AccessibleName));
    }

    [Fact]
    public void ClearingTheText_ClearsTheHints()
    {
        var (shell, _) = ShellWithDeca();
        shell.Chat.InputText = DecaSentence;
        Assert.NotEmpty(shell.Chat.Hints);

        shell.Chat.InputText = string.Empty;

        Assert.Empty(shell.Chat.Hints);
    }

    [Fact]
    public void AProjectCreatedAfterTheComposer_StillGetsItsHint()
    {
        var projects = new InMemoryProjectRepository();
        var shell = TestShell.Create(projects: projects);
        projects.Add(Project.Create("DECA", "#C2803F", new FakeClock(TestShell.DesignDate).Now));

        shell.Chat.InputText = DecaSentence;

        Assert.Equal("DECA", Hint(shell.Chat, CaptureHintKind.Project).Label);
    }

    [Fact]
    public void DismissingAHint_RemovesItAndKeepsItGoneWhileTypingMore()
    {
        var (shell, _) = ShellWithDeca();
        shell.Chat.InputText = DecaSentence;

        Hint(shell.Chat, CaptureHintKind.Deadline).DismissCommand.Execute(null);

        Assert.DoesNotContain(shell.Chat.Hints, hint => hint.Kind == CaptureHintKind.Deadline);
        Assert.Equal(2, shell.Chat.Hints.Count);

        shell.Chat.InputText = DecaSentence + ", maybe tomorrow";

        Assert.DoesNotContain(shell.Chat.Hints, hint => hint.Kind == CaptureHintKind.Deadline);
        Assert.Equal(
            [CaptureHintKind.Duration, CaptureHintKind.Project],
            shell.Chat.Hints.Select(hint => hint.Kind));
    }

    [Fact]
    public async Task DismissingTheDeadline_ThenSubmitting_ReviewsDraftsWithNoDeadline()
    {
        var (shell, deca) = ShellWithDeca();
        shell.Chat.InputText = DecaSentence;
        Hint(shell.Chat, CaptureHintKind.Deadline).DismissCommand.Execute(null);

        await shell.Chat.SubmitCommand.ExecuteAsync(null);

        var review = Assert.IsType<ChatReviewItemViewModel>(shell.Chat.Items[^1]);
        var draft = Assert.Single(review.Drafts).Draft;
        Assert.Null(draft.Deadline);
        Assert.Equal(TimeSpan.FromHours(2), draft.EstimatedDuration);
        Assert.Equal(deca.Id, draft.ProjectId);
    }

    [Fact]
    public async Task WithoutADismissal_TheSubmittedDraftKeepsItsDeadline()
    {
        var (shell, _) = ShellWithDeca();
        shell.Chat.InputText = DecaSentence;

        await shell.Chat.SubmitCommand.ExecuteAsync(null);

        var review = Assert.IsType<ChatReviewItemViewModel>(shell.Chat.Items[^1]);
        Assert.Equal(DesignFriday, Assert.Single(review.Drafts).Draft.Deadline);
    }

    [Fact]
    public async Task DismissingTheDeadline_InAutoAddMode_SavesTheTaskWithNoDeadline()
    {
        var store = new InMemorySettingsStore();
        new AiPermissionSettings(store).TaskCapture = TaskCapturePermission.AddAutomatically;
        var tasks = new InMemoryTaskRepository();
        var (shell, _) = ShellWithDeca(store, tasks);
        shell.Chat.InputText = DecaSentence;
        Hint(shell.Chat, CaptureHintKind.Deadline).DismissCommand.Execute(null);

        await shell.Chat.SubmitCommand.ExecuteAsync(null);

        var task = Assert.Single(tasks.GetAll());
        Assert.Null(task.Deadline);
        Assert.Equal(TimeSpan.FromHours(2), task.EstimatedDuration);
    }

    [Fact]
    public async Task SubmittingACapture_ClearsTheHintsAndTheDismissals()
    {
        var (shell, _) = ShellWithDeca();
        shell.Chat.InputText = DecaSentence;
        Hint(shell.Chat, CaptureHintKind.Deadline).DismissCommand.Execute(null);

        await shell.Chat.SubmitCommand.ExecuteAsync(null);

        Assert.Empty(shell.Chat.Hints);
        shell.Chat.InputText = DecaSentence;
        Assert.Equal("Fri", Hint(shell.Chat, CaptureHintKind.Deadline).Label);
    }

    [Fact]
    public async Task SubmittingAQuestion_ClearsTheDismissals()
    {
        var (shell, _) = ShellWithDeca();
        shell.Chat.InputText = DecaSentence;
        Hint(shell.Chat, CaptureHintKind.Deadline).DismissCommand.Execute(null);

        shell.Chat.InputText = "What is due Friday?";
        Assert.DoesNotContain(shell.Chat.Hints, hint => hint.Kind == CaptureHintKind.Deadline);
        await shell.Chat.SubmitCommand.ExecuteAsync(null);

        Assert.Empty(shell.Chat.Hints);
        shell.Chat.InputText = DecaSentence;
        Assert.Equal("Fri", Hint(shell.Chat, CaptureHintKind.Deadline).Label);
    }

    [Fact]
    public void ThePreviewTag_IsHiddenForTheBuiltInParser_EvenWithHints()
    {
        var (shell, _) = ShellWithDeca();

        shell.Chat.InputText = DecaSentence;

        Assert.NotEmpty(shell.Chat.Hints);
        Assert.False(shell.Chat.ShowPreviewTag);
    }

    [Theory]
    [InlineData(CaptureModelSource.Ollama)]
    [InlineData(CaptureModelSource.Claude)]
    public void ThePreviewTag_ShowsForAModel_OnlyWhileThereAreHints(CaptureModelSource source)
    {
        var store = new InMemorySettingsStore();
        var (shell, _) = ShellWithDeca(store);
        new CaptureModelSettings(store).Source = source;
        Assert.False(shell.Chat.ShowPreviewTag);

        var raised = new List<string?>();
        ((INotifyPropertyChanged)shell.Chat).PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        shell.Chat.InputText = DecaSentence;

        Assert.True(shell.Chat.ShowPreviewTag);
        Assert.Contains(nameof(ChatViewModel.ShowPreviewTag), raised);

        shell.Chat.InputText = "Water the plants";

        Assert.Empty(shell.Chat.Hints);
        Assert.False(shell.Chat.ShowPreviewTag);
    }

    [Fact]
    public void ThePreviewTag_IsRaisedOncePerKeystroke()
    {
        var store = new InMemorySettingsStore();
        var (shell, _) = ShellWithDeca(store);
        new CaptureModelSettings(store).Source = CaptureModelSource.Ollama;
        var raised = 0;
        ((INotifyPropertyChanged)shell.Chat).PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ChatViewModel.ShowPreviewTag))
            {
                raised++;
            }
        };

        shell.Chat.InputText = DecaSentence;

        Assert.Equal(1, raised);
    }

    [Fact]
    public void ThePreviewTag_FollowsASourceChangeMadeInSettings_ByTheNextKeystroke()
    {
        var store = new InMemorySettingsStore();
        var (shell, _) = ShellWithDeca(store);
        shell.Chat.InputText = DecaSentence;
        Assert.False(shell.Chat.ShowPreviewTag);

        new CaptureModelSettings(store).Source = CaptureModelSource.Claude;
        shell.Chat.InputText = DecaSentence + " today";

        Assert.True(shell.Chat.ShowPreviewTag);
    }

    private sealed class FailingSettingsStore : ISettingsStore
    {
        public string? Get(string key) => throw new SqliteException("The database is busy.", 5);

        public void Set(string key, string value) => throw new SqliteException("The database is busy.", 5);

        public void Remove(string key) => throw new SqliteException("The database is busy.", 5);
    }

    /// <summary>
    /// D3 binds the tag, so a getter that reads storage would throw out of a binding. The
    /// handler below reads it the way a binding does, on every raise.
    /// </summary>
    [Fact]
    public void AnUnreadableCaptureModelSetting_LeavesTheTagOff_AndNeverThrows()
    {
        var store = new InMemorySettingsStore();
        var clock = new FakeClock(TestShell.DesignDate);
        var permissions = new AiPermissionSettings(store);
        var ai = new AiService(
            new BeBoosted.Infrastructure.Ai.LocalHeuristicAiProvider(
                new InMemoryResourceRepository(), new InMemoryProjectRepository()),
            new InMemoryAiProvenanceRepository(), new InMemoryTaskRepository(), permissions, clock);
        var chat = new ChatViewModel(
            ai, permissions, new CaptureModelSettings(new FailingSettingsStore()),
            new InMemoryProjectRepository(), store, clock, new StrictNoticeSink());
        var seen = new List<bool>();
        ((INotifyPropertyChanged)chat).PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ChatViewModel.ShowPreviewTag))
            {
                seen.Add(chat.ShowPreviewTag);
            }
        };

        chat.InputText = DecaSentence;

        Assert.NotEmpty(chat.Hints);
        Assert.False(chat.ShowPreviewTag);
        Assert.All(seen, Assert.False);
    }

    [Fact]
    public void AnUnknownHintKind_IsRefused_RatherThanNamedAsAProject()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new CaptureHintViewModel(
            new CaptureHint((CaptureHintKind)99, "x", "x", 0, 1), _ => { }));

    [Fact]
    public async Task ThePlaceholder_TeachesTheInputShape_UntilTheFirstCaptureIsSent()
    {
        var store = new InMemorySettingsStore();
        var shell = TestShell.Create(store: store);
        Assert.Equal(FirstRunPlaceholder, shell.Chat.Placeholder);

        shell.Chat.InputText = "Review the economics chapter";
        await shell.Chat.SubmitCommand.ExecuteAsync(null);

        Assert.Equal(ChatViewModel.DefaultPlaceholder, shell.Chat.Placeholder);
        Assert.Equal("true", store.Get(SettingKeys.ComposerFirstCaptureSent));
        Assert.Equal(ChatViewModel.DefaultPlaceholder, TestShell.Create(store: store).Chat.Placeholder);
    }

    [Fact]
    public async Task AQuestion_DoesNotCountAsTheFirstCapture()
    {
        var store = new InMemorySettingsStore();
        var shell = TestShell.Create(store: store);

        shell.Chat.InputText = "What should I do first?";
        await shell.Chat.SubmitCommand.ExecuteAsync(null);

        Assert.Equal(FirstRunPlaceholder, shell.Chat.Placeholder);
        Assert.Null(store.Get(SettingKeys.ComposerFirstCaptureSent));
    }

    [Fact]
    public void TheScopedPlaceholder_WinsWhileScoped_AndTheFirstRunSentenceReturnsAfter()
    {
        var shell = TestShell.Create();

        shell.Chat.SetScope("College Admissions");
        Assert.Equal("Ask about College Admissions…", shell.Chat.Placeholder);

        shell.Chat.SetScope(null);
        Assert.Equal(FirstRunPlaceholder, shell.Chat.Placeholder);
    }

    [Fact]
    public async Task ACaptureSentWhileScoped_KeepsTheScopedPlaceholder_AndUnscopesToTheStandingOne()
    {
        var shell = TestShell.Create();
        shell.Chat.SetScope("College Admissions");

        shell.Chat.InputText = "Review the economics chapter";
        await shell.Chat.SubmitCommand.ExecuteAsync(null);

        Assert.Equal("Ask about College Admissions…", shell.Chat.Placeholder);
        shell.Chat.SetScope(null);
        Assert.Equal(ChatViewModel.DefaultPlaceholder, shell.Chat.Placeholder);
    }

    private sealed class FailingProjectRepository : IProjectRepository
    {
        public void Add(Project project) => throw new SqliteException("The database is busy.", 5);

        public void Update(Project project) => throw new SqliteException("The database is busy.", 5);

        public void Delete(ProjectId id) => throw new SqliteException("The database is busy.", 5);

        public Project? GetById(ProjectId id) => throw new SqliteException("The database is busy.", 5);

        public IReadOnlyList<Project> GetAll() => throw new SqliteException("The database is busy.", 5);
    }

    [Fact]
    public void AProjectReadFailure_StillShowsTheOtherHints_AndNeverThrowsIntoTheTextBox()
    {
        var store = new InMemorySettingsStore();
        var clock = new FakeClock(TestShell.DesignDate);
        var permissions = new AiPermissionSettings(store);
        var ai = new AiService(
            new BeBoosted.Infrastructure.Ai.LocalHeuristicAiProvider(
                new InMemoryResourceRepository(), new InMemoryProjectRepository()),
            new InMemoryAiProvenanceRepository(), new InMemoryTaskRepository(), permissions, clock);
        var chat = new ChatViewModel(
            ai, permissions, new CaptureModelSettings(store), new FailingProjectRepository(), store,
            clock, new StrictNoticeSink());

        chat.InputText = DecaSentence;

        Assert.Equal(
            [CaptureHintKind.Deadline, CaptureHintKind.Duration],
            chat.Hints.Select(hint => hint.Kind));
    }
}
