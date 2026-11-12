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
    /// Extensions a mirrored folder item is never opened with, compared ignoring case. Imports
    /// are already limited to the supported types; a mirror lists whatever the folder holds.
    /// </summary>
    internal static readonly FrozenSet<string> ExecutableExtensions = new[]
    {
        ".exe", ".msi", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".wsf", ".scr", ".com", ".lnk",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the resource has an Open action: false for a note and for an executable folder item.</summary>
    public bool CanOpen(Resource resource)
        => resource.Kind != ResourceKind.Note && !IsExecutableFolderItem(resource);

    /// <summary>Whether the resource has a Show in folder action: a folder item or a stored file.</summary>
    public bool CanReveal(Resource resource)
        => resource.Folder is not null || resource.StoredPath is not null;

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
        var path = resource.Folder is not null ? resource.Url : storedAbsolutePath;
        return path is not null
            ? LaunchLocal(path, reveal.RevealInFolder)
            : new OpenResult(OpenOutcome.NothingToOpen);
    }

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
