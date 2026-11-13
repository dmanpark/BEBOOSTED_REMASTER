using BeBoosted.Application.Projects;
using BeBoosted.Domain.Projects;
using Serilog;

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

    /// <summary>
    /// Show in folder did not happen: the platform threw, or the file manager had no full path
    /// to start from. Nothing was launched, and the detail is in the log.
    /// </summary>
    CouldNotReveal,

    /// <summary>A mirrored folder item whose type is not on the open list: never opened, only shown in its folder.</summary>
    Refused,

    /// <summary>
    /// Open did not happen: the platform threw, or the launch was refused. Nothing was opened,
    /// and the detail is in the log.
    /// </summary>
    CouldNotOpen,
}

/// <summary>
/// The outcome of one open or reveal. It carries no message on purpose: what the user reads is
/// chosen from the outcome alone, so the platform's words cannot reach a notice.
/// </summary>
public readonly record struct OpenResult(OpenOutcome Outcome);

/// <summary>
/// The one place a <see cref="Resource"/> becomes a launch. A folder item's
/// <see cref="Resource.Url"/> is an absolute local path, so it goes to
/// <see cref="IFileRevealService.OpenFile"/> and never to <see cref="IFileRevealService.OpenUrl"/>
/// (which would put <c>https://</c> in front of it), and it is opened only when its type is on
/// <see cref="OpenableFolderItems.Extensions"/>: anything else is only shown in its folder. A
/// mirror lists whatever the folder holds, so the list says what may open, not what may not.
/// Every other resource opens exactly as it always did: a link (Drive items included) through
/// its URL, a stored document or image through its stored path, a note not at all.
/// </summary>
public sealed class ResourceOpener(IFileRevealService reveal)
{
    /// <summary>
    /// Whether the resource has an Open action, judged from its stored relative path alone: false
    /// for a note and for a folder item whose type is not on the open list. A caller that has
    /// resolved the stored path asks <see cref="CanOpen(Resource, string?)"/> instead.
    /// </summary>
    public bool CanOpen(Resource resource) => CanOpen(resource, resource.StoredPath);

    /// <summary>
    /// Whether the resource has a Show in folder action, judged from its stored relative path
    /// alone: a folder item or a stored file.
    /// </summary>
    public bool CanReveal(Resource resource) => CanReveal(resource, resource.StoredPath);

    /// <summary>
    /// Whether <see cref="Open"/> would launch something, read from the same path it opens: a
    /// folder item's own path when its type is on the open list, a link's URL, or the resolved
    /// stored path. Never true for a note, nor for a stored file whose path did not resolve.
    /// </summary>
    public bool CanOpen(Resource resource, string? storedAbsolutePath) => resource switch
    {
        { Kind: ResourceKind.Note } => false,
        { Folder: { } folder, Url: var location } => location is not null && !IsRefused(folder, location),
        { Kind: ResourceKind.Link } => resource.Url is not null,
        _ => storedAbsolutePath is not null,
    };

    /// <summary>Whether <see cref="Reveal"/> would show something, read from the same path it reveals.</summary>
    public bool CanReveal(Resource resource, string? storedAbsolutePath)
        => RevealPath(resource, storedAbsolutePath) is not null;

    public OpenResult Open(Resource resource, string? storedAbsolutePath)
    {
        if (resource.Folder is { } folder)
        {
            // Read once: the string that is checked is the string that is launched.
            var location = resource.Url;
            if (IsRefused(folder, location))
            {
                return new OpenResult(OpenOutcome.Refused);
            }

            return location is not null
                ? LaunchLocal(location, reveal.OpenFile, OpenOutcome.CouldNotOpen)
                : new OpenResult(OpenOutcome.NothingToOpen);
        }

        if (resource.Kind == ResourceKind.Link && resource.Url is { } url)
        {
            return Launch(url, reveal.OpenUrl, OpenOutcome.CouldNotOpen);
        }

        return storedAbsolutePath is { } stored
            ? LaunchLocal(stored, reveal.OpenFile, OpenOutcome.CouldNotOpen)
            : new OpenResult(OpenOutcome.NothingToOpen);
    }

    /// <summary>Shows the resource in its folder.</summary>
    public OpenResult Reveal(Resource resource, string? storedAbsolutePath)
    {
        var path = RevealPath(resource, storedAbsolutePath);
        return path is not null
            ? LaunchLocal(path, reveal.RevealInFolder, OpenOutcome.CouldNotReveal)
            : new OpenResult(OpenOutcome.NothingToOpen);
    }

    /// <summary>A folder item reveals its own path; anything else its resolved stored path.</summary>
    private static string? RevealPath(Resource resource, string? storedAbsolutePath)
        => resource.Folder is not null ? resource.Url : storedAbsolutePath;

    /// <summary>
    /// A folder item that is never opened: its path inside the folder, or the stored location it
    /// would launch, is not openable. It opens only when both are. The caller passes the location
    /// it read, so that what is judged here is what it launches.
    /// </summary>
    private static bool IsRefused(FolderItem folder, string? location)
        => !IsOpenable(folder.RelativePath) || (location is not null && !IsOpenable(location));

    /// <summary>
    /// A name whose type is on <see cref="OpenableFolderItems.Extensions"/>, and which names no
    /// stream. Windows ignores trailing dots and spaces in a file name, so they are trimmed
    /// before the extension is read; a file name cannot hold <c>:</c>, so one there names a
    /// stream (<c>a.pdf::$DATA</c> is <c>a.pdf</c> itself) whose suffix would hide the
    /// extension. A name with no extension has no type, and is not openable.
    /// </summary>
    private static bool IsOpenable(string path)
        => !NamesAStream(path)
            && OpenableFolderItems.Extensions.Contains(Path.GetExtension(path.TrimEnd('.', ' ')));

    private static bool NamesAStream(string path) => Path.GetFileName(path).Contains(':');

    /// <summary>Never hands a dead path to the shell — that throws out of the command.</summary>
    private static OpenResult LaunchLocal(string path, Action<string> launch, OpenOutcome otherwise)
        => File.Exists(path)
            ? Launch(path, launch, otherwise)
            : new OpenResult(OpenOutcome.Missing);

    /// <summary>
    /// Runs one launch. Whatever stops it becomes <paramref name="otherwise"/>, an outcome with no
    /// message: a launch the platform fails is logged here with its exception, and one the reveal
    /// service refuses was logged where it was refused. Neither reaches the failure backstop, and
    /// neither puts the platform's words in front of the user.
    /// </summary>
    private static OpenResult Launch(string target, Action<string> launch, OpenOutcome otherwise)
    {
        try
        {
            launch(target);
            return new OpenResult(OpenOutcome.Launched);
        }
        catch (LaunchRefusedException)
        {
            return new OpenResult(otherwise);
        }
        catch (Exception exception) when (exception
            is System.ComponentModel.Win32Exception
            or IOException
            or InvalidOperationException
            or PlatformNotSupportedException)
        {
            Log.Error(exception, "A launch failed ({Outcome})", otherwise);
            return new OpenResult(otherwise);
        }
    }
}
