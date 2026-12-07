using System.Collections.ObjectModel;
using System.Globalization;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// An open task linked to a Sequence step, as the step's linked-task line shows it: the task's
/// title and, when it has one, its next upcoming session (<c>THU 3:00 – 4:30 PM</c>).
/// </summary>
public sealed record SequenceStepLink(SectionItemId ItemId, TaskId TaskId, string Title, string? SessionText);

/// <summary>
/// A Sequence section in the project page's center (spec "Sections", Sequence view; frame D1):
/// its steps in order, each numbered in mono, with the Daily list's round checkbox, the title,
/// its attached cards as chips at the row's end, and the spec text and linked-task line that
/// expand under it. An inline row adds a step and
/// steps drag to reorder. A step's check is its Done status, set only by the owner. Every write
/// goes through the guard and announces once; the page's refresh comes back through <see cref="Reload"/>.
/// </summary>
public sealed partial class SequenceSectionViewModel : GuardedViewModelBase
{
    private readonly SectionService _sections;
    private readonly Action _announce;
    private readonly Action<TaskId> _editTask;
    private readonly Action<ConfirmationPrompt, Action> _ask;
    private readonly HashSet<SectionItemId> _expanded = [];
    private IReadOnlyList<SequenceStepLink> _links;

    internal SequenceSectionViewModel(
        ProjectSection section,
        IReadOnlyList<SequenceStepLink> links,
        SectionService sections,
        INoticeSink notices,
        Action announce,
        Action<TaskId> editTask,
        Action<ConfirmationPrompt, Action> ask)
        : base(notices)
    {
        _sections = sections;
        _announce = announce;
        _editTask = editTask;
        _ask = ask;
        _links = links;
        Section = section;
        TryRead(Load, TrackerSectionViewModel.ReadFailedText);
    }

    /// <summary>Raised when the owner clicks a step's title: the item panel opens on it.</summary>
    public event Action<SectionItemId>? StepSelected;

    public ProjectSection Section { get; private set; }

    public ProjectSectionId SectionId => Section.Id;

    public string Title => Section.Title;

    /// <summary>The mono kind label under the title.</summary>
    public string KindLabel => "SEQUENCE";

    /// <summary>The steps in the section's order.</summary>
    public ObservableCollection<SequenceStepViewModel> Steps { get; } = [];

    /// <summary>The inline Add step row's text.</summary>
    [ObservableProperty]
    public partial string NewStepTitle { get; set; } = string.Empty;

    /// <summary>The step whose panel is open; its row is marked with the lime edge.</summary>
    internal SectionItemId? SelectedItemId
    {
        get;
        set
        {
            field = value;
            foreach (var step in Steps)
            {
                step.IsSelected = step.Id == value;
            }
        }
    }

    /// <summary>Takes the stored section, its steps and their linked tasks afresh: the page's one refresh after a write.</summary>
    internal void Reload(ProjectSection section, IReadOnlyList<SequenceStepLink> links)
    {
        Section = section;
        _links = links;
        OnPropertyChanged(nameof(Title));
        Load();
    }

    /// <summary>Reads the steps and their attached cards first, so a failed read leaves the rows as they were.</summary>
    private void Load()
    {
        var items = _sections.GetItems(Section.Id);
        var attached = items.ToDictionary(item => item.Id, item => _sections.GetAttachedCards(item.Id));
        var steps = items
            .Select((item, index) => new SequenceStepViewModel(
                this, item, index, [.. _links.Where(link => link.ItemId == item.Id)], attached[item.Id])
            {
                IsSelected = item.Id == SelectedItemId,
            })
            .ToList();

        // A step that has gone takes its expansion with it.
        _expanded.IntersectWith(items.Select(item => item.Id));

        // One Reset per reload, not a Remove and an Add per step.
        Steps.Clear();
        foreach (var step in steps)
        {
            Steps.Add(step);
        }
    }

    /// <summary>Adds the typed step at the end, unchecked. A refused title keeps the text; the notice says why.</summary>
    public bool TryAddStep()
    {
        if (!TryMutate(() => _sections.CreateItem(Section.Id, NewStepTitle), refresh: _announce))
        {
            return false;
        }

        NewStepTitle = string.Empty;
        return true;
    }

    /// <summary>The owner's click on a step's checkbox: Done when unchecked, Planned when checked.</summary>
    internal void ToggleDone(SequenceStepViewModel step)
        => TryMutate(
            () => _sections.SetItemStatus(step.Id, step.IsDone ? ItemStatus.Planned : ItemStatus.Done),
            refresh: _announce);

    /// <summary>Whether dropping <paramref name="moved"/> on <paramref name="target"/> would move it.</summary>
    public bool CanMoveStep(SequenceStepViewModel moved, SequenceStepViewModel target) => moved.Id != target.Id;

    /// <summary>
    /// Moves a step to the place of the step it was dropped on, as a Tracker's item moves: upward it
    /// goes before that step, downward after it. Dropping a step on itself writes nothing.
    /// </summary>
    public bool MoveStep(SequenceStepViewModel moved, SequenceStepViewModel target)
    {
        if (!CanMoveStep(moved, target))
        {
            return false;
        }

        return TryMutate(
            () =>
            {
                var index = _sections.GetItems(Section.Id).ToList().FindIndex(item => item.Id == target.Id);
                if (index < 0)
                {
                    throw new DomainException("That item no longer exists.");
                }

                _sections.MoveItem(moved.Id, index);
            },
            refresh: _announce);
    }

    /// <summary>The row menu's Delete: asks as a Tracker's item does; the steps after it close the gap.</summary>
    internal void RequestDelete(SequenceStepViewModel step)
    {
        var id = step.Id;
        _ask(
            TrackerSectionViewModel.DeleteItemPrompt(step.Title),
            () => TryMutate(() => _sections.DeleteItem(id), refresh: _announce));
    }

    public SequenceStepViewModel? FindStep(SectionItemId id) => Steps.FirstOrDefault(step => step.Id == id);

    internal bool IsExpanded(SectionItemId id) => _expanded.Contains(id);

    internal void SetExpanded(SectionItemId id, bool expanded)
    {
        if (expanded)
        {
            _expanded.Add(id);
        }
        else
        {
            _expanded.Remove(id);
        }
    }

    internal void Select(SequenceStepViewModel step) => StepSelected?.Invoke(step.Id);

    internal void EditTask(TaskId id) => _editTask(id);
}

/// <summary>One step of a Sequence, as its row shows it.</summary>
public sealed partial class SequenceStepViewModel : ViewModelBase
{
    private readonly SequenceSectionViewModel _owner;

    internal SequenceStepViewModel(
        SequenceSectionViewModel owner, SectionItem item, int index, IReadOnlyList<SequenceStepLink> links,
        IReadOnlyList<AttachedCard> attached)
    {
        _owner = owner;
        Item = item;
        NumberText = NumberFor(index);
        LinkedTasks = [.. links.Select(link => new SequenceLinkedTaskViewModel(owner, link))];
        Attached = [.. attached.Select(card => new AttachedCardViewModel(card))];
        IsExpanded = CanExpand && owner.IsExpanded(item.Id);
    }

    public SectionItem Item { get; }

    public SectionItemId Id => Item.Id;

    public string Title => Item.Title;

    /// <summary>The step's place in mono, two digits at least: <c>01</c>, <c>02</c>.</summary>
    public string NumberText { get; }

    /// <summary>A step is checked when its status is Done.</summary>
    public bool IsDone => Item.Status == ItemStatus.Done;

    public string Spec => Item.Spec ?? string.Empty;

    public bool HasSpec => Item.Spec is not null;

    /// <summary>The open tasks linked to this step, each with its next session.</summary>
    public IReadOnlyList<SequenceLinkedTaskViewModel> LinkedTasks { get; }

    public bool HasLinkedTasks => LinkedTasks.Count > 0;

    /// <summary>The cards attached to the step, as chips at the row's end: kind label and title (frame D1).</summary>
    public IReadOnlyList<AttachedCardViewModel> Attached { get; }

    public bool HasAttached => Attached.Count > 0;

    /// <summary>Only a step with spec text or a linked task has anything to show under it.</summary>
    public bool CanExpand => HasSpec || HasLinkedTasks;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExpandName))]
    public partial bool IsExpanded { get; private set; }

    /// <summary>Whether this step's panel is open: the row shows the lime edge.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }

    /// <summary>The checkbox's accessible name and tooltip: what a click would do.</summary>
    public string CheckName => CheckNameFor(Title, IsDone);

    public string ExpandName => IsExpanded ? $"Hide details of {Title}" : $"Show details of {Title}";

    public string OpenName => $"Open {Title}";

    /// <summary><c>Check off {step}</c> while unchecked; <c>Uncheck {step}</c> once checked.</summary>
    public static string CheckNameFor(string title, bool done) => done ? $"Uncheck {title}" : $"Check off {title}";

    public static string NumberFor(int index) => (index + 1).ToString("00", CultureInfo.InvariantCulture);

    [RelayCommand]
    private void ToggleDone() => _owner.ToggleDone(this);

    [RelayCommand]
    private void ToggleExpanded()
    {
        if (!CanExpand)
        {
            return;
        }

        IsExpanded = !IsExpanded;
        _owner.SetExpanded(Id, IsExpanded);
    }

    [RelayCommand]
    private void Open() => _owner.Select(this);

    [RelayCommand]
    private void RequestDelete() => _owner.RequestDelete(this);
}

/// <summary>One open task on a step's linked-task line; its title opens the task editor.</summary>
public sealed partial class SequenceLinkedTaskViewModel(SequenceSectionViewModel owner, SequenceStepLink link) : ViewModelBase
{
    public TaskId TaskId => link.TaskId;

    public string Title => link.Title;

    /// <summary>The next upcoming session in mono capitals, or empty when there is none.</summary>
    public string SessionText => link.SessionText ?? string.Empty;

    public bool HasSession => link.SessionText is not null;

    public string EditName => $"Edit task {Title}";

    [RelayCommand]
    private void Edit() => owner.EditTask(TaskId);
}
