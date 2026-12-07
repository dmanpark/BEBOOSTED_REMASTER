using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// A Writing section: its title, its edited line and its Note in the shared note reader, or, in
/// editing mode, a plain editor of the Note's text. The editor saves when it loses focus; Escape
/// is the shell's, which saves and goes back to reading as Done does. While the editor is open,
/// the view's timer asks for a save every <see cref="WritingSectionViewModel.AutosaveInterval"/>,
/// which saves only while there are changes.
/// </summary>
public partial class WritingSectionView : UserControl
{
    private readonly DispatcherTimer _autosaveTimer;
    private WritingSectionViewModel? _watched;
    private bool _attached;

    public WritingSectionView()
    {
        InitializeComponent();
        _autosaveTimer = new DispatcherTimer { Interval = WritingSectionViewModel.AutosaveInterval };
        _autosaveTimer.Tick += (_, _) => Writing?.SaveOnTick();
        AttachedToVisualTree += (_, _) =>
        {
            _attached = true;
            SyncAutosave();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _attached = false;
            SyncAutosave();
        };
        DataContextChanged += (_, _) => Watch(Writing);
    }

    private WritingSectionViewModel? Writing => DataContext as WritingSectionViewModel;

    /// <summary>Whether the autosave timer is ticking: only while the editor is open.</summary>
    internal bool IsAutosaveRunning => _autosaveTimer.IsEnabled;

    /// <summary>Follows the shown section's editing mode, so the timer starts and stops with it.</summary>
    private void Watch(WritingSectionViewModel? writing)
    {
        if (_watched is not null)
        {
            _watched.PropertyChanged -= OnWritingPropertyChanged;
        }

        _watched = writing;
        if (writing is not null)
        {
            writing.PropertyChanged += OnWritingPropertyChanged;
        }

        SyncAutosave();
    }

    private void OnWritingPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WritingSectionViewModel.IsEditing))
        {
            SyncAutosave();
        }
    }

    /// <summary>Runs the timer only while this view is on screen and its section is being edited.</summary>
    private void SyncAutosave()
    {
        if (_attached && _watched is { IsEditing: true })
        {
            _autosaveTimer.Start();
        }
        else
        {
            _autosaveTimer.Stop();
        }
    }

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

    private void OnEditorLostFocus(object? sender, RoutedEventArgs e) => Writing?.SaveIfDirty();
}
