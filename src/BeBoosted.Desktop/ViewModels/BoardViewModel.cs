using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The project page's Board (Slice A): every card in the project, pinned ones first, filtered
/// by a File chip and by a search that runs a moment after the last key. It lives on the
/// project's <see cref="ProjectDetailViewModel"/>, which survives while a File is open, so
/// coming back from a card finds the same chip and query.
/// </summary>
public sealed partial class BoardViewModel : ViewModelBase
{
    public const string EmptyBoardText = "Nothing here yet. Add a document, link, note, or image.";

    private readonly ProjectsViewModel _owner;
    private readonly ProjectService _service;
    private readonly Application.Abstractions.IClock _clock;
    private readonly ProjectId _projectId;
    private readonly string _accentColor;
    private readonly Func<CancellationToken, Task> _searchDelay;

    /// <summary>The File the chips filter to, or null for All.</summary>
    private ProjectFileId? _fileId;

    /// <summary>The query the cards on screen answer: SearchText as it stood when the delay ran out.</summary>
    private string _appliedQuery = string.Empty;

    private CancellationTokenSource? _pendingSearch;

    /// <param name="searchDelay">
    /// The pause after the last key before the search runs. A later key cancels the token of the
    /// wait before it. Injected so tests release it by hand rather than sleep.
    /// </param>
    public BoardViewModel(
        ProjectsViewModel owner,
        ProjectService service,
        Application.Abstractions.IClock clock,
        ProjectId projectId,
        string accentColor,
        Func<CancellationToken, Task> searchDelay)
    {
        _owner = owner;
        _service = service;
        _clock = clock;
        _projectId = projectId;
        _accentColor = accentColor;
        _searchDelay = searchDelay;
    }

    /// <summary><c>All</c>, then one chip per File.</summary>
    public ObservableCollection<BoardChipViewModel> Chips { get; } = [];

    /// <summary>Pinned cards in pin order. Always empty while a search is active.</summary>
    public ObservableCollection<BoardCardViewModel> Pinned { get; } = [];

    /// <summary>Every other card, most recently added first; every match while searching.</summary>
    public ObservableCollection<BoardCardViewModel> Cards { get; } = [];

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    public bool IsSearching => _appliedQuery.Length > 0;

    public bool HasPinned => Pinned.Count > 0;

    public bool IsEmpty => Pinned.Count == 0 && Cards.Count == 0;

    /// <summary><c>{n} CARDS MATCH</c>, or <c>1 CARD MATCHES</c>, while searching.</summary>
    public string ResultText => Cards.Count == 1
        ? "1 CARD MATCHES"
        : string.Create(CultureInfo.InvariantCulture, $"{Cards.Count} CARDS MATCH");

    public string EmptyText => IsSearching ? $"No cards match \"{_appliedQuery}\"." : EmptyBoardText;

    public bool HasSearchText => SearchText.Length > 0;

    /// <summary>
    /// Rebuilds the chips and the cards from the store, keeping the chip and query in place. A
    /// chip whose File has gone falls back to All. Called by the page's own refresh.
    /// </summary>
    public void Refresh(IReadOnlyList<ProjectFile> files)
    {
        if (_fileId is { } selected && files.All(f => f.Id != selected))
        {
            _fileId = null;
        }

        Chips.Clear();
        Chips.Add(new BoardChipViewModel(this, null, "All", null, _accentColor) { IsSelected = _fileId is null });
        foreach (var file in files)
        {
            Chips.Add(new BoardChipViewModel(this, file.Id, file.Title, file.LinkKind, _accentColor)
            {
                IsSelected = _fileId == file.Id,
            });
        }

        Reload();
    }

    internal void SelectChip(BoardChipViewModel chip)
    {
        _fileId = chip.FileId;
        foreach (var each in Chips)
        {
            each.IsSelected = ReferenceEquals(each, chip);
        }

        Reload();
    }

    internal void OpenFile(ProjectFileId fileId) => _owner.OpenFile(fileId);

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = string.Empty;
        ApplyNow();
    }

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchText));
        _ = SearchAfterDelayAsync();
    }

    private async Task SearchAfterDelayAsync()
    {
        _pendingSearch?.Cancel();
        var pending = new CancellationTokenSource();
        _pendingSearch = pending;
        try
        {
            await _searchDelay(pending.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!pending.IsCancellationRequested)
        {
            ApplyNow();
        }
    }

    private void ApplyNow()
    {
        _pendingSearch?.Cancel();
        _pendingSearch = null;
        _appliedQuery = SearchText.Trim();
        Reload();
    }

    private void Reload()
    {
        var board = _service.GetBoard(_projectId, _fileId, _appliedQuery);
        Pinned.Clear();
        foreach (var card in board.Pinned)
        {
            Pinned.Add(ToViewModel(card));
        }

        Cards.Clear();
        foreach (var card in board.Cards)
        {
            Cards.Add(ToViewModel(card));
        }

        OnPropertyChanged(nameof(IsSearching));
        OnPropertyChanged(nameof(HasPinned));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ResultText));
        OnPropertyChanged(nameof(EmptyText));
    }

    /// <summary>
    /// Documents and images look up their row for what the board query leaves out: the
    /// original file name, the stored bytes' absolute path and the modified time a thumbnail
    /// is cached under. Notes and links need nothing more.
    /// </summary>
    private BoardCardViewModel ToViewModel(BoardCard card)
    {
        var resource = card.StoredPath is not null ? _owner.FindResource(card.Id) : null;
        var imagePath = card.Kind == ResourceKind.Image && resource is not null ? SafeResolve(resource) : null;
        return new BoardCardViewModel(
            card, resource?.OriginalFileName, imagePath, resource?.ModifiedAt ?? card.AddedAt, _clock.Today,
            open => _owner.OpenResource(open.FileId, open.Id));
    }

    /// <summary>A tampered stored path resolves to no thumbnail rather than breaking the Board.</summary>
    private string? SafeResolve(Resource resource)
    {
        try
        {
            return _service.ResolveStoredPath(resource);
        }
        catch (DomainException)
        {
            return null;
        }
    }
}

/// <summary>One File chip on the Board's toolbar, or <c>All</c> when <see cref="FileId"/> is null.</summary>
public sealed partial class BoardChipViewModel(
    BoardViewModel board, ProjectFileId? fileId, string title, LinkedSourceKind? linkKind, string accentColor)
    : ViewModelBase
{
    public ProjectFileId? FileId { get; } = fileId;

    public string Title { get; } = title;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>A File's chip carries the project's accent dot; All does not.</summary>
    public bool IsFile => FileId is not null;

    /// <summary>Lazy: brushes are composition resources and must be created on the UI thread.</summary>
    public IBrush AccentBrush => ProjectsViewModel.BrushFor(accentColor);

    public bool IsLinked => linkKind is not null;

    /// <summary>DRIVE or FOLDER on a linked File's chip; empty otherwise.</summary>
    public string LinkBadge => LinkedFileText.Badge(linkKind);

    public string LinkBadgeName => LinkedFileText.BadgeName(linkKind);

    public string SelectName => FileId is null ? "Show all cards" : $"Show cards in {Title}";

    [RelayCommand]
    private void Select() => board.SelectChip(this);

    [RelayCommand]
    private void OpenFile()
    {
        if (FileId is { } id)
        {
            board.OpenFile(id);
        }
    }
}
