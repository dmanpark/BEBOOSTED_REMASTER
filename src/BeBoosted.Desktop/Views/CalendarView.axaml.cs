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

        // The undo toast stays for its time (the Calendar's UndoToastTime, 10 seconds); Ctrl+Z
        // keeps working afterwards.
        _undoToastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _undoToastTimer.Tick += (_, _) => EndTheUndoToastsTime();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is CalendarViewModel viewModel)
            {
                viewModel.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(CalendarViewModel.IsUndoToastVisible)
                        && viewModel.IsUndoToastVisible)
                    {
                        StartTheUndoToastsTime(viewModel);
                    }
                };
                StartTheUndoToastsTimeIfItShows();
            }
        };
    }

    /// <summary>Whether the toast's time is running on this view (tests read it, as the failure bar's).</summary>
    internal bool IsUndoToastTimerRunning => _undoToastTimer.IsEnabled;

    /// <summary>The time this view's timer gives the toast.</summary>
    internal TimeSpan UndoToastTimerInterval => _undoToastTimer.Interval;

    /// <summary>
    /// The end of the toast's time: what the timer's tick does. A headless test calls it to end the
    /// time, rather than wait on real time (H7 commit 4).
    /// </summary>
    internal void EndTheUndoToastsTime()
    {
        _undoToastTimer.Stop();
        (DataContext as CalendarViewModel)?.ExpireUndoToast();
    }

    /// <summary>
    /// A toast already up when this view comes (the Calendar left mid-timer, or a change made on
    /// Projects): its full 10 seconds run from now, as they do for a new toast. The section host
    /// builds a new view each time the Calendar is shown, and only a view on screen runs the timer,
    /// so a toast with no view showing it waits for one (final review, item 74).
    /// </summary>
    private void StartTheUndoToastsTimeIfItShows()
    {
        if (VisualRoot is not null && DataContext is CalendarViewModel { IsUndoToastVisible: true } viewModel)
        {
            StartTheUndoToastsTime(viewModel);
        }
    }

    /// <summary>The toast's whole time, from now: the Calendar's <see cref="CalendarViewModel.UndoToastTime"/>.</summary>
    private void StartTheUndoToastsTime(CalendarViewModel viewModel)
    {
        _undoToastTimer.Stop();
        _undoToastTimer.Interval = viewModel.UndoToastTime;
        _undoToastTimer.Start();
    }
}
