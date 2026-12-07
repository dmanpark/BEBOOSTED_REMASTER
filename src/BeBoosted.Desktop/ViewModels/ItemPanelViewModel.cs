using System.Collections.ObjectModel;
using System.Globalization;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Planning;
using BeBoosted.Domain.Projects.Sections;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The item panel (spec "Sections", item panel; frame C2): a Tracker item or a Sequence step
/// opened over the project page's right column. The owner edits its title, status (a step's done
/// flag in its place, and no number), number and spec text, each saved when committed with one
/// reload and one announcement. Beside the status the owner set, the panel
/// shows the evidence from the session ledger and each linked task's own sessions; the two are
/// allowed to disagree, and nothing here changes one to match the other. ATTACHED lists the
/// Board cards attached to the item, each with its detach button, and Attach card picks from the
/// project's Board, leaving out the cards the item already has.
/// </summary>
public sealed partial class ItemPanelViewModel : GuardedViewModelBase
{
    /// <summary>The Copy table's evidence line when no linked task has a Done session.</summary>
    public const string NoEvidenceText = "No finished sessions yet.";

    /// <summary>The Copy table's notice for number-field text that does not parse as a number.</summary>
    public const string NotANumberText = "Enter a number.";

    private readonly SectionService _sections;
    private readonly Action _announce;
    private readonly Action _close;
    private SectionItem _item;
    private ProjectSection _section;

    private ItemPanelViewModel(
        SectionItem item, ProjectSection section, Snapshot snapshot, SectionService sections,
        INoticeSink notices, Action announce, Action close)
        : base(notices)
    {
        _sections = sections;
        _announce = announce;
        _close = close;
        _item = item;
        _section = section;
        StatusOptions = [.. Enum.GetValues<ItemStatus>().Select(s => new ItemStatusOptionViewModel(this, s))];
        Show(snapshot);
    }

    /// <summary>Everything the panel reads beside the item, read together so a failed read changes nothing.</summary>
    private sealed record Snapshot(
        ItemEvidence Evidence, IReadOnlyList<AttachedCard> Attached, IReadOnlyList<AttachedCard> Attachable)
    {
        public static Snapshot Read(SectionService sections, SectionItemId id)
            => new(sections.GetEvidence(id), sections.GetAttachedCards(id), sections.GetAttachableCards(id));
    }

    /// <summary>Reads the item and its evidence and builds the panel; a failed read throws to the caller's guard.</summary>
    internal static ItemPanelViewModel Read(
        SectionItemId id, ProjectSection section, SectionService sections, INoticeSink notices, Action announce, Action close)
    {
        var item = FindItem(sections, section.Id, id);
        return new ItemPanelViewModel(item, section, Snapshot.Read(sections, id), sections, notices, announce, close);
    }

    public SectionItemId ItemId => _item.Id;

    public ItemStatus Status => _item.Status;

    /// <summary>A Sequence step: the done flag stands in for the segmented status, and there is no number.</summary>
    public bool IsSequence => _section.Kind == SectionKind.Sequence;

    public bool ShowsStatus => !IsSequence;

    public bool ShowsNumber => !IsSequence;

    /// <summary>A step's done flag: checked when its status is Done.</summary>
    public bool IsDone => _item.Status == ItemStatus.Done;

    /// <summary>The done flag's accessible name, as the step's checkbox in the list says it.</summary>
    public string DoneName => SequenceStepViewModel.CheckNameFor(_item.Title, IsDone);

    /// <summary>The title field; committed with Enter or when the field loses focus.</summary>
    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    /// <summary>Planned, In progress, Done and Dropped, as one segmented control.</summary>
    public IReadOnlyList<ItemStatusOptionViewModel> StatusOptions { get; }

    /// <summary>The section's number label in mono capitals ("HP"), or nothing.</summary>
    public string NumberLabel => TrackerSectionViewModel.HeaderFor(_section.NumberLabel);

    public string NumberFieldName => _section.NumberLabel is { Length: > 0 } label ? label : "Number";

    [ObservableProperty]
    public partial string NumberText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SpecText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EvidenceText { get; private set; } = NoEvidenceText;

    [ObservableProperty]
    public partial bool HasEvidence { get; private set; }

    public ObservableCollection<LinkedTaskRowViewModel> LinkedTasks { get; } = [];

    public bool HasLinkedTasks => LinkedTasks.Count > 0;

    /// <summary>ATTACHED: the item's cards in its order, each with its detach button.</summary>
    public ObservableCollection<AttachedCardViewModel> Attached { get; } = [];

    public bool HasAttached => Attached.Count > 0;

    /// <summary>What Attach card offers: the project's Board cards not attached to this item yet.</summary>
    public ObservableCollection<AttachedCardViewModel> AttachChoices { get; } = [];

    /// <summary>Attach card is enabled while the Board holds a card this item doesn't have.</summary>
    public bool CanAttach => AttachChoices.Count > 0;

    public string CloseName => $"Close {_item.Title}";

    /// <summary>Set once the panel has closed: an edit committed after that (a field losing focus as it goes) writes nothing.</summary>
    public bool IsClosed { get; private set; }

    // ---- the Copy table's lines --------------------------------------------------------------

    /// <summary><c>4 sessions · 5 h 30 · last Tue, Nov 24</c>, or <c>No finished sessions yet.</c></summary>
    public static string EvidenceTextFor(ItemEvidence evidence)
    {
        if (evidence.Sessions == 0 || evidence.LastWorked is not { } last)
        {
            return NoEvidenceText;
        }

        var noun = evidence.Sessions == 1 ? "session" : "sessions";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{evidence.Sessions} {noun} · {DurationText.Format(evidence.Minutes)} · last {last.ToString("ddd, MMM d", CultureInfo.InvariantCulture)}");
    }

    /// <summary>
    /// A linked task's own count: <c>2 of 3 sessions done</c> against its one-off sessions, or
    /// <c>4 sessions done</c> (<c>1 session done</c>) with no "of" when it has no count to be of.
    /// </summary>
    public static string LinkedTaskTextFor(int done, int? planned)
    {
        if (planned is { } of && of > 0)
        {
            return string.Create(
                CultureInfo.InvariantCulture, $"{done} of {of} {(of == 1 ? "session" : "sessions")} done");
        }

        return string.Create(
            CultureInfo.InvariantCulture, $"{done} {(done == 1 ? "session" : "sessions")} done");
    }

    // ---- commits ------------------------------------------------------------------------------

    /// <summary>
    /// Saves the title when it changed. A refused one is put back from the store; the notice says why.
    /// Returns false when the commit reported an error.
    /// </summary>
    public bool CommitTitle()
    {
        if (IsClosed || Title.Trim() == _item.Title)
        {
            return true;
        }

        var title = Title;
        return TryMutate(() => _sections.RenameItem(_item.Id, title), refresh: _announce);
    }

    /// <summary>The owner's status: the only way it ever changes. Linked tasks are never touched.</summary>
    internal void SetStatus(ItemStatus status)
    {
        if (IsClosed || status == _item.Status)
        {
            return;
        }

        TryMutate(() => _sections.SetItemStatus(_item.Id, status), refresh: _announce);
    }

    /// <summary>
    /// Saves the number when it changed; empty clears it. Text that isn't a number is refused
    /// ("Enter a number.") and put back. Returns false when the commit reported an error.
    /// </summary>
    public bool CommitNumber()
    {
        if (IsClosed)
        {
            return true;
        }

        var text = NumberText.Trim();
        double? number = null;
        var parsed = true;
        if (text.Length > 0)
        {
            parsed = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value);
            number = value;
        }

        if (parsed && number == _item.Number)
        {
            NumberText = NumberTextFor(_item.Number);
            return true;
        }

        return TryMutate(
            () =>
            {
                if (!parsed)
                {
                    throw new DomainException(NotANumberText);
                }

                _sections.SetItemNumber(_item.Id, number);
            },
            refresh: _announce);
    }

    /// <summary>Saves the spec text when it changed; empty clears it. Returns false when the commit reported an error.</summary>
    public bool CommitSpec()
    {
        var spec = SpecText.Trim();
        if (IsClosed || spec == (_item.Spec ?? string.Empty))
        {
            return true;
        }

        return TryMutate(() => _sections.SetItemSpec(_item.Id, spec), refresh: _announce);
    }

    /// <summary>
    /// Commits any pending title, number and spec edit, each as clicking away would (one reload
    /// and one announcement per change, none when nothing changed). Returns false when a commit
    /// reported an error, so the caller leaves the panel open for the person to see the field.
    /// </summary>
    public bool CommitPending()
    {
        // A save reloads the panel and puts the stored text back in every field, so what was typed
        // in the others is held and set again before each commit.
        var number = NumberText;
        var spec = SpecText;
        var titleSaved = CommitTitle();
        NumberText = number;
        SpecText = spec;
        var numberSaved = CommitNumber();
        SpecText = spec;
        var specSaved = CommitSpec();
        return titleSaved && numberSaved && specSaved;
    }

    /// <summary>A step's done flag: Done when unchecked, Planned when checked; the owner's own change.</summary>
    [RelayCommand]
    private void ToggleDone() => SetStatus(IsDone ? ItemStatus.Planned : ItemStatus.Done);

    [RelayCommand]
    private void Close() => _close();

    /// <summary>Attaches the chosen card, after the item's others: one reload and one announcement.</summary>
    internal void Attach(AttachedCardViewModel card)
    {
        if (!IsClosed)
        {
            TryMutate(() => _sections.AttachCard(_item.Id, card.Id), refresh: _announce);
        }
    }

    /// <summary>Detaches the card from this item; the card stays on the Board. One reload and one announcement.</summary>
    internal void Detach(AttachedCardViewModel card)
    {
        if (!IsClosed)
        {
            TryMutate(() => _sections.DetachCard(_item.Id, card.Id), refresh: _announce);
        }
    }

    /// <summary>The page has closed the panel.</summary>
    internal void MarkClosed() => IsClosed = true;

    /// <summary>
    /// Takes the stored item and its evidence afresh: the page's one refresh after a write.
    /// Returns false when the item is gone, and the page closes the panel.
    /// </summary>
    internal bool Reload(ProjectSection section)
    {
        if (_sections.GetItems(section.Id).FirstOrDefault(i => i.Id == _item.Id) is not { } item)
        {
            return false;
        }

        var snapshot = Snapshot.Read(_sections, item.Id);
        _item = item;
        _section = section;
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(IsSequence));
        OnPropertyChanged(nameof(ShowsStatus));
        OnPropertyChanged(nameof(ShowsNumber));
        OnPropertyChanged(nameof(IsDone));
        OnPropertyChanged(nameof(DoneName));
        OnPropertyChanged(nameof(NumberLabel));
        OnPropertyChanged(nameof(NumberFieldName));
        OnPropertyChanged(nameof(CloseName));
        Show(snapshot);
        return true;
    }

    private void Show(Snapshot snapshot)
    {
        var evidence = snapshot.Evidence;
        Title = _item.Title;
        NumberText = NumberTextFor(_item.Number);
        SpecText = _item.Spec ?? string.Empty;
        foreach (var option in StatusOptions)
        {
            option.IsSelected = option.Status == _item.Status;
        }

        EvidenceText = EvidenceTextFor(evidence);
        HasEvidence = evidence.Sessions > 0;

        var rows = evidence.LinkedTasks.Select(t => new LinkedTaskRowViewModel(t)).ToList();

        // One Reset per reload, not a Remove and an Add per row.
        LinkedTasks.Clear();
        foreach (var row in rows)
        {
            LinkedTasks.Add(row);
        }

        OnPropertyChanged(nameof(HasLinkedTasks));

        Attached.Clear();
        foreach (var card in snapshot.Attached)
        {
            Attached.Add(new AttachedCardViewModel(card, Detach));
        }

        AttachChoices.Clear();
        foreach (var card in snapshot.Attachable)
        {
            AttachChoices.Add(new AttachedCardViewModel(card, Attach));
        }

        OnPropertyChanged(nameof(HasAttached));
        OnPropertyChanged(nameof(CanAttach));
    }

    /// <summary>
    /// The editable field's text: the stored number in full ("R" round-trips), never the Tracker
    /// column's rounded "0.###", so a field that is committed untouched parses back to the stored
    /// value and writes nothing (final review I1).
    /// </summary>
    private static string NumberTextFor(double? number)
        => number is { } value ? value.ToString("R", CultureInfo.InvariantCulture) : string.Empty;

    private static SectionItem FindItem(SectionService sections, ProjectSectionId sectionId, SectionItemId id)
        => sections.GetItems(sectionId).FirstOrDefault(i => i.Id == id)
            ?? throw new DomainException("That item no longer exists.");
}

/// <summary>One segment of the panel's status control.</summary>
public sealed partial class ItemStatusOptionViewModel(ItemPanelViewModel owner, ItemStatus status) : ViewModelBase
{
    public ItemStatus Status { get; } = status;

    public string Label { get; } = TrackerRowViewModel.LabelFor(status);

    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }

    public string SelectName => $"Status: {Label}";

    [RelayCommand]
    private void Select() => owner.SetStatus(Status);
}

/// <summary>A task linked to the item, with its own sessions done (and planned, when it has a count).</summary>
public sealed class LinkedTaskRowViewModel(LinkedTaskEvidence task) : ViewModelBase
{
    public TaskId TaskId { get; } = task.TaskId;

    public string Title { get; } = task.Title;

    public bool IsCompleted { get; } = task.IsCompleted;

    public string SessionsText { get; } = ItemPanelViewModel.LinkedTaskTextFor(task.SessionsDone, task.SessionsPlanned);
}
