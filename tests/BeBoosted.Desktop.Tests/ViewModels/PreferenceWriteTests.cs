using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Settings;
using BeBoosted.Desktop.Tests.Support;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Task 11: <c>CalendarViewModel.OnViewKindChanged</c>'s write
/// (<c>CalendarViewModel.cs:783</c>) shares <see cref="PreferenceWriteGuard"/> with the
/// ten sites already wrapped in <see cref="SettingsViewModel"/> and with the twelfth,
/// <c>WindowStateService.Save</c> (<c>WindowStateService.cs:174</c>, tested separately in
/// <c>WindowStateServiceTests</c>, since exercising it needs a live <c>Window</c> rather
/// than a view model) — a log-only backstop for a write nobody asked for and nobody can
/// act on if it fails. The two API-key sites are the deliberate exception: they sit
/// behind explicit buttons, so a failure there escalates to the shell's failure bar
/// instead. The two tests below witness both halves of that split through view models
/// this test project can already drive end to end — a calendar write that stays silent,
/// and an API-key write that does not.
/// </summary>
public sealed class PreferenceWriteTests
{
    /// <summary>Delegates to the shared in-memory store; <c>Set</c> throws once while
    /// armed, whichever key the next write happens to touch.</summary>
    private sealed class FailingSettingsStore(InMemorySettingsStore inner) : ISettingsStore
    {
        public Exception? FailNextSetWith { get; set; }

        public string? Get(string key) => inner.Get(key);

        public void Set(string key, string value)
        {
            if (FailNextSetWith is { } error)
            {
                FailNextSetWith = null;
                throw error;
            }

            inner.Set(key, value);
        }

        public void Remove(string key) => inner.Remove(key);
    }

    /// <summary>
    /// <c>CalendarViewModel.OnViewKindChanged</c> (<c>CalendarViewModel.cs:783</c>): a
    /// failed <c>SetLastCalendarView</c> neither throws nor reaches the failure bar —
    /// losing "which calendar view was open" is a nuisance, not something the user
    /// pressed a button for and needs to be told went wrong. <c>Reload()</c> on the next
    /// line has to run whether or not the write succeeded; that this test also asserts
    /// the view actually switched to Week is what confirms it still ran.
    /// </summary>
    [Fact]
    public void ChangingTheCalendarViewWhoseStoreWriteFails_DoesNotThrowOrReport()
    {
        var store = new FailingSettingsStore(new InMemorySettingsStore());
        var shell = TestShell.Create(store: store);
        store.FailNextSetWith = new SqliteException("database is locked", 5);

        var exception = Record.Exception(() => shell.Calendar.ViewKind = CalendarViewKind.Week);

        Assert.Null(exception);
        Assert.False(shell.Failures.HasMessage);
        Assert.Equal(CalendarViewKind.Week, shell.Calendar.ViewKind);
    }

    /// <summary>
    /// <c>SettingsViewModel.SaveApiKey</c> (<c>SettingsViewModel.cs:229</c>, via its
    /// <c>PersistRequestedChange</c> helper): the opposite polarity from
    /// <see cref="ChangingTheCalendarViewWhoseStoreWriteFails_DoesNotThrowOrReport"/>. A
    /// user who presses "Save API key" and sees nothing has been misled into believing
    /// the key is stored, so a failed write here reaches the failure bar instead of only
    /// the log. The key is an obviously fake placeholder, never a real credential, and
    /// the assertions never inspect the caught exception's own message — matching the
    /// production code's own care not to echo it back. The entry box is also pinned as
    /// still holding that same placeholder: <c>SaveApiKey</c> only clears it after a
    /// successful write, and that is the difference between a user who can retry and one
    /// whose typed key silently vanished.
    /// </summary>
    [Fact]
    public void SavingAnApiKeyWhoseStoreWriteFails_DoesNotThrowButDoesReport()
    {
        const string fakeKey = "sk-test-not-a-real-key";
        var store = new FailingSettingsStore(new InMemorySettingsStore());
        var shell = TestShell.Create(store: store);
        shell.Settings.ApiKeyEntry = fakeKey;
        store.FailNextSetWith = new SqliteException("database is locked", 5);

        var exception = Record.Exception(() => shell.Settings.SaveApiKeyCommand.Execute(null));

        Assert.Null(exception);
        Assert.True(shell.Failures.HasMessage);
        Assert.False(shell.Settings.HasSavedKey);
        Assert.Equal(fakeKey, shell.Settings.ApiKeyEntry);
    }
}
