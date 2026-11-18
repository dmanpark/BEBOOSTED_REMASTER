namespace BeBoosted.Desktop.Tests.Support;

/// <summary>
/// The undo toast's time for a headless UI test. The toast hides when its time runs out on a real
/// dispatcher timer, which a test cannot hold back: on a loaded machine a test that takes longer
/// than the app's 10 seconds sees the toast go mid-test (H7 commit 4). A scene that reads the toast
/// sets <see cref="Held"/> on the Calendar, longer than any test runs; a test about the time itself
/// reads the Calendar view's timer and ends it through the view, never by waiting.
/// </summary>
internal static class UndoToastTimes
{
    /// <summary>Longer than any headless test runs.</summary>
    public static readonly TimeSpan Held = TimeSpan.FromHours(1);
}
