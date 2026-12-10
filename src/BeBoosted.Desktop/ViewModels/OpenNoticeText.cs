namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The words an open or a reveal uses when the file a resource points at is not on disk, so
/// the File's rows (Frame 06), the Desk and the Board's Open source all say it the same way.
/// </summary>
public static class OpenNoticeText
{
    public static string Missing(string title) => $"The stored file for '{title}' is missing from disk.";
}
