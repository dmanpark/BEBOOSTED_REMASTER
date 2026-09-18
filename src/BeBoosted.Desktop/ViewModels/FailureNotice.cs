using CommunityToolkit.Mvvm.ComponentModel;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The app's one transient failure message. It is its own object rather than part of
/// ShellViewModel because the shell's constructor already receives every view model
/// that reports into this — making the shell the sink would be a dependency cycle.
/// </summary>
public sealed partial class FailureNotice : ObservableObject, INoticeSink
{
    /// <summary>How long a message stays before it fades.</summary>
    public const double DisplaySeconds = 8;

    private DateTimeOffset _shownAt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; private set; }

    public bool HasMessage => Message is not null;

    /// <summary>
    /// The sink entry point. Uses the caller's clock so expiry is testable without a
    /// timer; the shell's tick supplies the real one.
    /// </summary>
    public void Report(string message) => Report(message, DateTimeOffset.Now);

    internal void Report(string message, DateTimeOffset now)
    {
        // The timer restarts either way: a problem that is still happening should not
        // fade on the original schedule. Assigning an identical string raises no
        // PropertyChanged, so a repeat does not announce itself a second time.
        _shownAt = now;
        Message = message;
    }

    /// <summary>Clears the message once its window has passed.</summary>
    public void Tick(DateTimeOffset now)
    {
        if (Message is not null && (now - _shownAt).TotalSeconds > DisplaySeconds)
        {
            Message = null;
        }
    }

    /// <summary>Drops the message now — navigation, or the user moving on.</summary>
    public void Clear() => Message = null;
}
