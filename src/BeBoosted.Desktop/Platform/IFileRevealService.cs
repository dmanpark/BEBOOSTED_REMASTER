using System.Diagnostics;
using Serilog;

namespace BeBoosted.Desktop.Platform;

/// <summary>Platform file/URL opening conventions (Explorer vs Finder).</summary>
public interface IFileRevealService
{
    void OpenFile(string path);

    void RevealInFolder(string path);

    void OpenUrl(string url);
}

/// <summary>
/// A launch the reveal service refused, because the program had no full path. The message is
/// for the log. What the user reads is chosen by whoever catches this, and is never built from it.
/// </summary>
public sealed class LaunchRefusedException(string program, string detail)
    : Exception($"Refused to start '{program}' by a bare name. {detail}")
{
    /// <summary>The program name that was refused.</summary>
    public string Program { get; } = program;
}

/// <summary>
/// The only place the app starts another process. A program is always named by its full path.
/// A bare name such as <c>explorer.exe</c> is looked up in the app's own folder and the current
/// directory before the system's, so a file of that name planted beside a linked folder could
/// run in its place. A document or a web address is handed to the shell instead, which names no
/// program.
/// </summary>
public sealed class DefaultFileRevealService : IFileRevealService
{
    /// <summary>macOS's opener, by its full path.</summary>
    internal const string MacOpenPath = "/usr/bin/open";

    private readonly bool _isMacOS;
    private readonly Func<ProcessStartInfo, Process?> _start;
    private readonly Func<string> _windowsFolder;

    public DefaultFileRevealService()
        : this(OperatingSystem.IsMacOS(), Process.Start)
    {
    }

    /// <summary>For tests: the platform and the launch are supplied, so a command can be read without running it.</summary>
    internal DefaultFileRevealService(bool isMacOS, Func<ProcessStartInfo, Process?> start)
        : this(isMacOS, start, LookUpWindowsFolder)
    {
    }

    /// <summary>For tests: also the Windows folder lookup, so a lookup that comes back empty can be played.</summary>
    internal DefaultFileRevealService(
        bool isMacOS, Func<ProcessStartInfo, Process?> start, Func<string> windowsFolder)
    {
        _isMacOS = isMacOS;
        _start = start;
        _windowsFolder = windowsFolder;
    }

    public void OpenFile(string path)
        => Launch(_isMacOS ? ProgramAt(MacOpenPath, path) : ThroughTheShell(path));

    public void RevealInFolder(string path)
    {
        if (_isMacOS)
        {
            Launch(ProgramAt(MacOpenPath, "-R", path));
            return;
        }

        // Explorer by its full path in the Windows folder. If Windows does not say where that
        // is, the path is the bare name, and the launch below is refused instead of run.
        var windowsFolder = _windowsFolder();
        Launch(
            ExplorerSelecting(Path.Combine(windowsFolder, "explorer.exe"), path),
            $"The Windows folder lookup returned '{windowsFolder}'.");
    }

    public void OpenUrl(string url)
    {
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url;
        }

        Launch(ThroughTheShell(url));
    }

    /// <summary>
    /// Every launch goes through here, and a program without its full path never starts. The
    /// refusal is the backstop for a launch added later. Of the three above, only Show in folder
    /// on Windows can reach it: when the Windows folder cannot be looked up, Explorer's path is
    /// its bare name, and that launch is refused rather than run by the bare name. The refused
    /// name and the lookup's answer go to the log here; the caller decides what the user reads.
    /// </summary>
    internal void Launch(ProcessStartInfo command, string detail = "No folder lookup was involved.")
    {
        if (!command.UseShellExecute && !IsFullPath(command.FileName, _isMacOS))
        {
            Log.Error("Refused to start {Program} by a bare name. {Detail}", command.FileName, detail);
            throw new LaunchRefusedException(command.FileName, detail);
        }

        _start(command);
    }

    private static string LookUpWindowsFolder() => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    /// <summary>Whether the name is a full path on the platform it is for: a drive or share on Windows, from the root on macOS.</summary>
    internal static bool IsFullPath(string fileName, bool isMacOS)
        => isMacOS ? fileName.StartsWith('/') : Path.IsPathFullyQualified(fileName);

    /// <summary>A document or a web address, handed to the shell to open with whatever is registered for it.</summary>
    private static ProcessStartInfo ThroughTheShell(string target) => new(target) { UseShellExecute = true };

    /// <summary>A program by its full path. Each argument travels whole, so no part of a file name can become an option.</summary>
    private static ProcessStartInfo ProgramAt(string fullPath, params string[] arguments)
    {
        var command = new ProcessStartInfo(fullPath) { UseShellExecute = false };
        foreach (var argument in arguments)
        {
            command.ArgumentList.Add(argument);
        }

        return command;
    }

    /// <summary>
    /// Explorer with the file selected. Explorer reads <c>/select,</c> and the quoted path as one
    /// string and does not parse an escaped argument list, so this one is written out. A Windows
    /// file name cannot hold a quote, so the path cannot end the quotes early.
    /// </summary>
    private static ProcessStartInfo ExplorerSelecting(string explorer, string path)
        => new(explorer, $"/select,\"{path}\"") { UseShellExecute = false };
}
