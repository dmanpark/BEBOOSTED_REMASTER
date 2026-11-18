using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// The date and time fields of one surface (an editor card, the schedule flyout) and the keys
/// their open pickers keep. A key that opens a picker puts focus in its first column, so the
/// arrows work at once. Escape while one of the pickers is open closes it and puts focus back
/// on its field, and goes no further; with none open it does nothing, and Escape goes on as
/// before. A Tab from inside an open picker belongs to the picker, never to the surface's own
/// Tab cycle. A picker closes when focus leaves both its field and the picker.
/// </summary>
internal sealed class PickerFields
{
    private readonly Dictionary<TemplatedControl, (Button Button, Popup Popup)> _parts = [];
    private readonly RelayCommand _closeOpenPicker;

    /// <summary>
    /// Escape is a key binding, on <paramref name="host"/> and on each picker's content, not a
    /// key handler. Key bindings are matched from the focused element up before the key event is
    /// raised, so the window's Escape binding (an editor's own Escape, the shell's) would take the
    /// key first: from the field, and from inside a picker wherever its popup is drawn in the
    /// window. These bindings sit below that one on both paths.
    /// </summary>
    public PickerFields(InputElement host, IEnumerable<TemplatedControl> fields)
    {
        _closeOpenPicker = new RelayCommand(CloseOpenPicker, () => OpenField() is not null);
        host.KeyBindings.Add(EscapeClosesOpenPicker());
        // A field's own button clicks on Enter as the key goes down and on Space as it comes up,
        // and marks the key handled; these run after it.
        host.AddHandler(
            InputElement.KeyDownEvent, (_, e) => FocusInAfterKeyOpen(e, Key.Enter), RoutingStrategies.Bubble, handledEventsToo: true);
        host.AddHandler(
            InputElement.KeyUpEvent, (_, e) => FocusInAfterKeyOpen(e, Key.Space), RoutingStrategies.Bubble, handledEventsToo: true);
        foreach (var field in fields)
        {
            field.TemplateApplied += OnTemplateApplied;
            // Focus leaving the picker's own content comes here too, through its popup.
            field.AddHandler(InputElement.LostFocusEvent, OnFocusLeaving, handledEventsToo: true);
        }
    }

    /// <summary>The field's button and popup, kept from its template, when <paramref name="source"/> is one of the fields.</summary>
    public bool TryGetParts(object? source, out (Button Button, Popup Popup) parts)
    {
        if (source is TemplatedControl field && _parts.TryGetValue(field, out parts))
        {
            return true;
        }

        parts = default;
        return false;
    }

    /// <summary>
    /// Whether a Tab comes from inside an open picker, where it is the picker's own, so the
    /// surface's Tab cycle leaves the key alone. The picker's own Tab moves on a column but
    /// ignores Shift, so a Shift+Tab is taken here instead and moves back one stop, inside the
    /// picker (its Tab navigation cycles).
    /// </summary>
    public bool TabStaysInOpenPicker(KeyEventArgs e)
    {
        if (e.Key != Key.Tab || OpenField() is not { } field
            || _parts[field].Popup.Child is not Visual content
            || e.Source is not InputElement source || !IsWithin(content, source))
        {
            return false;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && StopBefore(content, source) is { } previous)
        {
            previous.Focus(NavigationMethod.Tab, e.KeyModifiers);
            e.Handled = true;
        }

        return true;
    }

    /// <summary>
    /// Focus goes to the open picker's first column, where the picker's own initial focus means it
    /// to be but does not always land, so the picker's keys work at once: the arrows, Enter to take
    /// the value, Escape to close it. A column that cannot take focus yet takes it after layout.
    /// </summary>
    public static void FocusFirstColumn(Popup popup)
    {
        if (popup is not { IsOpen: true, Child: Visual content } || FirstColumn(content) is not { } column
            || column.Focus())
        {
            return;
        }

        EventHandler? onLayout = null;
        onLayout = (_, _) =>
        {
            column.LayoutUpdated -= onLayout;
            column.Focus();
        };
        column.LayoutUpdated += onLayout;
    }

    /// <summary>The picker's leftmost column (the month or the hour, in en-US), as its own initial focus picks it.</summary>
    private static DateTimePickerPanel? FirstColumn(Visual content)
        => content.GetVisualDescendants().OfType<DateTimePickerPanel>()
            .Where(column => column.IsEffectivelyVisible)
            .MinBy(column => column.TranslatePoint(default, content)?.X ?? double.MaxValue);

    /// <summary>
    /// After a field's own button opened its picker from the keyboard, focus goes into the
    /// picker, as it does after the session editor opens one; otherwise it stays on the button
    /// and the arrows reach no column. A click never comes here: a mouse-open stays as it is.
    /// </summary>
    private void FocusInAfterKeyOpen(KeyEventArgs e, Key key)
    {
        if (e.Key != key || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        foreach (var (button, popup) in _parts.Values)
        {
            if (ReferenceEquals(e.Source, button) && popup.IsOpen)
            {
                FocusFirstColumn(popup);
                return;
            }
        }
    }

    /// <summary>
    /// A picker closes when keyboard focus leaves both its field and the picker, for example on a
    /// Tab from the field after a click opened it; the picker's own light dismiss closes it only on
    /// a click outside or when the window loses focus. Focus moving from the field into its picker,
    /// or between the picker's columns, leaves it open.
    /// </summary>
    private void OnFocusLeaving(object? sender, FocusChangedEventArgs e)
    {
        if (sender is not TemplatedControl field || !_parts.TryGetValue(field, out var parts)
            || !parts.Popup.IsOpen
            || (e.NewFocusedElement is Visual next
                && (IsWithin(field, next) || (parts.Popup.Child is Visual content && IsWithin(content, next)))))
        {
            return;
        }

        parts.Popup.Close();
    }

    private static bool IsWithin(Visual content, Visual visual)
        => visual == content || content.IsVisualAncestorOf(visual);

    /// <summary>
    /// The stop before <paramref name="current"/> in the picker's own Tab order: its focusable
    /// parts in tree order, which its Tab walks forward, wrapping round as its Tab does.
    /// </summary>
    private static InputElement? StopBefore(Visual content, InputElement current)
    {
        var stops = content.GetVisualDescendants().OfType<InputElement>()
            .Where(stop => stop.Focusable && stop.IsEffectivelyVisible && stop.IsEffectivelyEnabled
                && KeyboardNavigation.GetIsTabStop(stop))
            .ToList();
        var index = stops.IndexOf(current);
        return index < 0 || stops.Count < 2 ? null : stops[(index - 1 + stops.Count) % stops.Count];
    }

    /// <summary>A field's button and popup, kept from its template; its picker's content gets the Escape binding.</summary>
    private void OnTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        if (sender is not TemplatedControl field)
        {
            return;
        }

        if (e.NameScope.Find<Button>("PART_FlyoutButton") is not { } button
            || e.NameScope.Find<Popup>("PART_Popup") is not { } popup)
        {
            _parts.Remove(field);
            return;
        }

        _parts[field] = (button, popup);
        if (popup.Child is InputElement content)
        {
            content.KeyBindings.Add(EscapeClosesOpenPicker());
        }
    }

    private KeyBinding EscapeClosesOpenPicker()
        => new() { Gesture = new KeyGesture(Key.Escape), Command = _closeOpenPicker };

    private TemplatedControl? OpenField()
    {
        foreach (var (field, parts) in _parts)
        {
            if (parts.Popup.IsOpen)
            {
                return field;
            }
        }

        return null;
    }

    /// <summary>
    /// The picker's own dismissal: close, then focus the field. A field that is not a Tab stop
    /// itself (the whole-task editor's, the flyout's) gives focus to its button, its Tab stop.
    /// </summary>
    private void CloseOpenPicker()
    {
        if (OpenField() is { } field && _parts.TryGetValue(field, out var parts))
        {
            parts.Popup.Close();
            EditorTabCycle.FocusEntry(field);
        }
    }
}
