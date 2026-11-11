using System.Collections.ObjectModel;
using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Projects;
using BeBoosted.Application.Settings;
using BeBoosted.Domain;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Serilog;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// What one "Add all" did. <c>Added</c> alone cannot tell a batch that was refused before
/// any of it was written from one that was attempted and failed partway — and since
/// <c>AiService.AcceptDrafts</c> is not atomic, only the second of those can have left
/// tasks in the Inbox. The caller needs both to decide whether offering a retry is safe.
/// </summary>
internal readonly record struct DraftAcceptance(int Added, bool WriteAttempted);

/// <summary>One proposed task row in the review list (title editable in place).</summary>
public sealed partial class DraftRowViewModel : ViewModelBase
{
    private readonly ChatReviewItemViewModel _owner;

    public DraftRowViewModel(ChatReviewItemViewModel owner, ExtractedTaskDraft draft, string? projectName)
    {
        _owner = owner;
        Draft = draft;
        EditTitle = draft.Title;
        var parts = new List<string>(4);
        if (projectName is not null)
        {
            parts.Add(projectName);
        }

        if (draft.Deadline is { } deadline)
        {
            parts.Add($"due {deadline.ToString("ddd", CultureInfo.CurrentCulture)}");
        }

        if (draft.EstimatedDuration is { } duration)
        {
            parts.Add(TaskRowViewModel.FormatDuration(duration));
        }

        parts.Add(draft.SourceDescription);
        MetaText = string.Join(" · ", parts);
    }

    public ExtractedTaskDraft Draft { get; }

    public string MetaText { get; }

    [ObservableProperty]
    public partial string EditTitle { get; set; }

    public ExtractedTaskDraft Edited => Draft with { Title = EditTitle.Trim() };

    [RelayCommand]
    private void Dismiss() => _owner.Dismiss(this);
}

/// <summary>
/// One live hint chip under the composer: what the built-in parser sees in the text.
/// Dismissing it keeps that attribute off every draft the next capture produces.
/// </summary>
public sealed partial class CaptureHintViewModel(CaptureHint hint, Action<CaptureHintViewModel> dismiss)
    : ViewModelBase
{
    public CaptureHintKind Kind { get; } = hint.Kind;

    public string Label { get; } = hint.Label;

    public string AccessibleName { get; } = hint.Kind switch
    {
        CaptureHintKind.Deadline => $"Deadline {hint.AccessibleLabel}, remove",
        CaptureHintKind.Duration => $"Estimate {hint.AccessibleLabel}, remove",
        CaptureHintKind.Project => $"Project {hint.AccessibleLabel}, remove",
        _ => throw new ArgumentOutOfRangeException(nameof(hint), hint.Kind, "Unknown capture hint kind."),
    };

    [RelayCommand]
    private void Dismiss() => dismiss(this);
}

public abstract class ChatItemViewModel : ViewModelBase;

public sealed class ChatUserMessageViewModel(string text) : ChatItemViewModel
{
    public string Text { get; } = text;
}

public sealed class ChatAssistantMessageViewModel(
    string text, IReadOnlyList<CitationChipViewModel>? citations = null) : ChatItemViewModel
{
    public string Text { get; } = text;

    public IReadOnlyList<CitationChipViewModel> Citations { get; } = citations ?? [];

    public bool HasCitations => Citations.Count > 0;
}

public sealed partial class CitationChipViewModel(string label, ResourceId resourceId, Action<ResourceId> open)
    : ViewModelBase
{
    public string Label { get; } = label;

    [RelayCommand]
    private void Open() => open(resourceId);
}

/// <summary>Frame 07: the reviewable task list an extraction produces.</summary>
public sealed partial class ChatReviewItemViewModel : ChatItemViewModel
{
    private readonly ChatViewModel _owner;

    public ChatReviewItemViewModel(
        ChatViewModel owner,
        IReadOnlyList<ExtractedTaskDraft> drafts,
        Func<ProjectId?, string?> projectNameLookup)
    {
        _owner = owner;
        foreach (var draft in drafts)
        {
            Drafts.Add(new DraftRowViewModel(this, draft, projectNameLookup(draft.ProjectId)));
        }
    }

    public ObservableCollection<DraftRowViewModel> Drafts { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPending))]
    [NotifyPropertyChangedFor(nameof(AddAllLabel))]
    public partial string? ResolutionText { get; private set; }

    public bool IsPending => ResolutionText is null;

    public string HeaderText => Drafts.Count == 1
        ? "I found 1 task. Review it before it joins your Inbox:"
        : $"I found {Drafts.Count} tasks. Review them before they join your Inbox:";

    public string AddAllLabel => Drafts.Count == 1 ? "Add task" : $"Add all {Drafts.Count}";

    internal void Dismiss(DraftRowViewModel row)
    {
        Drafts.Remove(row);
        OnPropertyChanged(nameof(AddAllLabel));
        OnPropertyChanged(nameof(HeaderText));
        if (Drafts.Count == 0)
        {
            ResolutionText = "Dismissed — nothing was added.";
        }
    }

    [RelayCommand]
    private void AddAll()
    {
        var pending = Drafts.Count;
        var outcome = _owner.AcceptDrafts(Drafts.Select(d => d.Edited).ToList());
        if (outcome.Added == 0 && pending > 0)
        {
            if (!outcome.WriteAttempted)
            {
                // The batch was refused before anything was written, so nothing is in the
                // Inbox and nothing can be duplicated. The guard already reported why (a
                // blank title, most likely); leave the drafts in place so it can be fixed
                // and Add all retried, rather than claiming "Added 0 tasks" and
                // discarding them.
                return;
            }

            // A write was attempted and failed anyway, and AiService.AcceptDrafts is not
            // atomic — so one or more of these may already be in the Inbox and this side
            // cannot tell which. Offering the retry here would be offering a duplicate
            // (whole-branch review, should-fix 2), so the review closes and points at the
            // one place the user can check.
            ResolutionText =
                "Something went wrong partway through adding these — check your Inbox, "
                + "some of them may already be there.";
            Drafts.Clear();
            return;
        }

        ResolutionText = outcome.Added == 1
            ? "Added 1 task to your Inbox."
            : $"Added {outcome.Added} tasks to your Inbox.";
        Drafts.Clear();
    }

    [RelayCommand]
    private void DismissAll()
    {
        Drafts.Clear();
        ResolutionText = "Dismissed — nothing was added.";
    }
}

/// <summary>
/// The chatbot composer: a collapsed strip that expands temporarily over the current
/// surface. Deterministic local provider in v1 — capture review, project-scoped answers
/// with citations, and plan requests, all provenance-tracked.
/// </summary>
public sealed partial class ChatViewModel : GuardedViewModelBase
{
    private readonly AiService _ai;
    private readonly AiPermissionSettings _permissions;
    private readonly CaptureModelSettings _captureModel;
    private readonly IProjectRepository _projects;
    private readonly ISettingsStore _settings;
    private readonly IClock _clock;

    /// <summary>Hint kinds the user removed; held while typing, cleared on any submit.</summary>
    private readonly HashSet<CaptureHintKind> _dismissed = [];

    private Func<AiContext>? _contextProvider;
    private Func<ProjectId?, string?>? _projectNameLookup;
    private Func<PlanningPeriod, string>? _requestPlan;
    private Action? _onTasksChanged;
    private Action<ResourceId>? _openResource;
    private string? _scopeName;
    private bool _firstCaptureSent;

    /// <summary>Whether the last hints read found a model configured (not the heuristic).</summary>
    private bool _hintsPreviewAModel;
    private bool _showPreviewTag;

    public ChatViewModel(
        AiService ai,
        AiPermissionSettings permissions,
        CaptureModelSettings captureModel,
        IProjectRepository projects,
        ISettingsStore settings,
        IClock clock,
        INoticeSink notices)
        : base(notices)
    {
        _ai = ai;
        _permissions = permissions;
        _captureModel = captureModel;
        _projects = projects;
        _settings = settings;
        _clock = clock;
        _firstCaptureSent = settings.Get(SettingKeys.ComposerFirstCaptureSent) == "true";
        Placeholder = UnscopedPlaceholder;
    }

    /// <summary>Wired by the shell after construction (avoids a ViewModel dependency cycle).</summary>
    public void Attach(
        Func<AiContext> contextProvider,
        Func<ProjectId?, string?> projectNameLookup,
        Func<PlanningPeriod, string> requestPlan,
        Action onTasksChanged,
        Action<ResourceId> openResource)
    {
        _contextProvider = contextProvider;
        _projectNameLookup = projectNameLookup;
        _requestPlan = requestPlan;
        _onTasksChanged = onTasksChanged;
        _openResource = openResource;
    }

    public ObservableCollection<ChatItemViewModel> Items { get; } = [];

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial string InputText { get; set; } = string.Empty;

    [ObservableProperty]
    /// <summary>
    /// The composer's only guidance, so it has to teach the feature rather than name
    /// the app: a first-time user has no other reason to believe a whole paragraph is
    /// welcome here.
    /// </summary>
    public partial string Placeholder { get; set; } = DefaultPlaceholder;

    internal const string DefaultPlaceholder =
        "Describe your tasks in your own words — one line or a paragraph…";

    /// <summary>Shown until the first capture is sent: it demonstrates the input shape.</summary>
    internal const string FirstRunPlaceholder =
        "Type what you need to do, e.g. “Finish the DECA deck before Friday, about 2 hours”";

    private string UnscopedPlaceholder => _firstCaptureSent ? DefaultPlaceholder : FirstRunPlaceholder;

    public bool HasItems => Items.Count > 0;

    /// <summary>What the built-in parser sees in the text, minus anything dismissed.</summary>
    public ObservableCollection<CaptureHintViewModel> Hints { get; } = [];

    /// <summary>
    /// The hints always come from the built-in parser; with a model configured its result
    /// may differ, so the row is marked as a preview. Computed once per hints recompute
    /// (never a storage read in a binding getter), so a source change made in Settings
    /// shows by the next keystroke.
    /// </summary>
    public bool ShowPreviewTag => _showPreviewTag;

    /// <summary>Scopes the composer to a project ("Ask about College Admissions…").</summary>
    public void SetScope(string? projectName)
    {
        _scopeName = projectName;
        Placeholder = projectName is null
            ? UnscopedPlaceholder
            : $"Ask about {projectName}…";
    }

    partial void OnInputTextChanged(string value) => RecomputeHints(value);

    private void RecomputeHints(string text)
    {
        Hints.Clear();
        if (!string.IsNullOrWhiteSpace(text))
        {
            var (projects, previewAModel) = ReadHintInputs();
            _hintsPreviewAModel = previewAModel;
            foreach (var hint in CapturePhraseParser.Hints(text, HintToday(), projects))
            {
                if (!_dismissed.Contains(hint.Kind))
                {
                    Hints.Add(new CaptureHintViewModel(hint, DismissHint));
                }
            }
        }

        UpdatePreviewTag();
    }

    /// <summary>The same date the capture itself will use.</summary>
    private DateOnly HintToday() => _contextProvider is { } context ? context().Today : _clock.Today;

    /// <summary>
    /// Read on every keystroke, so a storage hiccup must not throw into the text box: the
    /// project chip is simply missing and the preview tag off until the next read succeeds.
    /// </summary>
    private (List<(ProjectId Id, string Name)> Projects, bool PreviewAModel) ReadHintInputs()
    {
        try
        {
            var projects = _projects.GetAll().Select(project => (project.Id, project.Name)).ToList();
            return (projects, _captureModel.Source != CaptureModelSource.Heuristic);
        }
        catch (SqliteException error)
        {
            Log.Error(error, "Could not read projects or the capture model for the composer hints");
            return ([], false);
        }
    }

    private void UpdatePreviewTag()
    {
        _showPreviewTag = _hintsPreviewAModel && Hints.Count > 0;
        OnPropertyChanged(nameof(ShowPreviewTag));
    }

    private void DismissHint(CaptureHintViewModel hint)
    {
        _dismissed.Add(hint.Kind);
        Hints.Remove(hint);
        UpdatePreviewTag();
    }

    [RelayCommand]
    private void Collapse() => IsExpanded = false;

    [RelayCommand]
    private async Task SubmitAsync()
    {
        var text = InputText.Trim();
        if (text.Length == 0 || _contextProvider is null)
        {
            return;
        }

        // Dismissals belong to this message alone: a capture applies them, a question or
        // a plan request ignores them, and either way the next message starts clean.
        var dismissed = _dismissed.ToHashSet();
        _dismissed.Clear();
        InputText = string.Empty; // also clears the hints, through OnInputTextChanged
        IsExpanded = true;
        Items.Add(new ChatUserMessageViewModel(text));
        OnPropertyChanged(nameof(HasItems));

        var context = _contextProvider();
        if (IsPlanRequest(text))
        {
            Items.Add(new ChatAssistantMessageViewModel(HandlePlanRequest(text, context.Today)));
            return;
        }

        if (context.ActiveProjectId is { } projectId && IsQuestion(text))
        {
            // Awaited on a [RelayCommand]'s AsyncRelayCommand: a throw here rethrows on
            // the captured synchronization context, past anything the button could
            // catch, so it needs TryMutateAsync rather than a bare try/catch.
            await TryMutateAsync(async () =>
            {
                var outcome = await _ai.AskProjectAsync(projectId, text);
                var citations = outcome.Citations
                    .Select(citation => new CitationChipViewModel(
                        citation.Title, citation.Id, id => _openResource?.Invoke(id)))
                    .ToList();
                Items.Add(new ChatAssistantMessageViewModel(outcome.Answer.AnswerText, citations));
            });
            return;
        }

        if (IsQuestion(text))
        {
            Items.Add(new ChatAssistantMessageViewModel(
                "Open a project (or ask from inside one) and I'll answer from its Files, with sources."));
            return;
        }

        MarkFirstCaptureSent();
        TaskExtractionOutcome? extraction = null;
        var extractedOk = await TryMutateAsync(async () =>
        {
            extraction = await _ai.ExtractTasksAsync(text, context, dismissed: dismissed);
        });
        if (!extractedOk || extraction is null)
        {
            // Reported through the guard already; nothing more to add to the transcript.
            return;
        }

        if (extraction.DegradedNotice is { } degraded)
        {
            // Before the drafts, because it explains them.
            Items.Add(new ChatAssistantMessageViewModel(degraded));
        }

        if (extraction.Drafts.Count == 0)
        {
            Items.Add(new ChatAssistantMessageViewModel(
                "I couldn't find a task in that. Try describing what needs to get done."));
            return;
        }

        if (extraction.AddedAutomatically)
        {
            _onTasksChanged?.Invoke();
            var titles = string.Join("\n", extraction.AddedTasks.Select(t => $"• {t.Title}"));
            Items.Add(new ChatAssistantMessageViewModel(
                $"Added {extraction.AddedTasks.Count} task{(extraction.AddedTasks.Count == 1 ? string.Empty : "s")} "
                + $"to your Inbox (labeled AI added):\n{titles}"));
            return;
        }

        Items.Add(new ChatReviewItemViewModel(this, extraction.Drafts, _projectNameLookup ?? (_ => null)));
    }

    /// <summary>
    /// A blank title (a draft edited down to nothing in the review list) reaches
    /// <c>TaskItem.Create</c>'s invariant here — the one user-reachable throw on this
    /// path. Returns 0 on a guarded failure so the caller can tell "nothing to add"
    /// from "the write was refused" without duplicating the report.
    /// </summary>
    /// <remarks>
    /// <c>_onTasksChanged</c> is the guard's <c>refresh</c>, not part of the mutation:
    /// fix round 1 found it inline, which meant a rebuild throw <em>after a successful
    /// write</em> reported "that didn't save" and left the drafts on screen — inviting a
    /// duplicate submission of work that had already landed. Separating them means a
    /// refresh failure is reported as one ("saved, but this view could not be updated"),
    /// never disowning a write that committed.
    /// </remarks>
    internal DraftAcceptance AcceptDrafts(IReadOnlyList<ExtractedTaskDraft> drafts)
    {
        var added = 0;
        var attempted = false;
        TryMutate(
            () =>
            {
                // Whole-branch review, should-fix 2. AiService.AcceptDrafts persists one
                // task at a time with no transaction, so a draft the domain refuses
                // partway through leaves the ones before it in the store while this
                // reports none added — and the caller's "fix it and press Add all again"
                // affordance then adds those a second time.
                //
                // Constructing every task first refuses the batch as a whole before any
                // of it is written. TaskItem.Create is pure — it validates and returns,
                // touching no repository — and using it rather than a hand-written blank
                // check keeps the rule and the sentence the user reads in the domain,
                // where the real write will apply them again.
                //
                // Anything this misses (a rule the real call applies with the provenance
                // id, or a storage failure) still falls through to the real write, and
                // `attempted` tells the caller that a partial batch is possible — which
                // is the arm where the retry is withdrawn instead.
                foreach (var draft in drafts)
                {
                    _ = TaskItem.Create(
                        draft.Title,
                        _clock.Now,
                        TaskOrigin.Ai,
                        estimatedDuration: draft.EstimatedDuration,
                        deadline: draft.Deadline,
                        projectId: draft.ProjectId);
                }

                attempted = true;
                added = _ai.AcceptDrafts(drafts).Count;
            },
            refresh: () => _onTasksChanged?.Invoke());
        return new DraftAcceptance(added, attempted);
    }

    /// <summary>
    /// The first capture retires the first-run placeholder for good. A background
    /// preference: losing the write only means the example shows once more next launch.
    /// </summary>
    private void MarkFirstCaptureSent()
    {
        if (_firstCaptureSent)
        {
            return;
        }

        _firstCaptureSent = true;
        PreferenceWriteGuard.BestEffort(() => _settings.Set(SettingKeys.ComposerFirstCaptureSent, "true"));
        if (_scopeName is null)
        {
            Placeholder = DefaultPlaceholder;
        }
    }

    private string HandlePlanRequest(string text, DateOnly today)
    {
        var period = text.Contains("week", StringComparison.OrdinalIgnoreCase)
            ? PlanningPeriod.ForWeek(today)
            : PlanningPeriod.ForToday(today);
        return _requestPlan?.Invoke(period) ?? "Planning isn't available right now.";
    }

    internal static bool IsPlanRequest(string text)
        => System.Text.RegularExpressions.Regex.IsMatch(
            text, @"^\s*plan\b|\bplan\s+(my\s+)?(today|day|week)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    internal static bool IsQuestion(string text)
        => text.TrimEnd().EndsWith('?')
            || System.Text.RegularExpressions.Regex.IsMatch(
                text, @"^\s*(what|how|when|where|which|who|should|does|do|is|are|can)\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
}
