using Avalonia.Input;

namespace BeBoosted.Desktop.Platform;

/// <summary>
/// Platform keyboard conventions: Ctrl-based gestures on Windows/Linux, Cmd-based on macOS.
/// </summary>
public interface IKeymapService
{
    KeyModifiers PrimaryModifier { get; }

    /// <summary>Gesture that focuses/expands the chatbot composer.</summary>
    KeyGesture ComposerGesture { get; }

    /// <summary>Gesture that opens and closes the session ledger (Ctrl+Shift+L, ⇧⌘L on macOS).</summary>
    KeyGesture LedgerGesture { get; }

    /// <summary>Gesture that undoes the newest change (Ctrl+Z, ⌘Z on macOS).</summary>
    KeyGesture UndoGesture { get; }

    /// <summary>Human-readable form for shortcut chips, e.g. "Ctrl+J" or "⌘J".</summary>
    string DisplayString(KeyGesture gesture);
}
