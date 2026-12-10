using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// The note reading surface with its margin questions (F1): Frame 06's reading pane shows it for
/// a selected note, and a Writing section (D4) shows it for its Note. Its DataContext is the
/// File's <see cref="FileDetailViewModel"/>.
/// </summary>
public partial class NoteReaderView : UserControl
{
    public NoteReaderView() => InitializeComponent();

    // ---- margin questions ------------------------------------------------------------
    //
    // The note's text, its annotation cards and the question field are reached through their
    // attach events. Everything here is view work on the UI thread: the Runs and their brush
    // are made here, never in a view model.

    /// <summary>The space between two cards when the lower one is pushed down.</summary>
    private const double CardGap = 10;

    private SelectableTextBlock? _noteText;
    private ItemsControl? _annotationCards;
    private TextBox? _questionField;
    private FileDetailViewModel? _marginFile;

    private void OnNoteTextAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not SelectableTextBlock note)
        {
            return;
        }

        _noteText = note;
        note.DataContextChanged += OnNoteTextDataContextChanged;
        note.PropertyChanged += OnNoteTextPropertyChanged;

        // Handled too: the text block handles its own pointer for selection.
        note.AddHandler(PointerReleasedEvent, OnNoteTextPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        WatchMarginFile(note.DataContext as FileDetailViewModel);
    }

    private void OnNoteTextDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not SelectableTextBlock note)
        {
            return;
        }

        note.DataContextChanged -= OnNoteTextDataContextChanged;
        note.PropertyChanged -= OnNoteTextPropertyChanged;
        note.RemoveHandler(PointerReleasedEvent, OnNoteTextPointerReleased);
        if (ReferenceEquals(_noteText, note))
        {
            _noteText = null;
            WatchMarginFile(null);
        }
    }

    private void OnNoteTextDataContextChanged(object? sender, EventArgs e)
        => WatchMarginFile((sender as Control)?.DataContext as FileDetailViewModel);

    /// <summary>Every selection change goes to the File, normalized: a reversed drag still
    /// reports its lower index and a positive length.</summary>
    private void OnNoteTextPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (sender is SelectableTextBlock note
            && (e.Property == SelectableTextBlock.SelectionStartProperty
                || e.Property == SelectableTextBlock.SelectionEndProperty))
        {
            var (start, end) = (note.SelectionStart, note.SelectionEnd);
            _marginFile?.SetTextSelection(Math.Min(start, end), Math.Abs(end - start));
        }
    }

    private void WatchMarginFile(FileDetailViewModel? file)
    {
        if (!ReferenceEquals(file, _marginFile))
        {
            if (_marginFile is not null)
            {
                _marginFile.PropertyChanged -= OnMarginFilePropertyChanged;
                _marginFile.QuestionFocusRequested -= OnQuestionFocusRequested;
            }

            _marginFile = file;
            if (_marginFile is not null)
            {
                _marginFile.PropertyChanged += OnMarginFilePropertyChanged;
                _marginFile.QuestionFocusRequested += OnQuestionFocusRequested;
            }
        }

        RebuildNoteInlines();
    }

    private void OnMarginFilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FileDetailViewModel.NoteSegments))
        {
            RebuildNoteInlines();
        }
        else if (e.PropertyName == nameof(FileDetailViewModel.IsAsking)
            && sender is FileDetailViewModel { IsAsking: false, PinnedPassage: not null } file
            && !string.IsNullOrEmpty(file.QuestionText))
        {
            // An ask settled and left the pin and the question for another try, so it failed.
            // The field lost focus when it was disabled for the ask; give it back.
            OnQuestionFocusRequested();
        }
    }

    /// <summary>
    /// The note as one Run per segment, a highlighted one in lime wash. The runs concatenate
    /// to the note's content exactly, so the text block's selection indices are content
    /// indices.
    /// </summary>
    private void RebuildNoteInlines()
    {
        if (_noteText is not { } note)
        {
            return;
        }

        var lime = note.TryFindResource("BrushLimeWash", out var brush) ? brush as IBrush : null;
        var inlines = new InlineCollection();
        foreach (var segment in _marginFile?.NoteSegments ?? [])
        {
            var run = new Run(segment.Text);
            if (segment.IsHighlighted)
            {
                run.Background = lime;
            }

            inlines.Add(run);
        }

        note.Inlines = inlines;
    }

    private void OnQuestionFocusRequested()
        => PostFocus(() => _questionField is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } field
            && field.Focus());

    /// <summary>
    /// Focus a control that the change which triggered this has not laid out yet: try once
    /// off the dispatcher, then once more after the layout that materializes it.
    /// </summary>
    private void PostFocus(Func<bool> attempt) => Dispatcher.UIThread.Post(() =>
    {
        if (attempt())
        {
            return;
        }

        EventHandler? onLayout = null;
        onLayout = (_, _) =>
        {
            LayoutUpdated -= onLayout;
            attempt();
        };
        LayoutUpdated += onLayout;
    });

    private void OnQuestionFieldAttached(object? sender, VisualTreeAttachmentEventArgs e)
        => _questionField = sender as TextBox;

    private void OnQuestionFieldDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (ReferenceEquals(_questionField, sender))
        {
            _questionField = null;
        }
    }

    private void OnAnnotationCardsAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is ItemsControl cards)
        {
            _annotationCards = cards;
            cards.LayoutUpdated += OnAnnotationLayoutUpdated;
        }
    }

    private void OnAnnotationCardsDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is ItemsControl cards)
        {
            cards.LayoutUpdated -= OnAnnotationLayoutUpdated;
            if (ReferenceEquals(_annotationCards, cards))
            {
                _annotationCards = null;
            }
        }
    }

    private void OnAnnotationLayoutUpdated(object? sender, EventArgs e) => PlaceAnnotationCards();

    /// <summary>
    /// Moves each card level with the first line of its passage, as a top margin on its
    /// container, pushing a card down when the one above would overlap it. The cards arrive
    /// unplaced first, then by passage start, so walking them in order is walking down the
    /// note. Converges: a margin only changes the column, never the note's own layout, and a
    /// margin already in place is left alone.
    /// </summary>
    private void PlaceAnnotationCards()
    {
        if (_noteText is not { } note
            || _annotationCards is not { IsEffectivelyVisible: true } cards
            || _marginFile is not { } file)
        {
            return;
        }

        var textLength = note.Inlines?.Text?.Length ?? 0;
        var bottom = 0.0;
        for (var i = 0; i < file.Annotations.Count; i++)
        {
            if (cards.ContainerFromIndex(i) is not Control container)
            {
                continue;
            }

            var card = file.Annotations[i];
            var top = i == 0 ? 0 : bottom + CardGap;
            if (card.IsPlaced && card.Start < textLength
                && note.TranslatePoint(new Point(0, note.TextLayout.HitTestTextPosition(card.Start).Top), cards)
                    is { } level)
            {
                top = Math.Max(top, level.Y);
            }

            var margin = top - bottom;
            if (Math.Abs(container.Margin.Top - margin) > 0.5)
            {
                container.Margin = new Thickness(0, margin, 0, 0);
            }

            bottom = top + container.Bounds.Height;
        }
    }

    /// <summary>
    /// A click (not a drag) on a highlighted passage focuses its card. The text block has
    /// already put its caret where the click landed, so the caret is the clicked index.
    /// </summary>
    private void OnNoteTextPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left
            || sender is not SelectableTextBlock note
            || note.SelectionStart != note.SelectionEnd
            || _marginFile is not { } file)
        {
            return;
        }

        var index = note.SelectionStart;
        for (var i = 0; i < file.Annotations.Count; i++)
        {
            // Placed cards only: an unplaced card's Start is 0 and means nothing.
            if (file.Annotations[i] is { IsPlaced: true } card
                && index >= card.Start && index < card.Start + card.Length
                && CardBorderAt(i) is { } border)
            {
                border.Focus();
                border.BringIntoView();
                return;
            }
        }
    }

    private Border? CardBorderAt(int index)
        => _annotationCards?.ContainerFromIndex(index)?
            .GetVisualDescendants()
            .OfType<Border>()
            .FirstOrDefault(border => border.Name == "AnnotationCard");

    /// <summary>Pressing a card (not one of its buttons) focuses it and scrolls the note to
    /// its passage.</summary>
    private void OnAnnotationCardPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { DataContext: AnnotationCardViewModel card } border
            || !e.GetCurrentPoint(border).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Handled = true;
        border.Focus();
        if (card.IsPlaced && _noteText is { } note
            && note.TextLayout.HitTestTextRange(card.Start, card.Length).FirstOrDefault() is { Height: > 0 } line)
        {
            note.BringIntoView(line);
        }
    }
}
