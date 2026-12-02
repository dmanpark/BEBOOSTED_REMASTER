using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Controls;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// The project page: header, section rail, center and right column, hosted by
/// <see cref="ProjectDetailViewModel"/>. Its handlers are the ones Frame 05 had in
/// <see cref="ProjectsView"/>, moved with the markup they serve.
/// </summary>
public partial class ProjectWorkspaceView : UserControl
{
    public ProjectWorkspaceView()
    {
        InitializeComponent();

        // A rail drag: every move counts, handled or not (see OnRailPointerMoved); the drop
        // handlers act on a section's payload only, leaving every other drag to its own surface.
        AddHandler(PointerMovedEvent, OnRailPointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, _) => DisarmRail(), RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DragEnterEvent, OnRailDragOver);
        AddHandler(DragDrop.DragOverEvent, OnRailDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => ShowRailDropTarget(null));
        AddHandler(DragDrop.DropEvent, OnRailDrop);
    }

    private ProjectDetailViewModel? Vm => DataContext as ProjectDetailViewModel;

    // ---- the header's overflow ---------------------------------------------------------

    /// <summary>The overflow always opens on its actions, never on a rename left half done.</summary>
    private void OnOverflowOpening(object? sender, EventArgs e)
    {
        if (sender is Flyout { Content: Panel panel })
        {
            ShowOverflowPart(panel, renaming: false);
        }
    }

    /// <summary>
    /// Rename swaps the overflow's actions for the rename field in the same flyout, seeded with
    /// the current name rather than whatever was typed the last time it was used.
    /// </summary>
    private void OnBeginProjectRenameClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (Vm is not { } detail || (sender as Control)?.Parent?.Parent is not Panel panel)
        {
            return;
        }

        detail.BeginRename();
        ShowOverflowPart(panel, renaming: true);
        if (panel.Children.OfType<StackPanel>().SelectMany(part => part.Children).OfType<TextBox>().FirstOrDefault()
            is { } field)
        {
            Dispatcher.UIThread.Post(() =>
            {
                field.Focus();
                field.SelectAll();
            });
        }
    }

    private static void ShowOverflowPart(Panel panel, bool renaming)
    {
        foreach (var part in panel.Children)
        {
            part.IsVisible = part.Name == (renaming ? "RenameForm" : "OverflowActions");
        }
    }

    private void OnRenameProjectClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.TryCommitRename() == true)
        {
            ProjectsView.CloseFlyout(sender);
        }
    }

    /// <summary>
    /// Raises the delete confirmation, then closes the overflow. In this order because Click
    /// comes before Command: a Command here would never run once the flyout had closed.
    /// </summary>
    private void OnDeleteProjectClick(object? sender, RoutedEventArgs e)
    {
        Vm?.RequestDeleteCommand.Execute(null);
        ProjectsView.CloseFlyout(sender);
    }

    // ---- the header's area chip, status button and target date ---------------------------

    /// <summary>The chip's flyout always opens on the list of areas, never on a half-typed new one.</summary>
    private void OnAreaFlyoutOpening(object? sender, EventArgs e)
    {
        if (sender is Flyout { Content: Panel panel })
        {
            ShowAreaPart(panel, naming: false);
        }
    }

    /// <summary>
    /// An area or No area moves the project and closes the flyout; New area… swaps the list for
    /// the name prompt in the same flyout, the way the overflow swaps in its rename field.
    /// </summary>
    private void OnAreaOptionClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } detail || sender is not Control { DataContext: AreaOptionViewModel option } control)
        {
            return;
        }

        if (!option.IsNewArea)
        {
            ProjectsView.CloseFlyout(sender);
            detail.MoveToArea(option);
            return;
        }

        if (control.FindAncestorOfType<FlyoutPresenter>()?.GetVisualDescendants().OfType<Panel>()
                .FirstOrDefault(p => p.Children.Any(c => c.Name == "NewAreaForm")) is not { } panel)
        {
            return;
        }

        detail.NewAreaName = string.Empty;
        ShowAreaPart(panel, naming: true);
        if (panel.Children.OfType<StackPanel>().SelectMany(part => part.Children).OfType<TextBox>().FirstOrDefault()
            is { } field)
        {
            Dispatcher.UIThread.Post(() => field.Focus());
        }
    }

    private static void ShowAreaPart(Panel panel, bool naming)
    {
        foreach (var part in panel.Children)
        {
            part.IsVisible = part.Name == (naming ? "NewAreaForm" : "AreaChoices");
        }
    }

    /// <summary>A refused name keeps the prompt open with what was typed; the notice says why.</summary>
    private void OnCreateAreaClick(object? sender, RoutedEventArgs e) => CreateAreaFrom(sender);

    /// <summary>Enter in the name field does what Create does.</summary>
    private void OnNewAreaNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CreateAreaFrom(sender);
        }
    }

    private void CreateAreaFrom(object? sender)
    {
        if (Vm?.TryCreateAreaHere() == true)
        {
            ProjectsView.CloseFlyout(sender);
        }
    }

    /// <summary>Cancel goes back to the list of areas, with nothing created.</summary>
    private void OnCancelNewAreaClick(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.FindAncestorOfType<FlyoutPresenter>()?.GetVisualDescendants().OfType<Panel>()
                .FirstOrDefault(p => p.Children.Any(c => c.Name == "NewAreaForm")) is { } panel)
        {
            if (Vm is { } detail)
            {
                detail.NewAreaName = string.Empty;
            }

            ShowAreaPart(panel, naming: false);
        }
    }

    /// <summary>Closes the menu first: Click comes before Command, and the change rebuilds the header.</summary>
    private void OnStatusOptionClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } detail && sender is Control { DataContext: ProjectStatusOptionViewModel option })
        {
            ProjectsView.CloseFlyout(sender);
            detail.SetStatus(option.Status);
        }
    }

    /// <summary>The picker opens on the target date, or on today when there is none.</summary>
    private void OnTargetDateFlyoutOpening(object? sender, EventArgs e)
    {
        if (Vm is { } detail && sender is Flyout { Content: Control content }
            && content.GetLogicalDescendants().OfType<DatePickerPresenter>().FirstOrDefault() is { } picker)
        {
            picker.Date = detail.PickerDate;
        }
    }

    private void OnTargetDateConfirmed(object? sender, EventArgs e)
    {
        if (Vm is { } detail && sender is DatePickerPresenter picker)
        {
            ProjectsView.CloseFlyout(sender);
            detail.SetTargetDate(DateOnly.FromDateTime(picker.Date.Date));
        }
    }

    private void OnTargetDateDismissed(object? sender, EventArgs e) => ProjectsView.CloseFlyout(sender);

    private void OnClearTargetDateClick(object? sender, RoutedEventArgs e)
    {
        ProjectsView.CloseFlyout(sender);
        Vm?.ClearTargetDateCommand.Execute(null);
    }

    // ---- the section rail: + Section, its menu, and dragging (Slice C) ------------------

    /// <summary>
    /// Runs the platform's drag loop for a rail entry. The headless test platform has no drag
    /// source, so its tests replace this to take the payload and play the drag themselves.
    /// </summary>
    internal Func<PointerPressedEventArgs, IDataTransfer, DragDropEffects, Task<DragDropEffects>> StartRailDrag { get; set; }
        = DragDrop.DoDragDropAsync;

    private Point _railPressPoint;
    private ProjectRailEntryViewModel? _pressedEntry;
    private PointerPressedEventArgs? _railPressArgs;

    /// <summary>+ Section always opens clean, its name field focused.</summary>
    private void OnNewSectionOpening(object? sender, EventArgs e)
    {
        Vm?.BeginNewSection();
        if (sender is Flyout { Content: Control content }
            && content.GetLogicalDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "NewSectionNameField")
                is { } field)
        {
            Dispatcher.UIThread.Post(() => field.Focus());
        }
    }

    /// <summary>A refused name keeps the flyout open with what was typed; the notice says why.</summary>
    private void OnCreateSectionClick(object? sender, RoutedEventArgs e) => CreateSectionFrom(sender);

    private void OnNewSectionKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CreateSectionFrom(sender);
        }
    }

    private void CreateSectionFrom(object? sender)
    {
        if (Vm?.TryCreateSection() == true)
        {
            ProjectsView.CloseFlyout(sender);
        }
    }

    private void OnCancelNewSectionClick(object? sender, RoutedEventArgs e) => ProjectsView.CloseFlyout(sender);

    /// <summary>The menu's context is the entry it was opened on.</summary>
    private void OnRailEntryContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is Control { ContextMenu: { } menu } owner)
        {
            menu.DataContext = owner.DataContext;
        }
    }

    /// <summary>The Board has nothing to rename, label or delete, so its entry has no menu.</summary>
    private void OnRailMenuOpening(object? sender, CancelEventArgs e)
    {
        if (sender is ContextMenu { DataContext: ProjectRailEntryViewModel { IsSection: true } })
        {
            return;
        }

        e.Cancel = true;
    }

    private void OnRailRenameClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: ProjectRailEntryViewModel entry })
        {
            entry.BeginRename();
            ShowSectionForm(entry, "SectionRenameForm");
        }
    }

    private void OnRailEditLabelsClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: ProjectRailEntryViewModel entry })
        {
            entry.BeginEditLabels();
            ShowSectionForm(entry, "SectionLabelsForm");
        }
    }

    /// <summary>
    /// Opens the entry's flyout on the one form asked for. Posted, so it opens once the menu has
    /// finished closing rather than under it.
    /// </summary>
    private void ShowSectionForm(ProjectRailEntryViewModel entry, string formName)
    {
        if (RailEntryOf(entry) is not { } target)
        {
            return;
        }

        if (FlyoutBase.GetAttachedFlyout(target) is Flyout { Content: Panel panel })
        {
            foreach (var part in panel.Children)
            {
                part.IsVisible = part.Name == formName;
            }
        }

        Dispatcher.UIThread.Post(() =>
        {
            FlyoutBase.ShowAttachedFlyout(target);
            if (FlyoutBase.GetAttachedFlyout(target) is Flyout { Content: Panel shown }
                && shown.Children.FirstOrDefault(part => part.Name == formName) is Panel form
                && form.GetLogicalDescendants().OfType<TextBox>().FirstOrDefault() is { } field)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    field.Focus();
                    field.SelectAll();
                });
            }
        });
    }

    private Control? RailEntryOf(ProjectRailEntryViewModel entry)
        => this.GetVisualDescendants()
            .OfType<Control>()
            .FirstOrDefault(c => c.Name == "RailEntry" && ReferenceEquals(c.DataContext, entry));

    private void OnSectionRenameSaveClick(object? sender, RoutedEventArgs e) => CommitSectionRename(sender);

    private void OnSectionRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitSectionRename(sender);
        }
    }

    private static void CommitSectionRename(object? sender)
    {
        if (sender is Control { DataContext: ProjectRailEntryViewModel entry } && entry.TryCommitRename())
        {
            ProjectsView.CloseFlyout(sender);
        }
    }

    private void OnSectionLabelsSaveClick(object? sender, RoutedEventArgs e) => CommitSectionLabels(sender);

    private void OnSectionLabelsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitSectionLabels(sender);
        }
    }

    private static void CommitSectionLabels(object? sender)
    {
        if (sender is Control { DataContext: ProjectRailEntryViewModel entry } && entry.TryCommitLabels())
        {
            ProjectsView.CloseFlyout(sender);
        }
    }

    /// <summary>
    /// A press on a section's entry arms a drag; the pointer moving 5px with the button held
    /// starts it (<see cref="OnRailPointerMoved"/>). The press still selects the entry, as the
    /// list's own handler sees it next. The Board never drags.
    /// </summary>
    private void OnRailEntryPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: ProjectRailEntryViewModel { IsSection: true } entry }
            && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _pressedEntry = entry;
            _railPressPoint = e.GetPosition(this);
            _railPressArgs = e;
        }
    }

    /// <summary>
    /// Watches every move under this page, handled or not: the list may hold the press's capture,
    /// and then the entry itself is never told the pointer moved.
    /// </summary>
    private async void OnRailPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_pressedEntry is not { } entry || _railPressArgs is not { } pressArgs)
        {
            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            DisarmRail();
            return;
        }

        var delta = e.GetPosition(this) - _railPressPoint;
        if (Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5)
        {
            return;
        }

        DisarmRail();
        if (entry.SectionId is not { } id)
        {
            return;
        }

        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(SectionDragData.SectionFormat, SectionDragData.Serialize(id.Value)));
        try
        {
            await StartRailDrag(pressArgs, transfer, DragDropEffects.Move);
        }
        finally
        {
            ShowRailDropTarget(null);
        }
    }

    private void DisarmRail()
    {
        _pressedEntry = null;
        _railPressArgs = null;
    }

    private void OnRailDragOver(object? sender, DragEventArgs e)
    {
        if (!e.DataTransfer.Contains(SectionDragData.SectionFormat))
        {
            return;
        }

        var target = RailDropTarget(e);
        ShowRailDropTarget(target?.Control);
        e.DragEffects = target is null ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
    }

    private void OnRailDrop(object? sender, DragEventArgs e)
    {
        if (!e.DataTransfer.Contains(SectionDragData.SectionFormat))
        {
            return;
        }

        var target = RailDropTarget(e);
        ShowRailDropTarget(null);
        e.DragEffects = target is { } drop && Vm is { } detail && detail.MoveSection(drop.Moved, drop.Target)
            ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>The dragged section and the section entry under the pointer, when a drop there would move it.</summary>
    private (ProjectRailEntryViewModel Moved, ProjectRailEntryViewModel Target, Control Control)? RailDropTarget(DragEventArgs e)
    {
        if (Vm is not { } detail
            || !SectionDragData.TryParse(e.DataTransfer.TryGetValue(SectionDragData.SectionFormat), out var id)
            || detail.RailEntries.FirstOrDefault(entry => entry.SectionId?.Value == id) is not { } moved
            || (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>()
                .FirstOrDefault(c => c.Name == "RailEntry") is not { DataContext: ProjectRailEntryViewModel target } control
            || !detail.CanMoveSection(moved, target))
        {
            return null;
        }

        return (moved, target, control);
    }

    private void ShowRailDropTarget(Control? shown)
    {
        foreach (var entry in this.GetVisualDescendants().OfType<Control>().Where(c => c.Name == "RailEntry"))
        {
            entry.Classes.Set("dropTarget", ReferenceEquals(entry, shown));
        }
    }

    // ---- the right column's checkboxes -------------------------------------------------

    /// <summary>
    /// Focus follows the tick back to the same row's circle. The circle is a checkbox —
    /// a second press undoes the first — but completing a task rings the central refresh
    /// chain, and <see cref="ProjectDetailViewModel.Refresh"/> clears Tasks and rebuilds
    /// every row, so the container the press came from is destroyed and Avalonia focuses
    /// nothing in its place. Without this a keyboard user could complete but not undo.
    /// Click is raised before the Command runs (<c>Button.OnClick</c>), so the identity is
    /// captured while the old row still exists. TaskId, not the row object: the row
    /// instance does not survive the rebuild.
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
}
