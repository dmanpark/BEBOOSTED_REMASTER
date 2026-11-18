using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// The wait for a held key's release, after a key-down that acted and took focus away with it (H2b
/// fix round 2, written for the drop's flyout; reused by a ledger row's Undo in H3d's fix round).
/// Until that key comes up its repeats reach nothing: neither the control focus would go to, nor the
/// window's own bindings. Then <c>ended</c> runs, posted, so whatever ended the wait has done its own
/// work first. The wait is never left hanging: if the release does not come (let go while another
/// window had focus, or kept by a popup's own window), it ends at the first other key-down, the
/// first pointer press in the window, or the window's next activation.
/// </summary>
internal static class KeyReleaseWait
{
    /// <summary>Starts waiting for <paramref name="key"/>'s release on <paramref name="top"/>, and on <paramref name="alsoOn"/> when given.</summary>
    /// <param name="alsoOn">Another element keys can go to while the wait lasts (the drop flyout's content, where they go while focus is left on its item).</param>
    public static void Start(TopLevel? top, Key key, Action ended, Interactive? alsoOn = null)
    {
        var window = top as WindowBase;
        var waiting = true;

        // Key bindings are matched from the focused element up before any key event is raised,
        // so marking a repeat handled in OnKey would come after the window's own bindings (a held
        // Escape would close the Horizon or the Inbox). While the wait lasts, this one comes first
        // among them and takes the key's repeats itself.
        var repeats = new KeyBinding { Gesture = new KeyGesture(key), Command = new RelayCommand(() => { }) };

        void Stop()
        {
            if (!waiting)
            {
                return;
            }

            waiting = false;
            top?.KeyBindings.Remove(repeats);
            alsoOn?.RemoveHandler(InputElement.KeyDownEvent, OnKey);
            alsoOn?.RemoveHandler(InputElement.KeyUpEvent, OnKey);
            top?.RemoveHandler(InputElement.KeyDownEvent, OnKey);
            top?.RemoveHandler(InputElement.KeyUpEvent, OnKey);
            top?.RemoveHandler(InputElement.PointerPressedEvent, OnPress);
            if (window is not null)
            {
                window.Activated -= OnActivated;
            }

            // Once the input that ended the wait has done its own work.
            Dispatcher.UIThread.Post(ended);
        }

        void OnKey(object? sender, KeyEventArgs e)
        {
            if (e.RoutedEvent == InputElement.KeyUpEvent ? e.Key == key : e.Key != key)
            {
                Stop();
            }
            else if (e.RoutedEvent == InputElement.KeyDownEvent)
            {
                // A repeat of the held key: handled here, in the tunnel, so it reaches nothing.
                e.Handled = true;
            }
        }

        void OnPress(object? sender, PointerPressedEventArgs e) => Stop();

        void OnActivated(object? sender, EventArgs e) => Stop();

        top?.KeyBindings.Insert(0, repeats);
        alsoOn?.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel, handledEventsToo: true);
        alsoOn?.AddHandler(InputElement.KeyUpEvent, OnKey, RoutingStrategies.Tunnel, handledEventsToo: true);
        top?.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel, handledEventsToo: true);
        top?.AddHandler(InputElement.KeyUpEvent, OnKey, RoutingStrategies.Tunnel, handledEventsToo: true);
        top?.AddHandler(InputElement.PointerPressedEvent, OnPress, RoutingStrategies.Tunnel, handledEventsToo: true);
        if (window is not null)
        {
            window.Activated += OnActivated;
        }
    }

    /// <summary>Whether focus is on nothing a person can use: nothing, the window itself, or an element no longer shown.</summary>
    public static bool FocusIsNowhere(TopLevel? top)
        => top?.FocusManager?.GetFocusedElement() is not Visual focused
            || focused is TopLevel
            || TopLevel.GetTopLevel(focused) is null;
}
