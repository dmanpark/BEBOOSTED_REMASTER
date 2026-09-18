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

    private static readonly Breaker Repeats = new();
    private static INoticeSinkBridge? _bridge;

    /// <summary>Set once the shell exists, so the backstop can reach the notice bar.</summary>
    public static void AttachUi(INoticeSinkBridge bridge) => _bridge = bridge;

    public static void Install()
    {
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

        try
        {
            _bridge?.ShowFatal(
                "BeBoosted has to close.",
                $"{error?.Message ?? "An unexpected error occurred."}\n\n"
                + "Your saved work is unaffected. Details are in the log file.");
        }
        catch
        {
            // The window is best effort; the exit is not.
        }

        Environment.Exit(1);
    }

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
            if (error is OutOfMemoryException or AccessViolationException or SEHException)
            {
                return true;
            }

            if (error is SqliteException { SqliteErrorCode: SqliteCorrupt or SqliteNotADb })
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
