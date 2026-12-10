using System.Collections.ObjectModel;
using System.Globalization;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One card on the Board. It shows only what the app stores: the kind, the title, a body by
/// kind (a note's first lines, a link's domain, a document's original file name, an image's
/// stored path for the view to decode), the File it sits in and the day it was added. Its
/// context menu (Rename, Pin or Unpin, Move to…, Open source, Remove) acts through the Board.
/// </summary>
public sealed partial class BoardCardViewModel : ViewModelBase
{
    private readonly BoardViewModel _board;

    /// <param name="board">The Board the card's actions go through.</param>
    /// <param name="card">The board query's row.</param>
    /// <param name="imagePath">An image's stored bytes, resolved to an absolute path; null otherwise.</param>
    /// <param name="today">The day the card is shown on; a date outside its year carries the year.</param>
    public BoardCardViewModel(BoardViewModel board, BoardCard card, string? imagePath, DateOnly today)
    {
        _board = board;
        Card = card;
        DocumentFileName = card.Kind == ResourceKind.Document
            ? card.OriginalFileName ?? Path.GetFileName(card.StoredPath) ?? card.Title
            : null;
        ImagePath = card.Kind == ResourceKind.Image ? imagePath : null;
        DateText = DateLabel(card.AddedAt, today);
    }

    public BoardCard Card { get; }

    public ResourceId Id => Card.Id;

    public ProjectFileId FileId => Card.FileId;

    public string Title => Card.Title;

    public string FileTitle => Card.FileTitle;

    /// <summary>The mono label top left: a document's extension, else the kind.</summary>
    public string KindLabel => Card.Kind switch
    {
        ResourceKind.Document => Card.Extension ?? "DOCUMENT",
        ResourceKind.Link => "LINK",
        ResourceKind.Note => "NOTE",
        ResourceKind.Image => "IMAGE",
        _ => string.Empty,
    };

    public bool IsDocument => Card.Kind == ResourceKind.Document;

    public bool IsLink => Card.Kind == ResourceKind.Link;

    public bool IsNote => Card.Kind == ResourceKind.Note;

    public bool IsImage => Card.Kind == ResourceKind.Image;

    public bool IsPinned => Card.PinnedAt is not null;

    /// <summary>A card in a Drive- or folder-linked File: its contents belong to the source.</summary>
    public bool IsLinked => Card.FileLink is not null;

    /// <summary>A note's first two lines.</summary>
    public string? NotePreview => Card.NotePreview;

    /// <summary>
    /// A link's domain and nothing more. A folder-linked item's "link" is a path on this
    /// computer, which has no domain; it shows the item's file name instead.
    /// </summary>
    public string? LinkDomain => Card.Kind == ResourceKind.Link ? DomainOf(Card.Url) : null;

    /// <summary>A document's original file name, shown in mono where a page preview would be.</summary>
    public string? DocumentFileName { get; }

    /// <summary>An image's stored bytes; the view decodes its thumbnail from here.</summary>
    public string? ImagePath { get; }

    /// <summary>When the resource last changed: with the id, the key a thumbnail is cached under.</summary>
    public DateTimeOffset ModifiedAt => Card.ModifiedAt;

    /// <summary>The day the card was added, in mono: <c>NOV 18</c>.</summary>
    public string DateText { get; }

    public string OpenName => $"Open {Title}";

    /// <summary>In the Board's selection: Ctrl+click toggles it, Shift+click extends a range to it.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [RelayCommand]
    private void Open() => _board.OpenCard(this);

    // ---- the context menu ---------------------------------------------------------------

    /// <summary><c>Pin</c> or <c>Unpin</c>, whichever the card is not.</summary>
    public string PinLabel => IsPinned ? "Unpin" : "Pin";

    /// <summary>The hover pin's accessible name: what clicking it does, and to which card.</summary>
    public string PinName => $"{PinLabel} {Title}";

    [RelayCommand]
    private void TogglePin() => _board.TogglePin(this);

    /// <summary>
    /// Move to… is offered on an ordinary card only: a linked card's place comes from its
    /// source. Its targets are the groups of the card's own File, this project's other Files,
    /// then another project's Files.
    /// </summary>
    public bool CanMove => !IsLinked;

    /// <summary>Where Move to… may file this card, read when the menu opens.</summary>
    public ObservableCollection<BoardMoveTargetViewModel> MoveTargets { get; } = [];

    [ObservableProperty]
    public partial bool HasMoveTargets { get; private set; }

    /// <summary>Open source: a linked card only, opened where it lives.</summary>
    public bool CanOpenSource => IsLinked;

    [RelayCommand]
    private void OpenSource() => _board.OpenSource(this);

    /// <summary>Remove: an ordinary card only; a linked card is removed at its source.</summary>
    public bool CanRemove => !IsLinked;

    [RelayCommand]
    private void Remove() => _board.RequestRemove(this);

    /// <summary>Fills what the menu offers that needs a read: Move to…'s targets.</summary>
    public void PrepareMenu()
    {
        MoveTargets.Clear();
        if (CanMove)
        {
            foreach (var target in _board.MoveTargetsFor(this))
            {
                MoveTargets.Add(target);
            }
        }

        HasMoveTargets = MoveTargets.Count > 0;
    }

    // Rename flyout
    [ObservableProperty]
    public partial string RenameTitle { get; set; } = string.Empty;

    /// <summary>A linked card's rename hint (spec Copy table); empty for an ordinary card.</summary>
    public string RenameHint => Card.FileLink is { } kind
        ? $"Sync won't change this name. Clear it to use the name from {LinkedFileText.Source(kind)}."
        : string.Empty;

    public bool HasRenameHint => IsLinked;

    /// <summary>Seeds the flyout so the field opens on the name the card shows.</summary>
    public void BeginRename() => RenameTitle = Title;

    /// <summary>
    /// Returns true when the rename committed (the view closes its flyout). A blank name is
    /// refused on an ordinary card; on a linked card it clears the user's name.
    /// </summary>
    public bool TryCommitRename()
    {
        if (!IsLinked && string.IsNullOrWhiteSpace(RenameTitle))
        {
            return false;
        }

        return _board.RenameCard(this, RenameTitle);
    }

    private static string DateLabel(DateTimeOffset addedAt, DateOnly today)
    {
        var added = addedAt.ToLocalTime();
        var format = added.Year == today.Year ? "MMM d" : "MMM d, yyyy";
        return added.ToString(format, CultureInfo.InvariantCulture).ToUpperInvariant();
    }

    private static string? DomainOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && !uri.IsFile && uri.Host.Length > 0)
        {
            return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        }

        var name = Path.GetFileName(url.TrimEnd('/', '\\'));
        return name.Length > 0 ? name : url;
    }
}

/// <summary>
/// One entry of a move menu: a target (a group, a File, a project to move a File into, or
/// <c>New File…</c>), a submenu (<c>Another project…</c>, or one project's Files), a mono
/// heading (an area, <c>THIS PROJECT</c>) or a separator. Headings and separators are shown
/// and never chosen. Plain data: the view builds the menu items.
/// </summary>
public sealed partial class BoardMoveTargetViewModel : ViewModelBase
{
    /// <summary>What a Paused project carries in a picker, as its card on the index does.</summary>
    public const string PausedTag = "PAUSED";

    private readonly Action? _move;

    private BoardMoveTargetViewModel(
        string title,
        string tag,
        bool isHeading,
        bool isSeparator,
        IReadOnlyList<BoardMoveTargetViewModel> children,
        string moveName,
        Action? move)
    {
        Title = title;
        Tag = tag;
        IsHeading = isHeading;
        IsSeparator = isSeparator;
        Children = children;
        MoveName = moveName;
        _move = move;
    }

    /// <summary>A target: choosing it moves (or, for a File into a project, asks first).</summary>
    public static BoardMoveTargetViewModel Target(string title, string moveName, Action move, string tag = "")
        => new(title, tag, isHeading: false, isSeparator: false, [], moveName, move);

    /// <summary>An entry that opens further entries.</summary>
    public static BoardMoveTargetViewModel Submenu(
        string title, string moveName, IReadOnlyList<BoardMoveTargetViewModel> children, string tag = "")
        => new(title, tag, isHeading: false, isSeparator: false, children, moveName, move: null);

    /// <summary>A mono heading over the entries that follow it.</summary>
    public static BoardMoveTargetViewModel Heading(string text)
        => new(text, string.Empty, isHeading: true, isSeparator: false, [], text, move: null);

    public static BoardMoveTargetViewModel Separator()
        => new(string.Empty, string.Empty, isHeading: false, isSeparator: true, [], string.Empty, move: null);

    public string Title { get; }

    /// <summary><c>PAUSED</c> on a Paused project; empty otherwise.</summary>
    public string Tag { get; }

    public bool HasTag => Tag.Length > 0;

    public bool IsHeading { get; }

    public bool IsSeparator { get; }

    public IReadOnlyList<BoardMoveTargetViewModel> Children { get; }

    public bool HasChildren => Children.Count > 0;

    /// <summary>A target, or a submenu with something in it. Headings and separators never are.</summary>
    public bool IsEnabled => !IsHeading && !IsSeparator && (_move is not null || HasChildren);

    /// <summary>What a menu item shows: <c>-</c> makes it a separator; anything else is this entry, templated.</summary>
    public object Header => IsSeparator ? "-" : this;

    public string MoveName { get; }

    /// <summary>A target's command; null on a submenu, a heading or a separator, which choose nothing.</summary>
    public IRelayCommand? MenuCommand => _move is null ? null : MoveCommand;

    [RelayCommand]
    private void Move() => _move?.Invoke();
}
