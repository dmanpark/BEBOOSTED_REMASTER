using Avalonia.Controls;
using Avalonia.Threading;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Views;

public partial class CalendarView : UserControl
{
    private readonly DispatcherTimer _nowTimer;
    private readonly DispatcherTimer _undoToastTimer;

    public CalendarView()
    {
        InitializeComponent();
        _nowTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _nowTimer.Tick += (_, _) => (DataContext as CalendarViewModel)?.RefreshNow();
        AttachedToVisualTree += (_, _) =>
        {
            _nowTimer.Start();
            StartTheUndoToastsTimeIfItShows();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _nowTimer.Stop();
            _undoToastTimer!.Stop();
        };

        // The undo toast stays for 10 seconds; Ctrl+Z keeps working afterwards.
        _undoToastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _undoToastTimer.Tick += (_, _) =>
        {
            _undoToastTimer.Stop();
            (DataContext as CalendarViewModel)?.ExpireUndoToast();
        };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is CalendarViewModel viewModel)
            {
                viewModel.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(CalendarViewModel.IsUndoToastVisible)
                        && viewModel.IsUndoToastVisible)
                    {
                        _undoToastTimer.Stop();
                        _undoToastTimer.Start();
                    }
                };
                StartTheUndoToastsTimeIfItShows();
            }
        };
    }

    /// <summary>
    /// A toast already up when this view comes (the Calendar left mid-timer, or a change made on
    /// Projects): its full 10 seconds run from now, as they do for a new toast. The section host
    /// builds a new view each time the Calendar is shown, and only a view on screen runs the timer,
    /// so a toast with no view showing it waits for one (final review, item 74).
    /// </summary>
    private void StartTheUndoToastsTimeIfItShows()
    {
        if (VisualRoot is not null && DataContext is CalendarViewModel { IsUndoToastVisible: true })
        {
            _undoToastTimer.Stop();
            _undoToastTimer.Start();
        }
    }
}
