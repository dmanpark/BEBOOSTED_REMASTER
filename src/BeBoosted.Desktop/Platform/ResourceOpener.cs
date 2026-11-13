using System.Collections.Frozen;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Platform;

/// <summary>What an attempt to open or reveal a resource came to.</summary>
public enum OpenOutcome
{
    /// <summary>The platform was asked to open or reveal it.</summary>
    Launched,

    /// <summary>The resource has nothing to launch (a note; a link has nothing to reveal).</summary>
    NothingToOpen,

    /// <summary>The file it points at is not on disk; nothing was launched.</summary>
    Missing,

    /// <summary>An executable in a mirrored folder: never opened, only shown in its folder.</summary>
    Refused,

    /// <summary>The platform threw while launching a local file; <see cref="OpenResult.FailureMessage"/> says why.</summary>
    Failed,
}

/// <summary>The outcome of one open or reveal, with the platform's message when it failed.</summary>
public readonly record struct OpenResult(OpenOutcome Outcome, string? FailureMessage = null);

/// <summary>
/// The one place a <see cref="Resource"/> becomes a launch. A folder item's
/// <see cref="Resource.Url"/> is an absolute local path, so it goes to
/// <see cref="IFileRevealService.OpenFile"/> and never to <see cref="IFileRevealService.OpenUrl"/>
/// (which would put <c>https://</c> in front of it), and an executable one is never opened.
/// Every other resource opens exactly as it always did: a link (Drive items included) through
/// its URL, a stored document or image through its stored path, a note not at all.
/// </summary>
public sealed class ResourceOpener(IFileRevealService reveal)
{
    /// <summary>
    /// Extensions a mirrored folder item is never opened with, compared exactly, ignoring case:
    /// programs and scripts, shortcuts, and installers. Imports are already limited to the
    /// supported types; a mirror lists whatever the folder holds.
    /// </summary>
    internal static readonly FrozenSet<string> ExecutableExtensions = new[]
    {
        ".exe", ".msi", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".wsf", ".scr", ".com", ".lnk",
        ".hta", ".cpl", ".pif", ".jse", ".vbe", ".wsh", ".msp", ".reg", ".url", ".appref-ms",
        ".application", ".jar", ".msc", ".scf", ".settingcontent-ms",
        ".msix", ".msixbundle", ".appx", ".appxbundle", ".appinstaller",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the resource has an Open action, judged from its stored relative path alone: false
    /// for a note and for an executable folder item. A caller that has resolved the stored path
    /// asks <see cref="CanOpen(Resource, string?)"/> instead.
    /// </summary>
    public bool CanOpen(Resource resource) => CanOpen(resource, resource.StoredPath);

    /// <summary>
    /// Whether the resource has a Show in folder action, judged from its stored relative path
    /// alone: a folder item or a stored file.
    /// </summary>
    public bool CanReveal(Resource resource) => CanReveal(resource, resource.StoredPath);

    /// <summary>
    /// Whether <see cref="Open"/> would launch something, read from the same path it opens: a
    /// folder item's own path unless it is an executable, a link's URL, or the resolved stored
    /// path. Never true for a note, nor for a stored file whose path did not resolve.
    /// </summary>
    public bool CanOpen(Resource resource, string? storedAbsolutePath) => resource switch
    {
        { Kind: ResourceKind.Note } => false,
        { Folder: not null } => !IsExecutableFolderItem(resource) && resource.Url is not null,
        { Kind: ResourceKind.Link } => resource.Url is not null,
        _ => storedAbsolutePath is not null,
    };

    /// <summary>Whether <see cref="Reveal"/> would show something, read from the same path it reveals.</summary>
    public bool CanReveal(Resource resource, string? storedAbsolutePath)
        => RevealPath(resource, storedAbsolutePath) is not null;

    public OpenResult Open(Resource resource, string? storedAbsolutePath)
    {
        if (resource.Folder is not null)
        {
            if (IsExecutableFolderItem(resource))
            {
                return new OpenResult(OpenOutcome.Refused);
            }

            return resource.Url is { } path
                ? LaunchLocal(path, reveal.OpenFile)
                : new OpenResult(OpenOutcome.NothingToOpen);
        }

        if (resource.Kind == ResourceKind.Link && resource.Url is { } url)
        {
            reveal.OpenUrl(url);
            return new OpenResult(OpenOutcome.Launched);
        }

        return storedAbsolutePath is { } stored
            ? LaunchLocal(stored, reveal.OpenFile)
            : new OpenResult(OpenOutcome.NothingToOpen);
    }

    public OpenResult Reveal(Resource resource, string? storedAbsolutePath)
    {
        var path = RevealPath(resource, storedAbsolutePath);
        return path is not null
            ? LaunchLocal(path, reveal.RevealInFolder)
            : new OpenResult(OpenOutcome.NothingToOpen);
    }

    /// <summary>A folder item reveals its own path; anything else its resolved stored path.</summary>
    private static string? RevealPath(Resource resource, string? storedAbsolutePath)
        => resource.Folder is not null ? resource.Url : storedAbsolutePath;

    /// <summary>
    /// A folder item whose name ends in an executable extension, or names a stream. Windows
    /// ignores trailing dots and spaces in a file name, so they do not hide one; a file name
    /// cannot hold <c>:</c>, so one there names a stream (<c>a.exe::$DATA</c> is <c>a.exe</c>
    /// itself) whose suffix would hide the extension.
    /// </summary>
    private static bool IsExecutableFolderItem(Resource resource)
        => resource.Folder is { } folder
            && (IsExecutable(folder.RelativePath) || (resource.Url is { } url && IsExecutable(url)));

    private static bool IsExecutable(string path)
        => ExecutableExtensions.Contains(Path.GetExtension(path.TrimEnd('.', ' '))) || NamesAStream(path);

    private static bool NamesAStream(string path) => Path.GetFileName(path).Contains(':');

    /// <summary>Never hands a dead path to the shell — that throws out of the command.</summary>
    private static OpenResult LaunchLocal(string path, Action<string> launch)
    {
        if (!File.Exists(path))
        {
            return new OpenResult(OpenOutcome.Missing);
        }

        try
        {
            launch(path);
            return new OpenResult(OpenOutcome.Launched);
        }
        catch (Exception exception) when (exception
            is System.ComponentModel.Win32Exception
            or IOException
            or InvalidOperationException
            or PlatformNotSupportedException)
        {
            return new OpenResult(OpenOutcome.Failed, exception.Message);
        }
    }
}
