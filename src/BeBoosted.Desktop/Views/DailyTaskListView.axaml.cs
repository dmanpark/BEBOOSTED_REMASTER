using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.Views;

public partial class DailyTaskListView : UserControl
{
    private DailyListViewModel? _subscribed;

    public DailyTaskListView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_subscribed is not null)
            {
                _subscribed.RowFocusRequested -= OnRowFocusRequested;
                _subscribed.OccurrenceRowFocusRequested -= OnOccurrenceRowFocusRequested;
            }

            _subscribed = DataContext as DailyListViewModel;
            if (_subscribed is not null)
            {
                _subscribed.RowFocusRequested += OnRowFocusRequested;
                _subscribed.OccurrenceRowFocusRequested += OnOccurrenceRowFocusRequested;
            }
        };
    }

    /// <summary>
    /// After an occurrence's Restore or Change time rebuilt the list, focus goes to the row the
    /// list named — the occurrence's own, or the nearest — once its container exists: now, else
    /// once more after layout. With no row left, to the first control the list offers.
    /// </summary>
    private void OnOccurrenceRowFocusRequested(DailyRowViewModel? row)
        => Dispatcher.UIThread.Post(() =>
        {
            if (FocusRow(row))
            {
                return;
            }

            EventHandler? onLayout = null;
            onLayout = (_, _) =>
            {
                LayoutUpdated -= onLayout;
                FocusRow(row);
            };
            LayoutUpdated += onLayout;
        });

    private bool FocusRow(DailyRowViewModel? row)
    {
        var target = row is null
            ? this.GetVisualDescendants().OfType<Control>()
                .FirstOrDefault(control => control.Focusable && control.IsEffectivelyVisible && control.IsEffectivelyEnabled)
            : this.GetVisualDescendants().OfType<Border>()
                .FirstOrDefault(border => border.Classes.Contains("dailyRow") && border.IsEffectivelyVisible
                    && ReferenceEquals(border.DataContext, row));
        return target?.Focus() == true;
    }

    /// <summary>After a manual schedule, keyboard focus lands on the newly scheduled row.</summary>
    private void OnRowFocusRequested(TaskId taskId)
        => Dispatcher.UIThread.Post(() =>
        {
            var row = this.GetVisualDescendants()
                .OfType<Border>()
                .FirstOrDefault(border => border.Classes.Contains("dailyRow")
                    && (border.DataContext as DailyRowViewModel)?.TaskId == taskId);
            row?.Focus();
        });

    /// <summary>Reopening a schedule flyout starts from fresh defaults, not stale edits.</summary>
    private void OnScheduleFlyoutOpened(object? sender, EventArgs e)
    {
        if (sender is Flyout { Content: Control { DataContext: ScheduleFlyoutViewModel editor } })
        {
            editor.Reset();
        }
    }

    /// <summary>Every open of a rank flyout reads the trail afresh.</summary>
    private void OnRankFlyoutOpened(object? sender, EventArgs e)
    {
        if (sender is FlyoutBase { Target.DataContext: DailyRowViewModel row })
        {
            row.LoadTrailCommand.Execute(null);
        }
    }

    /// <summary>Closes the hosting flyout after an action button — pure view plumbing.</summary>
    private void OnFlyoutActionClick(object? sender, RoutedEventArgs e)
    {
        // Posted: Button raises Click before it runs its Command, and closing the popup here
        // would detach this content and null the command first. The close lands after it.
        if (sender is Control control
            && control.FindAncestorOfType<FlyoutPresenter>() is { Parent: Popup popup })
        {
            Dispatcher.UIThread.Post(() => popup.IsOpen = false);
        }
    }
}
