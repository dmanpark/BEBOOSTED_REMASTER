using System.Collections.Frozen;

namespace BeBoosted.Application.Projects;

/// <summary>
/// The file types an item mirrored from a folder on this computer may be opened as, from the
/// owner's ruling of 2026-11-13. It is an allowlist because a denylist on Windows can never be
/// complete: anything with a file association can run. A type not on it (a script, a web page
/// or SVG, an archive, a macro-enabled Office file, a name with no extension, anything unknown)
/// is only ever shown in its folder. Compared ignoring case.
/// </summary>
public static class OpenableFolderItems
{
    public static readonly FrozenSet<string> Extensions = new[]
    {
        // Documents
        ".pdf", ".docx", ".doc", ".pptx", ".ppt", ".xlsx", ".xls", ".csv", ".txt", ".md", ".rtf",
        ".odt", ".ods", ".odp", ".tex", ".json", ".xml", ".yaml", ".yml", ".log", ".ipynb",

        // Images
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp",

        // Audio and video
        ".mp3", ".wav", ".m4a", ".mp4", ".mov", ".mkv",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
}
