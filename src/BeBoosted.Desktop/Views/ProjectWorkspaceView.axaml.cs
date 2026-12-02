using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
