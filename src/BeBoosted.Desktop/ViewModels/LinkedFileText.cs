using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The words a linked File uses for what it mirrors, per kind, so the File, its card and the
/// Desk all say DRIVE or FOLDER the same way. Empty for an ordinary File.
/// </summary>
public static class LinkedFileText
{
    /// <summary>The badge beside a linked File's title.</summary>
    public static string Badge(LinkedSourceKind? kind) => kind switch
    {
        LinkedSourceKind.Drive => "DRIVE",
        LinkedSourceKind.Folder => "FOLDER",
        _ => string.Empty,
    };

    /// <summary>What a screen reader says for the badge.</summary>
    public static string BadgeName(LinkedSourceKind? kind) => kind switch
    {
        LinkedSourceKind.Drive => "Linked to Google Drive",
        LinkedSourceKind.Folder => "Linked to a folder on this computer",
        _ => string.Empty,
    };

    /// <summary>What a screen reader says for Sync now.</summary>
    public static string SyncNowName(LinkedSourceKind? kind) => kind switch
    {
        LinkedSourceKind.Folder => "Sync this File with its folder now",
        _ => "Sync this File with Google Drive now",
    };

    /// <summary>
    /// Where a linked File's contents come from, as the Board's sentences name it:
    /// <c>Drive</c> or <c>the folder</c>.
    /// </summary>
    public static string Source(LinkedSourceKind kind) => kind switch
    {
        LinkedSourceKind.Folder => "the folder",
        _ => "Drive",
    };

    /// <summary>The last sentence of a linked File's delete prompt: its source is never touched.</summary>
    public static string Untouched(LinkedSourceKind? kind) => kind switch
    {
        LinkedSourceKind.Folder => "Nothing in the folder is changed.",
        _ => "Nothing in Google Drive is changed.",
    };
}
