namespace BeBoosted.Application.Drive;

/// <summary>Google Drive mime types the sync cares about.</summary>
public static class DriveTypes
{
    public const string Folder = "application/vnd.google-apps.folder";
    public const string Shortcut = "application/vnd.google-apps.shortcut";
    public const string Doc = "application/vnd.google-apps.document";
    public const string Sheet = "application/vnd.google-apps.spreadsheet";
    public const string Slides = "application/vnd.google-apps.presentation";

    public static string LabelFor(string mimeType) => mimeType switch
    {
        Doc => "Google Doc",
        Sheet => "Google Sheet",
        Slides => "Google Slides",
        Folder => "Folder",
        Shortcut => "Shortcut",
        "application/pdf" => "PDF",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document" => "Word document",
        _ => "File",
    };

    /// <summary>The mime type to export a native Google file as for indexing, or null when it is downloaded or skipped.</summary>
    public static string? ExportMimeFor(string mimeType) => mimeType switch
    {
        Doc or Slides => "text/plain",
        Sheet => "text/csv",
        _ => null,
    };
}
