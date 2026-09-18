using System.Runtime.InteropServices;
using Avalonia.Threading;
using Microsoft.Data.Sqlite;
using Serilog;

namespace BeBoosted.Desktop;

/// <summary>
/// The net under everything. Without it an unguarded call site kills the process with
/// no dialog and no line in the log — the failure that leaves a user nothing to report
/// and a developer nothing to read.
/// </summary>
public static class FailureBackstop
{
    private const int SqliteCorrupt = 11;
    private const int SqliteNotADb = 26;

    /// <summary>How long the exit watchdog gives Environment.Exit before giving up on it.</summary>
    private static readonly TimeSpan ExitWatchdogTimeout = TimeSpan.FromSeconds(5);

    private static readonly Breaker Repeats = new();

    // Read from arbitrary threads (the AppDomain hook can fire on any of them) and
    // written once from the UI thread once the shell exists; volatile so a reader on
    // another thread cannot see a stale null after AttachUi has already run.
    private static volatile INoticeSinkBridge? _bridge;

    private static bool _installed;

    /// <summary>Set once the shell exists, so the backstop can reach the notice bar.</summary>
    public static void AttachUi(INoticeSinkBridge bridge) => _bridge = bridge;

    public static void Install()
    {
        // A second call would double every handler below, including a doubled Fatal.
        // Only ever called once today (Program.Main), but the guard is one line and
        // removes the foot-gun for whoever touches this next.
        if (_installed)
        {
            return;
        }

        _installed = true;

        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log.Error(e.Exception, "Unhandled exception on the UI thread");

            if (Repeats.MustStop(e.Exception, DateTimeOffset.Now))
            {
                Fatal(e.Exception);
                return;
            }

            // Best effort: Handled keeps the process running, it does not make the
            // interrupted operation's state coherent.
            _bridge?.Report(
                "Something went wrong and the last action may not have been saved. "
                + "Settings → About shows where the log file is.");
            e.Handled = true;
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            // Log and mark observed. SetObserved prevents escalation; it does not
            // resume the abandoned task, and by now there is no user action to attribute
            // this to and nothing to refresh — so no notice.
            Log.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            // Cannot be marked handled. Log and terminate; the window is a courtesy.
            Fatal(e.ExceptionObject as Exception);
        };
    }

    /// <summary>
    /// Logging and termination are the reliable path. This handler can run before
    /// Log.Logger is assigned — where the call is silently dropped into Serilog's
    /// no-op default — and on a thread that cannot show a window at all. So both are
    /// attempted and neither is allowed to prevent the exit.
    /// </summary>
    private static void Fatal(Exception? error)
    {
        try
        {
            Log.Fatal(error, "Fatal: the app cannot safely continue");
            Log.CloseAndFlush();
        }
        catch
        {
            // Nothing useful to do if logging itself is what is broken.
        }

        // Environment.Exit below is this file's "reliable path" in name only unless it
        // is actually reliable: a scratch Avalonia 12.1.1 app matching this exact shape
        // — show a window, then call Environment.Exit(1) — hung 3/3 runs (killed at
        // 25s/45s) whenever that window was the process's *first* window, and exited in
        // about a second whenever a main window already existed, or when the window
        // attempt was rigged to throw instead of showing. So the hang is caused by Exit
        // itself unwinding after a successful first Show(), not by anything on the
        // exception path. AttachUi is wired in App.axaml.cs only after desktop.MainWindow
        // is assigned, which keeps a first-window StartupErrorWindow out of every normal
        // run — but it does not exclude it *by construction*: an exception between that
        // assignment and Avalonia actually showing the real window would still land here
        // with no window ever shown yet, and ShowFatal's window would be the first one.
        // A watchdog is what actually makes termination unconditional, independently of
        // whether AttachUi happened to run first — Exit's own return is no longer load
        // bearing for the process actually ending.
        StartExitWatchdog();

        try
        {
            _bridge?.ShowFatal("BeBoosted has to close.", FatalDetail(error));
        }
        catch
        {
            // The window is best effort; the exit is not.
        }

        Environment.Exit(1);
    }

    /// <summary>
    /// FailFast bypasses finalizers and ProcessExit handlers entirely — unlike Exit, it
    /// cannot itself hang on the same thing that may be hanging Exit. Started before the
    /// window attempt, per the empirical finding in <see cref="Fatal"/>, so a wedged
    /// Show() is covered too, not just a wedged Exit called after it returns.
    /// </summary>
    private static void StartExitWatchdog()
    {
        var watchdog = new Thread(() =>
        {
            Thread.Sleep(ExitWatchdogTimeout);
            Environment.FailFast("FailureBackstop: Environment.Exit did not return within the watchdog timeout.");
        })
        {
            IsBackground = true,
            Name = "FailureBackstop.ExitWatchdog",
        };
        watchdog.Start();
    }

    /// <summary>
    /// "Your saved work is unaffected" is exactly the claim this design refuses to make
    /// everywhere else — a SqliteException leaves GuardedViewModelBase saying the screen
    /// may be stale, not that things are fine. It is true for an ordinary repeat trip
    /// (the loop is what's unsafe, not the exception itself), but not for a known
    /// corrupted-state condition, where nothing about earlier saved work is knowable.
    /// </summary>
    internal static string FatalDetail(Exception? error) => IsKnownCorruption(error)
        ? $"{error!.Message}\n\n"
            + "Whether work saved before this point is intact cannot be guaranteed. "
            + "Details are in the log file."
        : $"{error?.Message ?? "An unexpected error occurred."}\n\n"
            + "Your saved work is unaffected. Details are in the log file.";

    /// <summary>
    /// The two conditions under which continuing is not just risky but unknowable:
    /// shared between <see cref="Breaker.MustStop"/>, which must stop the app for these
    /// regardless of repeat count, and <see cref="FatalDetail"/>, which must not promise
    /// saved work is fine when it cannot know that.
    /// </summary>
    private static bool IsKnownCorruption(Exception? error) => error switch
    {
        OutOfMemoryException or AccessViolationException or SEHException => true,
        SqliteException { SqliteErrorCode: SqliteCorrupt or SqliteNotADb } => true,
        _ => false,
    };

    /// <summary>Lets the backstop reach the UI without depending on a view model.</summary>
    public interface INoticeSinkBridge
    {
        void Report(string message);

        void ShowFatal(string title, string detail);
    }

    /// <summary>
    /// The rule that turns "keep running" from optimistic into safe: the dangerous case
    /// is not one bad exception, it is the same one forever.
    /// </summary>
    internal sealed class Breaker
    {
        private const int Limit = 3;
        private static readonly TimeSpan Window = TimeSpan.FromSeconds(30);

        private readonly List<(Type Kind, DateTimeOffset At)> _seen = [];

        public bool MustStop(Exception error, DateTimeOffset now)
        {
            if (IsKnownCorruption(error))
            {
                return true;
            }

            _seen.RemoveAll(entry => now - entry.At > Window);
            var kind = error.GetType();
            var repeats = _seen.Count(entry => entry.Kind == kind);
            _seen.Add((kind, now));

            return repeats >= Limit;
        }
    }
}
