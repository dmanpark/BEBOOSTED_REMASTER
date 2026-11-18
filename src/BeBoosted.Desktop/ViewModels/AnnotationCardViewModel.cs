using System.Globalization;
using BeBoosted.Domain;
using BeBoosted.Domain.Ai;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// One margin annotation beside a note: when it was asked, whether it needs review, the
/// answer, the resources it cites, and where its passage sits in the note as it reads now.
/// Holds no Avalonia object, so it can be built on any thread.
/// </summary>
public sealed partial class AnnotationCardViewModel : ViewModelBase
{
    /// <summary>The header is written in en-US month abbreviations whatever the machine's culture.</summary>
    private static readonly CultureInfo HeaderCulture = CultureInfo.GetCultureInfo("en-US");

    private readonly FileDetailViewModel _owner;

    /// <param name="content">The note's content as rendered, to place the passage in.</param>
    /// <param name="citations">The citation chips, already resolved and in display order.</param>
    public AnnotationCardViewModel(
        FileDetailViewModel owner,
        Annotation annotation,
        string content,
        IReadOnlyList<CitationChipViewModel> citations)
    {
        _owner = owner;
        ProvenanceId = annotation.Answer.ProvenanceId;
        CreatedAt = annotation.Answer.CreatedAt;
        AnswerText = annotation.Answer.AnswerText;
        Citations = citations;

        var date = annotation.Answer.CreatedAt.LocalDateTime.ToString("MMM d", HeaderCulture);
        AccessibleHeader = annotation.NeedsReview ? $"{date} · Needs review" : date;
        HeaderText = AccessibleHeader.ToUpperInvariant();

        if (annotation.Answer.Anchor is { } anchor
            && PassagePlacement.Locate(content, anchor.Text, anchor.Offset) is { } start)
        {
            IsPlaced = true;
            Start = start;
            Length = anchor.Text.Length;
        }
    }

    internal AiProvenanceId ProvenanceId { get; }

    internal DateTimeOffset CreatedAt { get; }

    /// <summary><c>NOV 6</c>, or <c>NOV 6 · NEEDS REVIEW</c> when flagged — mono caps, as drawn.</summary>
    public string HeaderText { get; }

    /// <summary><c>Nov 6</c>, or <c>Nov 6 · Needs review</c> — the copy table's own case, for screen readers.</summary>
    public string AccessibleHeader { get; }

    public string AnswerText { get; }

    /// <summary>The cited resources that still exist, ordered by title, then id.</summary>
    public IReadOnlyList<CitationChipViewModel> Citations { get; }

    public bool HasCitations => Citations.Count > 0;

    /// <summary>Where the passage starts in the note; 0 when it is not placed.</summary>
    public int Start { get; }

    /// <summary>The passage's length; 0 when it is not placed.</summary>
    public int Length { get; }

    /// <summary>False when the passage is no longer in the note: the card sits at the top, unhighlighted.</summary>
    public bool IsPlaced { get; }

    /// <summary>Opens the first citation shown, the way a chat citation chip does.</summary>
    [RelayCommand(CanExecute = nameof(HasCitations))]
    private void OpenSource()
    {
        if (Citations.Count > 0)
        {
            Citations[0].OpenCommand.Execute(null);
        }
    }

    [RelayCommand]
    private void Remove() => _owner.RemoveAnnotation(this);
}
