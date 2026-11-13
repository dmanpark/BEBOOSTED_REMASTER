using System.Collections.Frozen;

namespace BeBoosted.Application.Projects;

/// <summary>
/// The file types an item mirrored from a folder on this computer may be opened as, from the
/// owner's rulings of 2026-11-13. It is an allowlist because a denylist on Windows can never be
/// complete: anything with a file association can run. A type not on it (a script, a web page
/// or SVG, an archive, a macro-enabled Office file, a name with no extension, anything unknown)
/// is only ever shown in its folder. Compared ignoring case.
/// </summary>
public static class OpenableFolderItems
{
    /// <summary>
    /// The 29 types. <c>.xml</c>, <c>.doc</c>, <c>.xls</c> and <c>.ppt</c> are off it by the
    /// owner's second ruling: <c>.xml</c> is the <c>.html</c> case under another extension, and
    /// students almost never open one by hand; <c>.doc</c>, <c>.xls</c> and <c>.ppt</c> can carry
    /// macros just as <c>.docm</c> can, and a list that admits one and refuses the other has no
    /// principle behind it. The cost is an extra double-click in Explorer for old lecture slides;
    /// there is no "open anyway".
    /// </summary>
    public static readonly FrozenSet<string> Extensions = new[]
    {
        // Documents
        ".pdf", ".docx", ".pptx", ".xlsx", ".csv", ".txt", ".md", ".rtf",
        ".odt", ".ods", ".odp", ".tex", ".json", ".yaml", ".yml", ".log", ".ipynb",

        // Images
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp",

        // Audio and video
        ".mp3", ".wav", ".m4a", ".mp4", ".mov", ".mkv",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
}
