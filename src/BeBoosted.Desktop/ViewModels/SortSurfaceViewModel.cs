using System.Collections.ObjectModel;
using BeBoosted.Domain.Prioritization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One card in a comparison pair. The sort surface binds only its title (the card's
/// accessible name); its body is drawn by a DataTemplate keyed on the card's own type.
/// </summary>
public abstract record SortCardViewModel(string Title);

/// <summary>
/// Everything <c>PrioritySortView</c> binds, shared by the task sort and the project sort so
/// both run on the one surface: the prompt, two cards, the tie, Back, the progress strip, the
/// status line, and the tiered result stage. Each sort supplies its own session behind the
/// commands.
/// </summary>
public abstract partial class SortSurfaceViewModel : GuardedViewModelBase
{
    protected SortSurfaceViewModel(INoticeSink notices)
        : base(notices)
    {
    }

    public abstract string Prompt { get; }

    /// <summary>Whether the surface offers the early exit, "Build my plan now".</summary>
    public abstract bool ShowBuildPlanNow { get; }

    public abstract SortCardViewModel? LeftCard { get; }

    public abstract SortCardViewModel? RightCard { get; }

    /// <summary>A sentence for the result stage; empty when there is nothing to explain.</summary>
    public virtual string ResultsNote => string.Empty;

    public bool HasResultsNote => ResultsNote.Length > 0;

    public ObservableCollection<TierGroupViewModel> ResultGroups { get; } = [];

    [ObservableProperty]
    public partial string StatusLabel { get; protected set; } = string.Empty;

    [ObservableProperty]
    public partial double Progress { get; protected set; }

    [ObservableProperty]
    public partial bool IsFinished { get; protected set; }

    [ObservableProperty]
    public partial bool CanUndo { get; protected set; }

    [RelayCommand]
    private void ChooseLeft() => Answer(ComparisonResult.LeftWins);

    [RelayCommand]
    private void ChooseRight() => Answer(ComparisonResult.RightWins);

    /// <summary>"Too tough to decide": records a real tie and continues immediately.</summary>
    [RelayCommand]
    private void ChooseTie() => Answer(ComparisonResult.Tie);

    [RelayCommand]
    private void Undo() => StepBack();

    [RelayCommand]
    private void BuildPlanNow() => FinishEarly();

    [RelayCommand]
    private void Close() => OnClose();

    protected abstract void Answer(ComparisonResult result);

    /// <summary>Back: returns to the previous question.</summary>
    protected abstract void StepBack();

    /// <summary>The early exit; a sort that does not offer it does nothing here.</summary>
    protected virtual void FinishEarly()
    {
    }

    protected abstract void OnClose();

    /// <summary>A finished sort's count: <c>1 comparison</c>, <c>{n} comparisons</c> (S3, the owner's plural).</summary>
    protected static string ComparisonCount(int count)
        => count == 1 ? "1 comparison" : $"{count} comparisons";

    protected static string TierLabel(PlanningTier tier) => tier switch
    {
        PlanningTier.ProtectNow => "Protect now",
        PlanningTier.AdvanceNext => "Advance next",
        _ => "Can wait",
    };
}
