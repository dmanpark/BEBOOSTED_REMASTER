using System.Globalization;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One card on the Board. It shows only what the app stores: the kind, the title, a body by
/// kind (a note's first lines, a link's domain, a document's original file name, an image's
/// stored path for the view to decode), the File it sits in and the day it was added.
/// </summary>
public sealed partial class BoardCardViewModel : ViewModelBase
{
    private readonly Action<BoardCardViewModel> _open;

    /// <param name="card">The board query's row.</param>
    /// <param name="originalFileName">A document's or image's original file name, when the app has it.</param>
    /// <param name="imagePath">An image's stored bytes, resolved to an absolute path; null otherwise.</param>
    /// <param name="modifiedAt">When the resource last changed: with the id, the key a thumbnail is cached under.</param>
    /// <param name="today">The day the card is shown on; a date outside its year carries the year.</param>
    /// <param name="open">Opens the card's File at the card.</param>
    public BoardCardViewModel(
        BoardCard card,
        string? originalFileName,
        string? imagePath,
        DateTimeOffset modifiedAt,
        DateOnly today,
        Action<BoardCardViewModel> open)
    {
        Card = card;
        _open = open;
        DocumentFileName = card.Kind == ResourceKind.Document
            ? originalFileName ?? Path.GetFileName(card.StoredPath) ?? card.Title
            : null;
        ImagePath = card.Kind == ResourceKind.Image ? imagePath : null;
        ModifiedAt = modifiedAt;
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

    public DateTimeOffset ModifiedAt { get; }

    /// <summary>The day the card was added, in mono: <c>NOV 18</c>.</summary>
    public string DateText { get; }

    public string OpenName => $"Open {Title}";

    [RelayCommand]
    private void Open() => _open(this);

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
