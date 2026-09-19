using Microsoft.Data.Sqlite;
using Serilog;

namespace BeBoosted.Desktop;

/// <summary>
/// Shields a background preference write — the last calendar view, a window position, a
/// settings toggle — from crashing the app. This never reports, which fits the ten call
/// sites that reach for it: <see cref="ViewModels.CalendarViewModel"/>,
/// <see cref="Services.WindowStateService"/>, and most of
/// <see cref="ViewModels.SettingsViewModel"/> use it to persist a preference nobody
/// explicitly asked to save and nobody could act on losing, so a log line is enough. That
/// reasoning is deliberately NOT universal: <see cref="ViewModels.SettingsViewModel"/>'s
/// remaining two writes — the "Save API key" and "Remove" buttons — sit behind an explicit
/// user action instead, and report a failure through that view model's own
/// <c>PersistRequestedChange</c> rather than this helper. Do not point a future
/// button-backed write here on the strength of the sentence above; it does not hold for
/// those two. (<see cref="Services.WindowStateService"/> is not a view model and so cannot
/// reach <see cref="ViewModels.GuardedViewModelBase"/> at all, which is the other reason
/// this exists as a free-standing helper rather than a base-class method.) One helper, so
/// the same try/catch is not retyped at each of the ten sites it does cover.
/// </summary>
internal static class PreferenceWriteGuard
{
    /// <summary>Runs a preference write; a <see cref="SqliteException"/> is logged and
    /// otherwise ignored. Anything else — a <see cref="BeBoosted.Domain.DomainException"/>
    /// most of all — is a real bug and is left to propagate rather than swallowed here.</summary>
    public static void BestEffort(Action write)
    {
        try
        {
            write();
        }
        catch (SqliteException error)
        {
            Log.Error(error, "Could not persist a preference");
        }
    }
}
