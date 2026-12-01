using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Platform;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Serilog;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>Where the Add flyout stands: the actions, one of the two small forms, or New File.</summary>
public enum BoardAddStep
{
    Actions,
    Link,
    Note,
    NewFile,
}

/// <summary>
/// The project page's Board (Slice A): every card in the project, pinned ones first, filtered
/// by a File chip and by a search that runs a moment after the last key. It lives on the
/// project's <see cref="ProjectDetailViewModel"/>, which survives while a File is open, so
/// coming back from a card finds the same chip and query. Cards and chips carry their context
/// menus, and Add asks which File when <c>All</c> is selected.
/// </summary>
/// <remarks>
/// Every mutation here goes through the guard and announces through the projects' one
/// central chain, which comes back through the page's refresh: one reload, one announcement.
/// </remarks>
public sealed partial class BoardViewModel : GuardedViewModelBase
{
    public const string EmptyBoardText = "Nothing here yet. Add a document, link, note, or image.";

    /// <summary>What a failed delayed search says. The cards from before it stay on screen.</summary>
    public const string SearchFailedText = "That search didn't run. The cards shown are from before it.";

    private readonly ProjectsViewModel _owner;
    private readonly ProjectDetailViewModel _page;
    private readonly ProjectService _service;
    private readonly Application.Abstractions.IClock _clock;
    private readonly ProjectId _projectId;
    private readonly string _accentColor;
    private readonly Func<CancellationToken, Task> _searchDelay;

    /// <summary>The project's Files as the last refresh read them.</summary>
    private IReadOnlyList<ProjectFile> _files = [];

    /// <summary>The File the chips filter to, or null for All.</summary>
    private ProjectFileId? _fileId;

    /// <summary>The File chosen in the Add flyout's question while All is selected.</summary>
    private ProjectFileId? _chosenFileId;

    /// <summary>The query the cards on screen answer: SearchText as it stood when the delay ran out.</summary>
    private string _appliedQuery = string.Empty;

    private CancellationTokenSource? _pendingSearch;

    /// <param name="searchDelay">
    /// The pause after the last key before the search runs. A later key cancels the token of the
    /// wait before it. Injected so tests release it by hand rather than sleep.
    /// </param>
    public BoardViewModel(
        ProjectsViewModel owner,
        ProjectDetailViewModel page,
        ProjectService service,
        Application.Abstractions.IClock clock,
        ProjectId projectId,
        string accentColor,
        Func<CancellationToken, Task> searchDelay,
        INoticeSink notices)
        : base(notices)
    {
        _owner = owner;
        _page = page;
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
        _files = files;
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
        RaiseAddState();
    }

    internal void SelectChip(BoardChipViewModel chip)
    {
        _fileId = chip.FileId;
        foreach (var each in Chips)
        {
            each.IsSelected = ReferenceEquals(each, chip);
        }

        Reload();
        RaiseAddState();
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

    /// <summary>
    /// Runs the search now. A failed one is reported in the notice bar and changes nothing:
    /// the last good cards stay, still answering the query they were found for.
    /// </summary>
    private void ApplyNow()
    {
        _pendingSearch?.Cancel();
        _pendingSearch = null;
        var previous = _appliedQuery;
        _appliedQuery = SearchText.Trim();
        if (!TryRead(Reload, SearchFailedText))
        {
            _appliedQuery = previous;
        }
    }

    /// <summary>Reads the board first and only then replaces the cards, so a failed read leaves them as they were.</summary>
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

    /// <summary>The board query carries everything a card shows; only an image's path is resolved here.</summary>
    private BoardCardViewModel ToViewModel(BoardCard card)
    {
        var imagePath = card.Kind == ResourceKind.Image && card.StoredPath is { } stored ? SafeResolve(stored) : null;
        return new BoardCardViewModel(this, card, imagePath, _clock.Today);
    }

    /// <summary>A tampered stored path resolves to no thumbnail rather than breaking the Board.</summary>
    private string? SafeResolve(string storedPath)
    {
        try
        {
            return _service.ResolveStoredFile(storedPath);
        }
        catch (DomainException)
        {
            return null;
        }
    }

    /// <summary>The one announcement every success here makes; the page's refresh comes back through it.</summary>
    private void Announce() => _owner.NotifyTasksMutated();

    // ---- cards ----------------------------------------------------------------------------

    internal void OpenCard(BoardCardViewModel card) => _owner.OpenResource(card.FileId, card.Id);

    internal bool TogglePin(BoardCardViewModel card)
        => TryMutate(
            () =>
            {
                if (card.IsPinned)
                {
                    _service.UnpinResource(card.Id);
                }
                else
                {
                    _service.PinResource(card.Id);
                }
            },
            refresh: Announce);

    internal bool RenameCard(BoardCardViewModel card, string title)
        => TryMutate(() => _service.RenameCard(card.Id, title), refresh: Announce);

    /// <summary>Move to…'s targets: the other groups of the card's File, and the File itself when the card is in a group.</summary>
    internal IReadOnlyList<BoardMoveTargetViewModel> MoveTargetsFor(BoardCardViewModel card)
    {
        IReadOnlyList<ResourceGroup> groups = [];
        if (!TryRead(() => groups = _service.GetGroups(card.FileId), "That File's groups couldn't be read."))
        {
            return [];
        }

        var targets = groups
            .Where(group => group.Id != card.Card.GroupId)
            .Select(group => new BoardMoveTargetViewModel(this, card, group.Id, group.Title))
            .ToList();
        if (card.Card.GroupId is not null)
        {
            targets.Add(new BoardMoveTargetViewModel(this, card, null, "loose in this File"));
        }

        return targets;
    }

    internal bool MoveCard(BoardCardViewModel card, ResourceGroupId? groupId)
        => TryMutate(() => _service.MoveResourceToGroup(card.Id, groupId), refresh: Announce);

    /// <summary>
    /// Opens a linked card where it lives: a Drive item in the browser, a folder item on this
    /// computer. A folder item whose type is never opened is shown in its folder instead, as
    /// the File surface offers it. What went wrong is said in the notice bar, in BeBoosted's
    /// words, never the platform's.
    /// </summary>
    internal void OpenSource(BoardCardViewModel card)
    {
        if (_owner.FindResource(card.Id) is not { } resource)
        {
            _notices.Report("That resource no longer exists.");
            return;
        }

        var result = _owner.OpenSource(resource);
        switch (result.Outcome)
        {
            case OpenOutcome.Missing:
                _notices.Report($"'{card.Title}' isn't where it was. Sync the File to see where it went.");
                break;
            case OpenOutcome.CouldNotOpen or OpenOutcome.NothingToOpen:
                _notices.Report($"Couldn't open '{card.Title}'.");
                break;
            case OpenOutcome.CouldNotReveal:
                _notices.Report($"Couldn't show '{card.Title}' in its folder.");
                break;
        }
    }

    /// <summary>Remove asks first, in the File surface's words, on the page's confirmation card.</summary>
    internal void RequestRemove(BoardCardViewModel card)
    {
        if (card.IsLinked)
        {
            return;
        }

        var message = card.Card.StoredPath is null
            ? $"Remove '{card.Title}' from this File?"
            : $"Remove '{card.Title}' from this File? Its stored document is deleted too.";
        _page.Ask(
            new ConfirmationPrompt(message, "Remove", IsTaskDeletion: false),
            () => TryMutate(() => _service.DeleteResource(card.Id), refresh: Announce));
    }

    // ---- chips ----------------------------------------------------------------------------

    internal bool RenameFile(BoardChipViewModel chip, string title)
        => chip.FileId is { } id
            && TryMutate(() => _service.RenameFile(id, title), refresh: Announce);

    /// <summary>Delete asks first, counting what goes, exactly as the File surface does.</summary>
    internal void RequestDeleteFile(BoardChipViewModel chip)
    {
        if (chip.FileId is not { } id)
        {
            return;
        }

        var count = 0;
        if (!TryRead(() => count = _service.CountResources(id), "That File couldn't be read."))
        {
            return;
        }

        _page.Ask(
            FileDetailViewModel.DeletePrompt(chip.Title, count, chip.LinkKind),
            () => TryMutate(() => _service.DeleteFile(id), refresh: Announce));
    }

    // ---- Add ------------------------------------------------------------------------------

    /// <summary>The selected chip's File, or null for All.</summary>
    private ProjectFile? SelectedFile => _fileId is { } id ? _files.FirstOrDefault(f => f.Id == id) : null;

    /// <summary>Add is disabled while a linked File's chip is selected: its contents come from its source.</summary>
    public bool IsAddEnabled => SelectedFile is not { IsLinked: true };

    /// <summary>With All selected, Add first asks which File.</summary>
    public bool AsksWhichFile => _fileId is null;

    /// <summary>Every File, ordinary ones choosable, linked ones disabled with their sentence.</summary>
    public ObservableCollection<BoardAddTargetViewModel> AddTargets { get; } = [];

    /// <summary>Where an add goes: the selected chip's File, or the File chosen in the question.</summary>
    public ProjectFileId? AddFileId => SelectedFile switch
    {
        { IsLinked: true } => null,
        { } file => file.Id,
        null => _chosenFileId,
    };

    public bool CanAddToFile => AddFileId is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAtActions), nameof(IsAddingLink), nameof(IsAddingNote), nameof(IsCreatingFile))]
    public partial BoardAddStep AddStep { get; private set; }

    public bool IsAtActions => AddStep == BoardAddStep.Actions;

    public bool IsAddingLink => AddStep == BoardAddStep.Link;

    public bool IsAddingNote => AddStep == BoardAddStep.Note;

    public bool IsCreatingFile => AddStep == BoardAddStep.NewFile;

    [ObservableProperty]
    public partial string NewLinkUrl { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewLinkTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewNoteTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NewNoteContent { get; set; } = string.Empty;

    /// <summary>
    /// The flyout opens on its actions with the question answered by the last File added to
    /// in this project this session, or else the first ordinary File. A linked File is never
    /// chosen.
    /// </summary>
    public void BeginAdd()
    {
        AddStep = BoardAddStep.Actions;
        var remembered = _owner.LastAddFile(_projectId);
        var ordinary = _files.Where(f => !f.IsLinked).ToList();
        _chosenFileId = ordinary.FirstOrDefault(f => f.Id == remembered)?.Id ?? ordinary.FirstOrDefault()?.Id;

        AddTargets.Clear();
        foreach (var file in _files)
        {
            AddTargets.Add(new BoardAddTargetViewModel(this, file) { IsChosen = file.Id == _chosenFileId });
        }

        RaiseAddState();
    }

    internal void Choose(BoardAddTargetViewModel target)
    {
        if (!target.IsEnabled)
        {
            target.IsChosen = false;
            return;
        }

        _chosenFileId = target.FileId;
        foreach (var other in AddTargets.Where(t => !ReferenceEquals(t, target)))
        {
            other.IsChosen = false;
        }

        RaiseAddState();
    }

    [RelayCommand]
    private void ShowLinkForm() => AddStep = BoardAddStep.Link;

    [RelayCommand]
    private void ShowNoteForm() => AddStep = BoardAddStep.Note;

    [RelayCommand]
    private void ShowNewFile()
    {
        _page.ClearLinkErrors();
        _page.RefreshDriveConnection();
        AddStep = BoardAddStep.NewFile;
    }

    [RelayCommand]
    private void BackToActions() => AddStep = BoardAddStep.Actions;

    /// <summary>Returns true when the link was added (the view closes its flyout).</summary>
    public bool TryAddLink()
    {
        if (AddFileId is not { } fileId || string.IsNullOrWhiteSpace(NewLinkUrl))
        {
            return false;
        }

        var title = string.IsNullOrWhiteSpace(NewLinkTitle) ? NewLinkUrl.Trim() : NewLinkTitle;
        if (!TryMutate(() => _service.AddLink(fileId, title, NewLinkUrl), refresh: Announce))
        {
            // The typed fields stay: a refused link is one the user still has to fix.
            return false;
        }

        NewLinkTitle = string.Empty;
        NewLinkUrl = string.Empty;
        _owner.RememberAddFile(_projectId, fileId);
        return true;
    }

    /// <summary>Returns true when the note was added (the view closes its flyout).</summary>
    public bool TryAddNote()
    {
        if (AddFileId is not { } fileId || string.IsNullOrWhiteSpace(NewNoteTitle))
        {
            return false;
        }

        if (!TryMutate(() => _service.AddNote(fileId, NewNoteTitle, NewNoteContent), refresh: Announce))
        {
            return false;
        }

        NewNoteTitle = string.Empty;
        NewNoteContent = string.Empty;
        _owner.RememberAddFile(_projectId, fileId);
        return true;
    }

    /// <summary>
    /// Imports the documents or images the view's picker chose into the File Add points at.
    /// One file that fails does not stop the rest; the ones that failed are named in the
    /// notice bar. One reload and one announcement for the whole batch.
    /// </summary>
    public void Import(ResourceKind kind, IReadOnlyList<string> paths)
    {
        if (AddFileId is not { } fileId || paths.Count == 0)
        {
            return;
        }

        var imported = 0;
        TryMutate(
            () =>
            {
                var failures = new List<string>();
                foreach (var path in paths)
                {
                    try
                    {
                        _service.ImportFile(fileId, kind, path);
                        imported++;
                    }
                    catch (Exception exception) when (exception
                        is IOException or UnauthorizedAccessException or DomainException or SqliteException)
                    {
                        Log.Error(exception, "A Board import failed");
                        failures.Add(Path.GetFileName(path));
                    }
                }

                if (failures.Count > 0)
                {
                    throw new DomainException($"Couldn't import {string.Join(", ", failures)}.");
                }
            },
            refresh: Announce);

        if (imported > 0)
        {
            _owner.RememberAddFile(_projectId, fileId);
        }
    }

    private void RaiseAddState()
    {
        OnPropertyChanged(nameof(IsAddEnabled));
        OnPropertyChanged(nameof(AsksWhichFile));
        OnPropertyChanged(nameof(AddFileId));
        OnPropertyChanged(nameof(CanAddToFile));
    }
}

/// <summary>One File chip on the Board's toolbar, or <c>All</c> when <see cref="FileId"/> is null.</summary>
public sealed partial class BoardChipViewModel(
    BoardViewModel board, ProjectFileId? fileId, string title, LinkedSourceKind? linkKind, string accentColor)
    : ViewModelBase
{
    public ProjectFileId? FileId { get; } = fileId;

    public string Title { get; } = title;

    public LinkedSourceKind? LinkKind { get; } = linkKind;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>A File's chip carries the project's accent dot and a menu; All does not.</summary>
    public bool IsFile => FileId is not null;

    /// <summary>Lazy: brushes are composition resources and must be created on the UI thread.</summary>
    public IBrush AccentBrush => ProjectsViewModel.BrushFor(accentColor);

    public bool IsLinked => LinkKind is not null;

    /// <summary>DRIVE or FOLDER on a linked File's chip; empty otherwise.</summary>
    public string LinkBadge => LinkedFileText.Badge(LinkKind);

    public string LinkBadgeName => LinkedFileText.BadgeName(LinkKind);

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

    // Rename flyout
    [ObservableProperty]
    public partial string RenameTitle { get; set; } = string.Empty;

    public void BeginRename() => RenameTitle = Title;

    /// <summary>Returns true when the rename committed (the view closes its flyout).</summary>
    public bool TryCommitRename()
        => !string.IsNullOrWhiteSpace(RenameTitle) && board.RenameFile(this, RenameTitle);

    [RelayCommand]
    private void RequestDelete() => board.RequestDeleteFile(this);
}

/// <summary>
/// One row of the Add flyout's question: an ordinary File as a radio choice, or a linked File
/// shown disabled with the sentence saying where its contents come from.
/// </summary>
public sealed partial class BoardAddTargetViewModel(BoardViewModel board, ProjectFile file) : ViewModelBase
{
    public ProjectFileId FileId { get; } = file.Id;

    public string Title { get; } = file.Title;

    public bool IsEnabled { get; } = !file.IsLinked;

    public bool IsLinked => file.IsLinked;

    public string LinkBadge => LinkedFileText.Badge(file.LinkKind);

    public string LinkBadgeName => LinkedFileText.BadgeName(file.LinkKind);

    /// <summary>The spec's sentence under a linked File's row; empty for an ordinary File.</summary>
    public string LinkedSentence => file.LinkKind is { } kind
        ? $"Synced from {LinkedFileText.Source(kind)}. Add files there."
        : string.Empty;

    public string ChooseName => $"Add to {Title}";

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    partial void OnIsChosenChanged(bool value)
    {
        if (value)
        {
            board.Choose(this);
        }
    }
}
