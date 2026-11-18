using BeBoosted.Application.Ai;
using BeBoosted.Application.Tasks;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Whole-branch review, should-fix 2. This branch added the "leave the drafts in place
/// so it can be fixed and Add all retried" affordance to
/// <c>ChatReviewItemViewModel.AddAll</c>. <c>AiService.AcceptDrafts</c> is not atomic —
/// it calls <c>tasks.Add</c> once per draft with no transaction — so a batch that fails
/// partway persists the drafts before the failure and still reports none added. Retrying
/// on that path re-adds the ones that already landed.
///
/// The non-atomicity itself is an Application-layer concern and stays parked. What is
/// fixed here is the Desktop-side affordance, in two halves:
///
/// <list type="number">
/// <item>The batch is validated before any of it is written, so the one user-reachable
/// refusal — a draft edited down to a blank title — never produces a partial batch and
/// the retry is genuinely safe.</item>
/// <item>When a write really was attempted and failed anyway, the retry is not offered:
/// the review closes and points at the Inbox instead.</item>
/// </list>
/// </summary>
public sealed class DraftBatchSafetyTests
{
    private sealed class TwoDraftProvider : IAiProvider
    {
        public Task<CaptureExtractionResult> ExtractTasksAsync(
            string message, AiContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(new CaptureExtractionResult(
            [
                new ExtractedTaskDraft("Finish the lab report", null, null, null, "from your message"),
                new ExtractedTaskDraft("Email the recommendation request", null, null, null, "from your message"),
            ]));

        public Task<TaskMetadataSuggestion> SuggestMetadataAsync(
            string title, AiContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(new TaskMetadataSuggestion(null, null));

        public Task<ProjectAnswerResult> AnswerQuestionAsync(
            ProjectId projectId, string question, CancellationToken cancellationToken = default)
            => Task.FromResult(new ProjectAnswerResult("no answer", []));
    }

    /// <summary>Delegates to the shared store, but the Nth <c>Add</c> onwards throws.</summary>
    private sealed class FailsAfterNAdds(InMemoryTaskRepository inner, int succeedingAdds) : ITaskRepository
    {
        private int _added;

        public void Add(TaskItem task)
        {
            if (_added++ >= succeedingAdds)
            {
                throw new InvalidOperationException("The tasks table could not be written.");
            }

            inner.Add(task);
        }

        public void Update(TaskItem task) => inner.Update(task);

        public void Delete(TaskId id) => inner.Delete(id);

        public TaskItem? GetById(TaskId id) => inner.GetById(id);

        public IReadOnlyList<TaskItem> GetAll() => inner.GetAll();

        public IReadOnlyList<TaskItem> GetOpen() => inner.GetOpen();
    }

    private static (ChatViewModel Chat, FailureNotice Notices) Chat(ITaskRepository tasks)
    {
        var clock = new FakeClock(TestShell.DesignDate);
        var store = new InMemorySettingsStore();
        var permissions = new AiPermissionSettings(store);
        var ai = new AiService(
            new TwoDraftProvider(), new InMemoryAiProvenanceRepository(), tasks, permissions, clock);
        var notices = new FailureNotice();
        var chat = new ChatViewModel(
            ai, permissions, new CaptureModelSettings(store), new InMemoryProjectRepository(), store,
            clock, notices);
        chat.Attach(
            contextProvider: () => new AiContext(null, clock.Today),
            projectNameLookup: _ => null,
            requestPlan: _ => string.Empty,
            onTasksChanged: () => { },
            openResource: _ => { });
        return (chat, notices);
    }

    private static async Task<ChatReviewItemViewModel> ReviewAsync(ChatViewModel chat)
    {
        chat.InputText = "Finish the lab report and email the recommendation request.";
        await chat.SubmitCommand.ExecuteAsync(TestContext.Current.CancellationToken);
        var review = Assert.IsType<ChatReviewItemViewModel>(chat.Items[^1]);
        Assert.Equal(2, review.Drafts.Count); // the probe is about a batch, not a single draft
        return review;
    }

    /// <summary>
    /// The blank title is on the <em>second</em> draft, which is what the existing
    /// blank-title test cannot see: it blanks the first, so the domain refuses before
    /// anything is written and the batch looks atomic by luck of ordering. Here the first
    /// draft would already be in the store by the time the second is refused.
    /// </summary>
    [Fact]
    public async Task AddingAllDraftsWhenALaterOneHasABlankTitle_WritesNoneOfThem()
    {
        var tasks = new InMemoryTaskRepository();
        var (chat, notices) = Chat(tasks);
        var review = await ReviewAsync(chat);
        review.Drafts[1].EditTitle = "   "; // trims to blank

        var exception = Record.Exception(() => review.AddAllCommand.Execute(null));

        Assert.Null(exception);
        Assert.Empty(tasks.GetAll()); // not one of them landed, so a retry cannot duplicate
        Assert.True(notices.HasMessage);
        Assert.Equal("A task needs a title.", notices.Message);
        Assert.True(review.IsPending); // the drafts stay, to be fixed and retried
        Assert.Equal(2, review.Drafts.Count);
    }

    /// <summary>
    /// The other half: the batch passed validation, the write was attempted, and it still
    /// failed partway. Some of these drafts are in the Inbox now and the Desktop layer
    /// cannot tell which, so the one thing it must not do is invite the user to press
    /// "Add all" again.
    /// </summary>
    [Fact]
    public async Task AddingAllDraftsWhoseWriteFailsPartway_DoesNotOfferARetry()
    {
        var inner = new InMemoryTaskRepository();
        var (chat, notices) = Chat(new FailsAfterNAdds(inner, succeedingAdds: 1));
        var review = await ReviewAsync(chat);

        var exception = Record.Exception(() => review.AddAllCommand.Execute(null));

        Assert.Null(exception);
        Assert.Single(inner.GetAll()); // the first draft did land — this is the partial batch
        Assert.True(notices.HasMessage);
        Assert.False(review.IsPending); // no "Add all" left to press
        Assert.Empty(review.Drafts);
        Assert.Contains("Inbox", review.ResolutionText!, StringComparison.Ordinal);
        Assert.Contains("already", review.ResolutionText!, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>An ordinary batch still lands whole and still says so.</summary>
    [Fact]
    public async Task AddingAllValidDrafts_StillAddsThemAll()
    {
        var tasks = new InMemoryTaskRepository();
        var (chat, _) = Chat(tasks);
        var review = await ReviewAsync(chat);

        review.AddAllCommand.Execute(null);

        Assert.Equal(2, tasks.GetAll().Count);
        Assert.Equal("Added 2 tasks to your Inbox.", review.ResolutionText);
        Assert.Empty(review.Drafts);
    }
}
