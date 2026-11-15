using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// The date and time fields of one surface (an editor card, the schedule flyout) and the keys
/// their open pickers keep. Escape while one of the pickers is open closes it and puts focus back
/// on its field, and goes no further; with none open it does nothing, and Escape goes on as
/// before. A Tab from inside an open picker belongs to the picker, never to the surface's own
/// Tab cycle.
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
        foreach (var field in fields)
        {
            field.TemplateApplied += OnTemplateApplied;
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
