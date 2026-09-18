using Microsoft.Data.Sqlite;
using Serilog;

namespace BeBoosted.Desktop;

/// <summary>
/// Shields a background preference write — the last calendar view, a window position, a
/// settings toggle — from crashing the app. Unlike <see cref="ViewModels.GuardedViewModelBase"/>,
/// this never reports: a preference is not an action the user asked for and not one they
/// can do anything about, so losing it is a nuisance worth a log line, never a notice
/// worth interrupting them with. Shared across the three places this shape recurs
/// (<see cref="ViewModels.SettingsViewModel"/>, <see cref="ViewModels.CalendarViewModel"/>,
/// <see cref="Services.WindowStateService"/> — the last of which is not a view model and
/// so cannot reach <see cref="ViewModels.GuardedViewModelBase"/> at all) so the same
/// try/catch is not retyped at every call site.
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
