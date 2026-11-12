using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Views;

public partial class ProjectsView : UserControl
{
    public ProjectsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => WatchForPrompts(Vm);
    }

    private ProjectsViewModel? Vm => DataContext as ProjectsViewModel;

    // ---- confirmation prompts take focus ------------------------------------------

    private ProjectsViewModel? _watchedOwner;
    private INotifyPropertyChanged? _watchedProject;
    private INotifyPropertyChanged? _watchedFile;

    /// <summary>
    /// A confirmation is raised from a button that can be anywhere — a group's Delete deep
    /// in the resource list, a row's Remove over in the reading pane — while the prompt
    /// itself docks at the top of the surface. Without moving focus, answering it from the
    /// keyboard means Shift+Tabbing back past everything in between. Watched here rather
    /// than signalled from the view models: the prompt is view-layer behaviour and
    /// <c>Confirmation</c> already announces itself.
    /// </summary>
    private void WatchForPrompts(ProjectsViewModel? owner)
    {
        if (ReferenceEquals(owner, _watchedOwner))
        {
            RebindSurfacePrompts();
            return;
        }

        if (_watchedOwner is not null)
        {
            _watchedOwner.PropertyChanged -= OnOwnerPropertyChanged;
        }

        _watchedOwner = owner;
        if (_watchedOwner is not null)
        {
            _watchedOwner.PropertyChanged += OnOwnerPropertyChanged;
        }

        RebindSurfacePrompts();
    }

    private void OnOwnerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProjectsViewModel.Detail) or nameof(ProjectsViewModel.FileDetail))
        {
            RebindSurfacePrompts();
        }
    }

    /// <summary>The open Project and File surfaces are replaced as the user navigates.</summary>
    private void RebindSurfacePrompts()
    {
        Rebind(ref _watchedProject, Vm?.Detail);
        Rebind(ref _watchedFile, Vm?.FileDetail);

        void Rebind(ref INotifyPropertyChanged? watched, INotifyPropertyChanged? current)
        {
            if (ReferenceEquals(watched, current))
            {
                return;
            }

            if (watched is not null)
            {
                watched.PropertyChanged -= OnSurfacePropertyChanged;
            }

            watched = current;
            if (watched is not null)
            {
                watched.PropertyChanged += OnSurfacePropertyChanged;
            }
        }
    }

    private void OnSurfacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FileDetailViewModel.Confirmation))
        {
            return;
        }

        var raised = sender switch
        {
            FileDetailViewModel file => file.Confirmation is not null,
            ProjectDetailViewModel project => project.Confirmation is not null,
            _ => false,
        };
        if (raised)
        {
            PostFocus(FocusOpenPrompt);
        }
    }

    private bool FocusOpenPrompt()
        => this.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(button => button.IsEffectivelyVisible
                && button.Name is "FilePromptConfirmButton" or "ProjectPromptConfirmButton")
            ?.Focus() == true;

    /// <summary>
    /// Focus a control that the change which triggered this has not laid out yet: try once
    /// off the dispatcher, then once more after the layout that materializes it. The shape
    /// MainWindow already uses to restore focus across a rebuilt editor.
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

    private void OnBreadcrumbProjectsClick(object? sender, RoutedEventArgs e)
        => Vm?.CloseDetailCommand.Execute(null);

    private void OnCreateProjectClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.TryCreateProject() == true)
        {
            CloseFlyout(sender);
        }
    }

    private void OnCreateFileClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.Detail?.TryCreateFile() == true)
        {
            CloseFlyout(sender);
        }
    }

    private void OnNewFileFlyoutOpening(object? sender, EventArgs e)
    {
        if (Vm?.Detail is { } detail)
        {
            detail.RefreshDriveConnection();
            detail.ClearLinkErrors();
        }
    }

    private async void OnLinkDriveFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.Detail is { } detail && await detail.TryLinkDriveFolderAsync())
        {
            CloseFlyout(sender);
        }
    }

    /// <summary>
    /// The import picker's pattern, for one folder: the view picks, the view model links by path.
    /// Cancelling the picker does nothing. The modal picker closes the flyout, so a refused
    /// choice, or one with no local path, is reported to the notice bar by the view model.
    /// </summary>
    private async void OnLinkLocalFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.Detail is not { } detail
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storageProvider)
        {
            return;
        }

        var picked = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Link a folder on this computer",
            AllowMultiple = false,
        });

        if (picked.Count == 0)
        {
            return;
        }

        if (detail.TryLinkLocalFolder(picked[0].TryGetLocalPath()))
        {
            CloseFlyout(sender);
        }
    }

    // Rename flyouts seed their field on the way open, so the box shows the current
    // name rather than whatever was typed the last time it was used.
    private void OnBeginProjectRenameClick(object? sender, RoutedEventArgs e)
        => Vm?.Detail?.BeginRename();

    private void OnRenameProjectClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.Detail?.TryCommitRename() == true)
        {
            CloseFlyout(sender);
        }
    }

    private void OnBeginFileRenameClick(object? sender, RoutedEventArgs e)
        => Vm?.FileDetail?.BeginRename();

    private void OnRenameFileClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.FileDetail?.TryCommitRename() == true)
        {
            CloseFlyout(sender);
        }
    }

    private void OnBeginResourceRenameClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ResourceRowViewModel row })
        {
            row.BeginRename();
        }
    }

    private void OnRenameResourceClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ResourceRowViewModel row } && row.TryCommitRename())
        {
            CloseFlyout(sender);
        }
    }

    // Every group handler marks the click handled. The Rename/Save buttons sit inside the
    // Expander's own header toggle, and a move rebuilds the list underneath the row that
    // was clicked — an unhandled press would collapse the group it was asked to rename, or
    // land on whatever ListBoxItem has taken the old one's place and reset the selection.
    private void OnCreateGroupClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (Vm?.FileDetail?.TryCreateGroup() == true)
        {
            CloseFlyout(sender);
        }
    }

    private void OnBeginGroupRenameClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Control { DataContext: ResourceGroupViewModel group })
        {
            group.BeginRename();
        }
    }

    private void OnRenameGroupClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Control { DataContext: ResourceGroupViewModel group } && group.TryCommitRename())
        {
            CloseFlyout(sender);
        }
    }

    private void OnMoveResourceClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Control { DataContext: ResourceMoveTargetViewModel target } && target.TryMove())
        {
            CloseFlyout(sender);
            FocusMovedRow();
        }
    }

    /// <summary>
    /// Focus follows the resource to wherever it landed. The refresh behind a move replaces
    /// every row, so the Move button that had focus is gone and Avalonia focuses nothing in
    /// its place — leaving a keyboard user outside the tab order, one full traversal from
    /// where they were. The move reselects what it filed, so the selected row is that new
    /// home; this is DailyTaskListView's focus-the-row-you-just-made move, with
    /// MainWindow's post-then-retry-after-layout because the replacement row has not been
    /// realized when the click handler returns.
    /// </summary>
    private void FocusMovedRow()
    {
        if (Vm?.FileDetail?.Selected is not { } moved)
        {
            return;
        }

        PostFocus(() => TryFocusRow(moved));
    }

    private bool TryFocusRow(ResourceRowViewModel row)
        => this.GetVisualDescendants()
            .OfType<ListBoxItem>()
            .FirstOrDefault(item => item.IsEffectivelyVisible && ReferenceEquals(item.DataContext, row))
            ?.Focus() == true;

    /// <summary>
    /// Focus follows the tick back to the same row's circle. The circle is a checkbox —
    /// a second press undoes the first — but completing a task rings the central refresh
    /// chain, and <see cref="ProjectDetailViewModel.Refresh"/> clears Tasks and rebuilds
    /// every row, so the container the press came from is destroyed and Avalonia focuses
    /// nothing in its place. A mouse user's pointer is still over the redrawn circle and
    /// the round trip works; without this a keyboard user could complete but not undo,
    /// and reversibility is the design the user picked over the one-way alternative.
    ///
    /// This is the Week timeline's shape — remember the row's identity before the
    /// mutation, restore after the layout that rebuilds it — expressed with the
    /// <see cref="PostFocus"/> retry this view already uses for a moved resource, rather
    /// than a second mechanism. Click is raised before the Command runs
    /// (<c>Button.OnClick</c>), so the identity is captured while the old row still
    /// exists, and it serves mouse and keyboard alike because both go through the same
    /// click. TaskId, not the row object: the row instance does not survive the rebuild.
    /// </summary>
    private void OnTaskCheckClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: ProjectTaskRowViewModel row })
        {
            var id = row.TaskId;
            PostFocus(() => TryFocusTaskCheck(id));
        }
    }

    private bool TryFocusTaskCheck(TaskId id)
        => this.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(button => button.IsEffectivelyVisible
                && button.Name == "TaskCheckButton"
                && button.DataContext is ProjectTaskRowViewModel row && row.TaskId == id)
            ?.Focus() == true;

    private void OnAddLinkClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.FileDetail?.TryAddLink() == true)
        {
            CloseFlyout(sender);
        }
    }

    private void OnAddNoteClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.FileDetail?.TryAddNote() == true)
        {
            CloseFlyout(sender);
        }
    }

    // Both filters come from the lists the validation below the picker enforces
    // (BB-QA-005), so what the dialog offers and what the import accepts cannot drift.
    private async void OnAddDocumentClick(object? sender, RoutedEventArgs e)
        => await PickAndImportAsync(
            ResourceKind.Document,
            "Add documents",
            new FilePickerFileType("Documents")
            {
                Patterns = [.. SupportedImports.PatternsFor(ResourceKind.Document)],
            });

    private async void OnAddImageClick(object? sender, RoutedEventArgs e)
        => await PickAndImportAsync(
            ResourceKind.Image,
            "Add images",
            new FilePickerFileType("Images")
            {
                Patterns = [.. SupportedImports.PatternsFor(ResourceKind.Image)],
            });

    private async System.Threading.Tasks.Task PickAndImportAsync(
        ResourceKind kind, string title, FilePickerFileType filter)
    {
        if (Vm?.FileDetail is not { } fileDetail
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storageProvider)
        {
            return;
        }

        var picked = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = true,
            FileTypeFilter = [filter],
        });

        var paths = picked
            .Select(file => file.TryGetLocalPath())
            .Where(path => path is not null)
            .Select(path => path!)
            .ToList();
        if (paths.Count > 0)
        {
            fileDetail.Import(kind, paths);
        }
    }

    // ---- margin questions ------------------------------------------------------------
    //
    // The note's text, its annotation cards and the question field live in the File's
    // DataTemplate, so they are reached through their attach events rather than by name.
    // Everything here is view work on the UI thread: the Runs and their brush are made here,
    // never in a view model.

    /// <summary>The space between two cards when the lower one is pushed down.</summary>
    private const double CardGap = 10;

    private SelectableTextBlock? _noteText;
    private ItemsControl? _annotationCards;
    private TextBox? _questionField;
    private FileDetailViewModel? _marginFile;
    private Grid? _fileColumns;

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
        ApplyFileColumns();
    }

    private void OnMarginFilePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FileDetailViewModel.NoteSegments))
        {
            RebuildNoteInlines();
        }
        else if (e.PropertyName == nameof(FileDetailViewModel.HasAnnotationColumn))
        {
            ApplyFileColumns();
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

    private void OnFileColumnsAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _fileColumns = sender as Grid;
        ApplyFileColumns();
    }

    private void OnFileColumnsDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (ReferenceEquals(_fileColumns, sender))
        {
            _fileColumns = null;
        }
    }

    /// <summary>
    /// The File's list and reading pane split 1.15 : 1, as they always have. While the note
    /// shows its 280 margin column the pane takes two thirds, or the note beside the column
    /// would narrow to a few words a line (about 130 at 1280 wide). Only the column changes
    /// this, never a selection: pinning already rewraps the note.
    /// </summary>
    private void ApplyFileColumns()
    {
        if (_fileColumns?.ColumnDefinitions is not [var list, var pane])
        {
            return;
        }

        var wide = _marginFile?.HasAnnotationColumn == true;
        list.Width = new GridLength(wide ? 1 : 1.15, GridUnitType.Star);
        pane.Width = new GridLength(wide ? 2 : 1, GridUnitType.Star);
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

    private static void CloseFlyout(object? sender)
    {
        if (sender is Control control
            && control.FindAncestorOfType<FlyoutPresenter>() is { Parent: Popup popup })
        {
            popup.IsOpen = false;
        }
    }
}
