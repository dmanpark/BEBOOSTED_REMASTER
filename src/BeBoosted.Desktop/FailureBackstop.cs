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

    /// <summary>
    /// What the user reads when the dispatcher hook continues past an exception. A
    /// constant so it has a subject a test can hold: this is a message about where to
    /// look, and it has to name somewhere that actually holds what it promises.
    ///
    /// It used to say "About shows where the log file is". About renders VERSION and DATA
    /// LOCATION only (SettingsView.axaml), so this is <see cref="ViewModels.GuardedViewModelBase"/>'s
    /// wording instead — the same panel, described as what it actually contains, with the
    /// one extra hop the user has to make spelled out.
    /// </summary>
    internal const string ContinueNotice =
        "Something went wrong and the last action may not have been saved. "
        + "Settings → About shows your data folder; the log is in its logs subfolder.";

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
            _bridge?.Report(ContinueNotice);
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
        // is actually reliable: measured against this exact shape (Avalonia 12.1.1, show
        // a window, then call Environment.Exit(1)) across 73 trials, Exit hangs
        // intermittently — roughly 20-30% of runs — and this is NOT confined to a
        // first-shown window: it happened in both window configurations measured,
        // including with a main window already present (3 of 12 such runs hung, at a
        // similar rate to the first-window case). So AttachUi's placement in App.axaml.cs
        // (after desktop.MainWindow is assigned) narrows when a first-window
        // StartupErrorWindow can occur, but it does not make Exit itself reliable, and
        // window configuration does not explain or bound this hang either way. A
        // watchdog is what actually makes termination unconditional — see
        // StartExitWatchdog for what "unconditional" costs in practice.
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
    /// Started before the window attempt, per the measurement in <see cref="Fatal"/>, so
    /// a wedged Show() is covered too, not just a wedged Exit called after it returns.
    ///
    /// FailFast is not itself immune to the hang the way it might sound: heartbeat
    /// instrumentation confirmed this thread is never suspended and calls FailFast right
    /// on schedule (+5.2s) even against a wedged process — but FailFast then blocks
    /// behind Windows Error Reporting's own crash-report generation, and the process
    /// does not actually die until roughly 26-31s in (exit code 0x80131623), not
    /// promptly. What this guarantees is "always terminates, eventually" — turning
    /// Exit's "may never return" into a bounded wait — not "terminates quickly".
    /// Shortening the timeout would not close that gap: most of it is the WER tail that
    /// runs after FailFast is already called, not time spent waiting to call it.
    ///
    /// The termination itself leaves no trace in this app's own log: Log.CloseAndFlush
    /// has already run by the time FailFast fires, so nothing reaches the Serilog file.
    /// The record instead lands in Windows' own Application event log, as a ".NET
    /// Runtime" source, event id 1025, carrying this method's message verbatim — that is
    /// where to look (Event Viewer), not the app's log file, if BeBoosted appears to hang
    /// and then vanish rather than exit visibly.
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
    /// may be stale, not that things are fine. It is true for an ordinary repeat trip of
    /// some non-storage exception (the loop is what's unsafe, not the exception itself),
    /// but not for a known corrupted-state condition, where nothing about earlier saved
    /// work is knowable.
    ///
    /// Nor for a storage failure that is not corruption. SQLITE_IOERR and SQLITE_FULL are
    /// deliberately kept out of the corruption set so the app may continue — which means
    /// four of one in thirty seconds trip the breaker and arrive here. The spec refuses
    /// the reassurance for exactly those: "This design does not assert that the file on
    /// disk is intact: SQLITE_IOERR means an operating-system I/O operation failed, and
    /// what that implies depends on which operation failed." So that arm says what is
    /// known and claims nothing about the file.
    /// </summary>
    internal static string FatalDetail(Exception? error) => error switch
    {
        _ when IsKnownCorruption(error) => $"{error!.Message}\n\n"
            + "Whether work saved before this point is intact cannot be guaranteed. "
            + "Details are in the log file.",
        SqliteException => $"{error!.Message}\n\n"
            + "Storage is what failed, so what did and did not reach the disk is not "
            + "something this app can tell you. Details are in the log file.",
        _ => $"{error?.Message ?? "An unexpected error occurred."}\n\n"
            + "Your saved work is unaffected. Details are in the log file.",
    };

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
