using System.Collections.ObjectModel;
using System.Globalization;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects.Sections;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>Which statuses the Tracker's chips show. Dropped items are never a chip; they hide behind Show dropped.</summary>
public enum TrackerFilter
{
    All,
    Planned,
    InProgress,
    Done,
}

/// <summary>
/// A Tracker section in the project page's center (spec "Sections", Tracker view; frame C1, no
/// rings): its items with a status glyph, the title, the one number under the section's label,
/// when the item was last worked and its attached-card count. Status chips filter the list,
/// Dropped items hide behind Show dropped, an inline row adds an item, and items drag to reorder.
/// An item's status changes only when the owner clicks its glyph. Every write goes through the
/// guard and announces once; the page's refresh comes back through <see cref="Reload"/>.
/// </summary>
public sealed partial class TrackerSectionViewModel : GuardedViewModelBase
{
    /// <summary>What the notice bar says when a section's items could not be read.</summary>
    public const string ReadFailedText = "Couldn't read that section.";

    private readonly SectionService _sections;
    private readonly IClock _clock;
    private readonly Action _announce;
    private readonly Action<ConfirmationPrompt, Action> _ask;
    private IReadOnlyList<SectionItem> _items = [];
    private IReadOnlyDictionary<SectionItemId, DateOnly> _lastWorked = new Dictionary<SectionItemId, DateOnly>();
    private IReadOnlyDictionary<SectionItemId, int> _cards = new Dictionary<SectionItemId, int>();

    internal TrackerSectionViewModel(
        ProjectSection section,
        SectionService sections,
        IClock clock,
        INoticeSink notices,
        Action announce,
        Action<ConfirmationPrompt, Action> ask)
        : base(notices)
    {
        _sections = sections;
        _clock = clock;
        _announce = announce;
        _ask = ask;
        Section = section;
        Chips =
        [
            new TrackerFilterChipViewModel(this, TrackerFilter.All, "All"),
            new TrackerFilterChipViewModel(this, TrackerFilter.Planned, "Planned"),
            new TrackerFilterChipViewModel(this, TrackerFilter.InProgress, "In progress"),
            new TrackerFilterChipViewModel(this, TrackerFilter.Done, "Done"),
        ];
        TryRead(Load, ReadFailedText);
    }

    /// <summary>Raised when the owner clicks an item's name: the item panel (C4) opens on it.</summary>
    public event Action<SectionItemId>? ItemSelected;

    public ProjectSection Section { get; private set; }

    public ProjectSectionId SectionId => Section.Id;

    public string Title => Section.Title;

    /// <summary>The mono kind label beside the title.</summary>
    public string KindLabel => "TRACKER";

    /// <summary>The number column's heading: the section's label in mono capitals ("HP"), or nothing.</summary>
    public string NumberHeader => HeaderFor(Section.NumberLabel);

    /// <summary>A number label in mono capitals ("HP"), capitalised the same way in every culture.</summary>
    internal static string HeaderFor(string? numberLabel) => numberLabel?.ToUpperInvariant() ?? string.Empty;

    /// <summary>The item whose panel is open; its row is marked with the lime edge.</summary>
    internal SectionItemId? SelectedItemId
    {
        get;
        set
        {
            field = value;
            foreach (var row in Rows)
            {
                row.IsSelected = row.Id == value;
            }
        }
    }

    public IReadOnlyList<TrackerFilterChipViewModel> Chips { get; }

    [ObservableProperty]
    public partial TrackerFilter Filter { get; set; }

    [ObservableProperty]
    public partial bool ShowDropped { get; set; }

    /// <summary>The items the chips and Show dropped let through, in the section's order.</summary>
    public ObservableCollection<TrackerRowViewModel> Rows { get; } = [];

    /// <summary>The inline Add item row's text.</summary>
    [ObservableProperty]
    public partial string NewItemTitle { get; set; } = string.Empty;

    partial void OnFilterChanged(TrackerFilter value) => ApplyFilter();

    partial void OnShowDroppedChanged(bool value) => ApplyFilter();

    [RelayCommand]
    private void ToggleDropped() => ShowDropped = !ShowDropped;

    /// <summary>Takes the stored section and its items afresh; the page's one refresh after a write.</summary>
    internal void Reload(ProjectSection section)
    {
        Section = section;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(NumberHeader));
        Load();
    }

    /// <summary>
    /// Reads the items, their last-worked dates and their attached-card counts first, so a failed
    /// read leaves the rows as they were.
    /// </summary>
    private void Load()
    {
        var items = _sections.GetItems(Section.Id);
        var lastWorked = _sections.GetLastWorked(Section.Id);
        var cards = _sections.GetAttachedCounts(Section.Id);
        _items = items;
        _lastWorked = lastWorked;
        _cards = cards;
        ApplyFilter();
    }

    /// <summary>Rebuilds the rows from what was last read: no read, no write.</summary>
    private void ApplyFilter()
    {
        foreach (var chip in Chips)
        {
            chip.IsSelected = chip.Filter == Filter;
        }

        var today = _clock.Today;
        var rows = _items
            .Where(Shows)
            .Select(item => new TrackerRowViewModel(
                this, item, _lastWorked.TryGetValue(item.Id, out var date) ? date : null, today,
                _cards.GetValueOrDefault(item.Id))
            {
                IsSelected = item.Id == SelectedItemId,
            })
            .ToList();

        // One Reset per rebuild, not a Remove and an Add per row.
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(row);
        }
    }

    private bool Shows(SectionItem item) => item.Status switch
    {
        ItemStatus.Dropped => ShowDropped,
        _ => Filter switch
        {
            TrackerFilter.Planned => item.Status == ItemStatus.Planned,
            TrackerFilter.InProgress => item.Status == ItemStatus.InProgress,
            TrackerFilter.Done => item.Status == ItemStatus.Done,
            _ => true,
        },
    };

    /// <summary>Adds the typed item at the end, Planned. A refused title keeps the text; the notice says why.</summary>
    public bool TryAddItem()
    {
        if (!TryMutate(() => _sections.CreateItem(Section.Id, NewItemTitle), refresh: _announce))
        {
            return false;
        }

        NewItemTitle = string.Empty;
        return true;
    }

    /// <summary>The status a click on the glyph moves to: Planned, In progress, Done, then Planned again.</summary>
    public static ItemStatus NextStatus(ItemStatus status) => status switch
    {
        ItemStatus.Planned => ItemStatus.InProgress,
        ItemStatus.InProgress => ItemStatus.Done,
        ItemStatus.Done => ItemStatus.Planned,
        _ => status,
    };

    /// <summary>
    /// The owner's click on an item's glyph: the next status, written, and the page reloads once.
    /// A Dropped item's glyph does nothing; its status is set from the item panel.
    /// </summary>
    internal void CycleStatus(TrackerRowViewModel row)
    {
        if (!row.CanCycle)
        {
            return;
        }

        TryMutate(() => _sections.SetItemStatus(row.Id, NextStatus(row.Status)), refresh: _announce);
    }

    /// <summary>Whether dropping <paramref name="moved"/> on <paramref name="target"/> would move it.</summary>
    public bool CanMoveItem(TrackerRowViewModel moved, TrackerRowViewModel target) => moved.Id != target.Id;

    /// <summary>
    /// Moves an item to the place of the row it was dropped on, in the section's full order (rows
    /// hidden by a chip keep their places): upward it goes before that row, downward after it.
    /// Dropping a row on itself writes nothing.
    /// </summary>
    public bool MoveItem(TrackerRowViewModel moved, TrackerRowViewModel target)
    {
        if (!CanMoveItem(moved, target))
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

    /// <summary>The confirmation card's button for deleting an item or a step.</summary>
    public const string DeleteItemConfirmLabel = "Delete";

    /// <summary>The spec Copy table's "Delete an item or a step" sentence.</summary>
    public static string DeleteItemText(string title)
        => $"Delete '{title}'? Tasks linked to it stay, unlinked. Attached cards stay on the Board.";

    /// <summary>The page's confirmation card for deleting an item or a step, <c>Delete</c> beside <c>Keep</c>.</summary>
    internal static ConfirmationPrompt DeleteItemPrompt(string title)
        => new(DeleteItemText(title), DeleteItemConfirmLabel, IsTaskDeletion: false);

    /// <summary>
    /// The row menu's Delete: asks on the page's confirmation card, and confirming deletes the
    /// item. The database unlinks its tasks and takes its attachment rows; the cards stay on the
    /// Board. One reload and one announcement; Keep writes nothing.
    /// </summary>
    internal void RequestDelete(TrackerRowViewModel row)
    {
        var id = row.Id;
        _ask(DeleteItemPrompt(row.Title), () => TryMutate(() => _sections.DeleteItem(id), refresh: _announce));
    }

    public TrackerRowViewModel? FindRow(SectionItemId id) => Rows.FirstOrDefault(row => row.Id == id);

    internal void Select(TrackerRowViewModel row) => ItemSelected?.Invoke(row.Id);
}

/// <summary>One status chip above the Tracker's list.</summary>
public sealed partial class TrackerFilterChipViewModel(
    TrackerSectionViewModel owner, TrackerFilter filter, string label) : ViewModelBase
{
    public TrackerFilter Filter { get; } = filter;

    public string Label { get; } = label;

    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }

    public string SelectName => $"Show {Label}";

    [RelayCommand]
    private void Select() => owner.Filter = Filter;
}

/// <summary>One item of a Tracker, as its row shows it.</summary>
public sealed partial class TrackerRowViewModel(
    TrackerSectionViewModel owner, SectionItem item, DateOnly? lastWorked, DateOnly today, int cards) : ViewModelBase
{
    public SectionItem Item { get; } = item;

    public SectionItemId Id => Item.Id;

    public string Title => Item.Title;

    public ItemStatus Status => Item.Status;

    public bool IsPlanned => Item.Status == ItemStatus.Planned;

    public bool IsInProgress => Item.Status == ItemStatus.InProgress;

    public bool IsDone => Item.Status == ItemStatus.Done;

    public bool IsDropped => Item.Status == ItemStatus.Dropped;

    /// <summary>The glyph cycles Planned, In progress and Done; a Dropped item is set back from its panel.</summary>
    public bool CanCycle => !IsDropped;

    public string StatusLabel => LabelFor(Item.Status);

    /// <summary>The glyph's accessible name and tooltip: what the item is now.</summary>
    public string GlyphName => $"{Title}: {StatusLabel}";

    /// <summary>The number in mono, without trailing zeros; empty when the item has none.</summary>
    public string NumberText
        => Item.Number is { } number ? number.ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;

    public bool HasLastWorked => lastWorked is not null;

    /// <summary>The latest Done session of a linked task, as the project header writes dates; NOT YET without one.</summary>
    public string LastWorkedText
        => lastWorked is { } date ? ProjectsViewModel.FormatTargetDate(date, today) : "NOT YET";

    /// <summary>How many Board cards are attached to the item, in mono; <c>0</c> with none.</summary>
    public string CardsText => cards.ToString(CultureInfo.InvariantCulture);

    public string OpenName => $"Open {Title}";

    /// <summary>Whether this item's panel is open: the row shows the lime edge.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }

    public static string LabelFor(ItemStatus status) => status switch
    {
        ItemStatus.Planned => "Planned",
        ItemStatus.InProgress => "In progress",
        ItemStatus.Done => "Done",
        _ => "Dropped",
    };

    [RelayCommand]
    private void CycleStatus() => owner.CycleStatus(this);

    [RelayCommand]
    private void Open() => owner.Select(this);

    [RelayCommand]
    private void RequestDelete() => owner.RequestDelete(this);
}
