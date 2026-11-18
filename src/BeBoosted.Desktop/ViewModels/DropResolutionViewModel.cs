using BeBoosted.Application.Calendar;
using BeBoosted.Domain;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The flyout a drop opens when it would displace another session (H2): a session moved on the
/// Week grid, or an Inbox task dropped on it. Nothing is written until one of its choices runs:
/// Swap (offered only for a session already on the calendar, dropped on exactly one other, when
/// the service would accept the swap), Push, Keep the overlap, or Cancel, which is the flyout
/// closing with nothing chosen. What it offers comes from the service's reads, which the
/// <see cref="CalendarViewModel"/> made when the drop landed; this decides no rule of its own.
/// </summary>
public sealed partial class DropResolutionViewModel : ViewModelBase
{
    private readonly CalendarViewModel _owner;

    internal DropResolutionViewModel(
        CalendarViewModel owner,
        CalendarBlockViewModel? block,
        TaskId? taskId,
        DateOnly date,
        TimeOnly start,
        DisplaceableSession? swapTarget,
        string pushText,
        SessionPlace? displacedGhost,
        IReadOnlyDictionary<SessionRef, string> titles)
    {
        _owner = owner;
        Block = block;
        TaskId = taskId;
        Date = date;
        Start = start;
        SwapTarget = swapTarget;
        PushText = pushText;
        DisplacedGhost = displacedGhost;
        Titles = titles;
    }

    /// <summary>The session moved on the grid, or null for an Inbox drop.</summary>
    internal CalendarBlockViewModel? Block { get; }

    /// <summary>The Inbox task dropped on the grid, or null for a session moved on it.</summary>
    internal TaskId? TaskId { get; }

    /// <summary>Where the drop landed: the date and snapped start a plain move would get.</summary>
    internal DateOnly Date { get; }

    internal TimeOnly Start { get; }

    /// <summary>The one session Swap would exchange with, or null when Swap is not offered.</summary>
    internal DisplaceableSession? SwapTarget { get; }

    /// <summary>Every session this drop named, by its title, for the push's toast.</summary>
    internal IReadOnlyDictionary<SessionRef, string> Titles { get; }

    /// <summary>
    /// Where a push would put the first session it moves: the second ghost, drawn while the
    /// flyout is open. Null when no ghost is drawn (the push would not fit before midnight).
    /// </summary>
    public SessionPlace? DisplacedGhost { get; }

    public bool CanSwap => SwapTarget is not null;

    public string SwapText => SwapTarget is { } target ? $"Swap with {target.Title}" : string.Empty;

    public string PushText { get; }

    /// <summary>
    /// Whether one of the choices has run. A drop is resolved once: a second press that reaches
    /// the flyout before its posted close (a double click, a held Enter) does nothing, so a swap
    /// is never swapped back by its own echo.
    /// </summary>
    internal bool IsChosen { get; private set; }

    [RelayCommand]
    private void Swap()
    {
        if (Choose())
        {
            _owner.SwapOnDrop(this);
        }
    }

    [RelayCommand]
    private void Push()
    {
        if (Choose())
        {
            _owner.PushOnDrop(this);
        }
    }

    [RelayCommand]
    private void KeepOverlap()
    {
        if (Choose())
        {
            _owner.KeepOverlapOnDrop(this);
        }
    }

    private bool Choose()
    {
        if (IsChosen)
        {
            return false;
        }

        IsChosen = true;
        return true;
    }
}
