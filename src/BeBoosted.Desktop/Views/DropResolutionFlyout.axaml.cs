using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// The drop's flyout content (H2). The Week surface opens it at the drop point; see
/// <see cref="TimelineSurfaceView"/> for what happens when it closes.
/// </summary>
public partial class DropResolutionFlyout : UserControl
{
    public DropResolutionFlyout()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDownHandler, RoutingStrategies.Tunnel);

        // Escape is Cancel. Key bindings are matched from the focused control up before any key
        // event is raised, so without this one the window's own Escape binding would take the key
        // first and the flyout would stay open.
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Escape), Command = new RelayCommand(Close) });
    }

    /// <summary>Closes the hosting flyout with nothing chosen.</summary>
    private void Close()
    {
        if (this.FindAncestorOfType<FlyoutPresenter>() is { Parent: Popup popup })
        {
            popup.IsOpen = false;
        }
    }

    /// <summary>The items a person can reach now: shown, in order.</summary>
    private List<Button> Items => Choices.Children.OfType<Button>().Where(button => button.IsVisible).ToList();

    /// <summary>
    /// Puts focus on the first item, as a menu opens: Enter chooses it and Escape cancels,
    /// whichever device dropped the session.
    /// </summary>
    internal void FocusFirst()
    {
        if (Items.FirstOrDefault() is { } first)
        {
            first.Focus(NavigationMethod.Directional);
        }
    }

    /// <summary>Up and Down step through the items as Tab and Shift+Tab do, wrapping at the ends.</summary>
    private void OnKeyDownHandler(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down) || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        var items = Items;
        if (items.Count == 0)
        {
            return;
        }

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Button;
        var index = focused is null ? -1 : items.IndexOf(focused);
        var next = e.Key == Key.Down
            ? (index + 1) % items.Count
            : (index <= 0 ? items.Count : index) - 1;
        items[next].Focus(NavigationMethod.Directional);
        e.Handled = true;
    }

    /// <summary>Closes the hosting flyout after an action.</summary>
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
