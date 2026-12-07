using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// A Writing section: its title, its edited line and its Note in the shared note reader, or, in
/// editing mode, a plain editor of the Note's text. The editor saves when it loses focus and on
/// Escape (which also goes back to reading); the view's timer asks for a save every
/// <see cref="WritingSectionViewModel.AutosaveInterval"/>, which saves only while there are changes.
/// </summary>
public partial class WritingSectionView : UserControl
{
    private readonly DispatcherTimer _autosaveTimer;

    public WritingSectionView()
    {
        InitializeComponent();
        _autosaveTimer = new DispatcherTimer { Interval = WritingSectionViewModel.AutosaveInterval };
        _autosaveTimer.Tick += (_, _) => Writing?.SaveOnTick();
        AttachedToVisualTree += (_, _) => _autosaveTimer.Start();
        DetachedFromVisualTree += (_, _) => _autosaveTimer.Stop();

        // Handled events too: the window's Escape key binding marks the key handled before it
        // reaches the editor (a plain handler here never sees it), and Escape in the editor is
        // the editor's.
        WritingEditor.AddHandler(KeyDownEvent, OnEditorKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private WritingSectionViewModel? Writing => DataContext as WritingSectionViewModel;

    /// <summary>Edit puts the caret in the editor; Done saves and goes back to reading.</summary>
    private void OnToggleClick(object? sender, RoutedEventArgs e)
    {
        if (Writing is not { } writing)
        {
            return;
        }

        writing.ToggleEditingCommand.Execute(null);
        if (writing.IsEditing)
        {
            WritingEditor.Focus();
        }
    }

    /// <summary>Escape leaves editing mode keeping the text: it saves as Done does, and stays when the save fails.</summary>
    private void OnEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Writing is { } writing)
        {
            e.Handled = true;
            writing.FinishEditing();
        }
    }

    private void OnEditorLostFocus(object? sender, RoutedEventArgs e) => Writing?.SaveIfDirty();
}
