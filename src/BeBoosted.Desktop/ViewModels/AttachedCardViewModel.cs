using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A Board card as an item shows it (the item panel's ATTACHED, a Sequence step's chip) or offers
/// it (the panel's Attach card menu): the kind label in mono, as the Board's card words it, and
/// the title. <see cref="ChooseCommand"/> is the one thing it does where it is shown: detach in
/// ATTACHED, attach in the menu; a step's chip only shows.
/// </summary>
public sealed partial class AttachedCardViewModel(AttachedCard card, Action<AttachedCardViewModel>? choose = null)
    : ViewModelBase
{
    public AttachedCard Card { get; } = card;

    public ResourceId Id => Card.Id;

    public string Title => Card.Title;

    public string KindLabel => KindLabelFor(Card);

    /// <summary>The detach button's accessible name and tooltip.</summary>
    public string DetachName => $"Detach {Title}";

    /// <summary>The Attach card menu's entry for this card.</summary>
    public string AttachName => $"Attach {Title}";

    /// <summary>The Board card's own kind label: a document's extension (<c>PDF</c>), <c>LINK</c>, <c>NOTE</c> or <c>IMAGE</c>.</summary>
    public static string KindLabelFor(AttachedCard card) => card.Kind switch
    {
        ResourceKind.Document => card.Extension ?? "DOCUMENT",
        ResourceKind.Link => "LINK",
        ResourceKind.Note => "NOTE",
        ResourceKind.Image => "IMAGE",
        _ => string.Empty,
    };

    [RelayCommand]
    private void Choose() => choose?.Invoke(this);
}
