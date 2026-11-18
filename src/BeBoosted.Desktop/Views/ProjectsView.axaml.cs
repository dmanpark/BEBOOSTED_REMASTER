using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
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
        => Vm?.Detail?.RefreshDriveConnection();

    private async void OnLinkDriveFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.Detail is { } detail && await detail.TryLinkDriveFolderAsync())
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

    private static void CloseFlyout(object? sender)
    {
        if (sender is Control control
            && control.FindAncestorOfType<FlyoutPresenter>() is { Parent: Popup popup })
        {
            popup.IsOpen = false;
        }
    }
}
