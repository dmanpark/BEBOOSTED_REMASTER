using System.Globalization;
using Avalonia.Media;
using BeBoosted.Application.Prioritization;
using BeBoosted.Domain;
using BeBoosted.Domain.Prioritization;
using BeBoosted.Domain.Projects;
using Microsoft.Data.Sqlite;
using Serilog;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A project the week's sort can ask about: it has at least one open task. The counts are
/// what its card shows — open tasks, and the visible week's approved local session minutes.
/// </summary>
public sealed record ProjectSortCandidate(Project Project, int OpenTaskCount, int ScheduledMinutes);

/// <summary>
/// One project card: its name, an edge in the project's accent, and mono metadata. The brush
/// is built on access, as the Projects cards build theirs, so the card itself holds no
/// Avalonia object.
/// </summary>
public sealed record ProjectSortCardViewModel(string Title, string AccentColor, string MetadataText)
    : SortCardViewModel(Title)
{
    public IBrush AccentBrush => AccentColor.Length > 0 ? ProjectsViewModel.BrushFor(AccentColor) : Brushes.Transparent;

    /// <summary><c>{4} open tasks · {6 h} scheduled</c>, with <c>1 open task</c> and <c>nothing scheduled</c>.</summary>
    public static string Metadata(int openTaskCount, int scheduledMinutes)
    {
        var open = openTaskCount == 1
            ? "1 open task"
            : string.Create(CultureInfo.CurrentCulture, $"{openTaskCount} open tasks");
        var scheduled = scheduledMinutes > 0
            ? $"{TaskRowViewModel.FormatDuration(TimeSpan.FromMinutes(scheduledMinutes))} scheduled"
            : "nothing scheduled";
        return $"{open} · {scheduled}";
    }
}

/// <summary>
/// The weekly project sort on the Priority Sort surface: "If only one project moves forward
/// this week, which should it be?" The same comparison mechanic, with project cards, no early
/// exit, and a tiered result. Abandoning it writes nothing; completing it writes the answers
/// and the order in one transaction.
/// </summary>
public sealed class ProjectSortViewModel : SortSurfaceViewModel
{
    /// <summary>The Copy's sentence for a failed save; the previous order stays in place.</summary>
    internal const string SaveFailedNotice = "Couldn't save the project order — nothing was changed. Try again.";

    private readonly ProjectComparisonSession _session;
    private readonly ProjectSortService _service;
    private readonly Dictionary<ProjectId, ProjectSortCandidate> _candidates;
    private readonly Action _onClosed;
    private readonly Action<IReadOnlyList<ProjectRank>> _onSaved;
    private ProjectSortCardViewModel? _leftCard;
    private ProjectSortCardViewModel? _rightCard;

    /// <summary>
    /// Runs a prepared session. <paramref name="candidates"/> must cover every project the
    /// session can name, seed anchors included, because they appear as comparison cards.
    /// </summary>
    /// <remarks>
    /// As with <see cref="PrioritySortViewModel"/>, a session that arrives already complete
    /// finishes here, inside construction, and a failed save throws out of <c>new</c>: the
    /// shell guards that construction from the outside. The comparison commands finish long
    /// after construction and guard themselves.
    /// </remarks>
    public ProjectSortViewModel(
        ProjectComparisonSession session,
        IReadOnlyList<ProjectSortCandidate> candidates,
        ProjectSortService service,
        INoticeSink notices,
        Action onClosed,
        Action<IReadOnlyList<ProjectRank>> onSaved)
        : base(notices)
    {
        _session = session;
        _service = service;
        _onClosed = onClosed;
        _onSaved = onSaved;
        _candidates = candidates.ToDictionary(c => c.Project.Id);
        if (_session.IsComplete)
        {
            Finish();
        }
        else
        {
            RefreshQuestion();
        }
    }

    public PlanningPeriod Period => _session.Period;

    public override string Prompt => "If only one project moves forward this week,\nwhich should it be?";

    /// <summary>
    /// No early exit: an unfinished project sort would leave projects at a shared trailing
    /// ordinal, which is the tie the scheduler already had before the sort.
    /// </summary>
    public override bool ShowBuildPlanNow => false;

    public override ProjectSortCardViewModel? LeftCard => _leftCard;

    public override ProjectSortCardViewModel? RightCard => _rightCard;

    protected override void Answer(ComparisonResult result)
    {
        if (IsFinished || _session.IsComplete)
        {
            return;
        }

        _session.Record(result);
        if (_session.IsComplete)
        {
            // Runs from a comparison command long after construction, so it guards itself.
            if (!TryMutate(Finish))
            {
                // Nothing was saved: put the last question back, so answering it again is
                // the "Try again." the sentence promises.
                _session.Undo();
                RefreshQuestion();
            }
        }
        else
        {
            RefreshQuestion();
        }
    }

    protected override void StepBack()
    {
        if (IsFinished || !_session.Undo())
        {
            return;
        }

        RefreshQuestion();
    }

    protected override void OnClose() => _onClosed();

    private void RefreshQuestion()
    {
        if (_session.CurrentComparison is not { } comparison)
        {
            return;
        }

        SetProperty(ref _leftCard, BuildCard(comparison.Left), nameof(LeftCard));
        SetProperty(ref _rightCard, BuildCard(comparison.Right), nameof(RightCard));
        StatusLabel = $"Project Sort · This week · Comparison {_session.ComparisonNumber}";
        Progress = _session.Progress;
        CanUndo = _session.CanUndo;
    }

    /// <summary>
    /// Saves, then shows the result. A storage failure becomes the Copy's sentence (a
    /// <see cref="DomainException"/>, which every guard passes to the person unchanged); the
    /// save is one transaction, so the previous order is still the saved one.
    /// </summary>
    private void Finish()
    {
        IReadOnlyList<ProjectRank> ranking;
        try
        {
            ranking = _service.Complete(_session);
        }
        catch (SqliteException error)
        {
            Log.Error(error, "The project sort could not be saved");
            throw new DomainException(SaveFailedNotice);
        }

        ResultGroups.Clear();
        foreach (var tierGroup in ranking.GroupBy(r => r.Tier).OrderBy(g => g.Key))
        {
            var entries = tierGroup
                .OrderBy(r => r.Rank)
                .Select(r => new RankEntryViewModel(
                    string.Create(CultureInfo.InvariantCulture, $"#{r.Rank}"), NameOf(r.ProjectId)))
                .ToList();
            ResultGroups.Add(new TierGroupViewModel(TierLabel(tierGroup.Key), tierGroup.Key, entries));
        }

        Progress = 1;
        StatusLabel = $"Project Sort · This week · {ComparisonCount(_session.AnsweredCount)}";
        IsFinished = true;
        CanUndo = false;
        _onSaved(ranking);
    }

    private string NameOf(ProjectId id)
        => _candidates.TryGetValue(id, out var candidate) ? candidate.Project.Name : "(deleted project)";

    private ProjectSortCardViewModel BuildCard(ProjectId id)
    {
        if (!_candidates.TryGetValue(id, out var candidate))
        {
            return new ProjectSortCardViewModel(NameOf(id), string.Empty, string.Empty);
        }

        return new ProjectSortCardViewModel(
            candidate.Project.Name,
            candidate.Project.AccentColor,
            ProjectSortCardViewModel.Metadata(candidate.OpenTaskCount, candidate.ScheduledMinutes));
    }
}
