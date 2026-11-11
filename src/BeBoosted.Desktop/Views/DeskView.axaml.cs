using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// The Desk overlay. Focus in and back out is the window's (it knows the invoking row);
/// this view places the now-dot on its ruled strip and closes its outcome flyout.
/// </summary>
public partial class DeskView : UserControl
{
    private DeskViewModel? _watched;

    public DeskView()
    {
        InitializeComponent();
        Strip.SizeChanged += (_, _) => PlaceNowDot();
        DataContextChanged += (_, _) =>
        {
            if (_watched is not null)
            {
                _watched.PropertyChanged -= OnDeskPropertyChanged;
            }

            _watched = DataContext as DeskViewModel;
            if (_watched is not null)
            {
                _watched.PropertyChanged += OnDeskPropertyChanged;
            }

            PlaceNowDot();
        };
    }

    private void OnDeskPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeskViewModel.NowFraction) or nameof(DeskViewModel.NowText))
        {
            PlaceNowDot();
        }
    }

    /// <summary>The dot's centre at NowFraction of the strip; its time label centred beneath, kept inside.</summary>
    private void PlaceNowDot()
    {
        var width = Strip.Bounds.Width;
        var x = (_watched?.NowFraction ?? 0) * width;
        Canvas.SetLeft(NowDot, x - (NowDot.Width / 2));
        NowLabel.Measure(Avalonia.Size.Infinity);
        var labelWidth = NowLabel.DesiredSize.Width;
        Canvas.SetLeft(NowLabel, Math.Clamp(x - (labelWidth / 2), 0, Math.Max(0, width - labelWidth)));
    }

    /// <summary>Closes the hosting flyout after an outcome, as the rows' flyouts do.</summary>
    private void OnFlyoutActionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control control
            && control.FindAncestorOfType<FlyoutPresenter>() is { Parent: Popup popup })
        {
            popup.IsOpen = false;
        }
    }
}
