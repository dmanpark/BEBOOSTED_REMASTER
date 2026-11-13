using System.Diagnostics;
using System.Reflection;
using BeBoosted.Desktop.Platform;

namespace BeBoosted.Desktop.Tests.Platform;

/// <summary>
/// The one class that starts another process. A program is named by its full path and never by
/// a bare name: Windows looks a bare name up in the app's own folder and the current directory
/// before its own, so a file called <c>explorer.exe</c> beside a linked folder could run in
/// Explorer's place. A document or a web address is handed to the shell, which names no program.
/// The launch is captured here, never run.
/// </summary>
public sealed class DefaultFileRevealServiceTests
{
    private const string WindowsFile = @"C:\Course\Week 3\setup.exe";

    private const string MacFile = "/Users/sam/Course/Week 3/notes.pdf";

    private static (DefaultFileRevealService Service, List<ProcessStartInfo> Launched) Create(bool isMacOS)
    {
        var launched = new List<ProcessStartInfo>();
        var service = new DefaultFileRevealService(isMacOS, command =>
        {
            launched.Add(command);
            return null;
        });
        return (service, launched);
    }

    /// <summary>The class's own public instance methods, whether or not the interface has them.</summary>
    private const BindingFlags OwnPublicMethods = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    /// <summary>
    /// Every public method the reveal service declares, on both platforms: the interface's and any
    /// other. A method added later joins by itself.
    /// </summary>
    public static TheoryData<string, bool> EveryLaunch()
    {
        var data = new TheoryData<string, bool>();
        foreach (var method in typeof(DefaultFileRevealService).GetMethods(OwnPublicMethods))
        {
            data.Add(method.Name, false);
            data.Add(method.Name, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryLaunch))]
    public void EveryLaunch_ThatNamesAProgram_NamesItByItsFullPath(string methodName, bool isMacOS)
    {
        var (service, launched) = Create(isMacOS);
        var method = typeof(DefaultFileRevealService).GetMethod(methodName, OwnPublicMethods)
            ?? throw new InvalidOperationException($"{methodName} is not on the reveal service.");
        var parameter = Assert.Single(method.GetParameters());
        Assert.Equal(typeof(string), parameter.ParameterType);
        var sample = isMacOS ? MacFile : WindowsFile;

        method.Invoke(service, [sample]);

        var command = Assert.Single(launched);
        if (command.UseShellExecute)
        {
            // Handed to the shell: the target the caller passed, with no program named and nothing after it.
            Assert.EndsWith(sample, command.FileName, StringComparison.Ordinal);
            Assert.Empty(command.Arguments);
            Assert.Empty(command.ArgumentList);
        }
        else
        {
            Assert.True(
                DefaultFileRevealService.IsFullPath(command.FileName, isMacOS),
                $"{methodName} starts '{command.FileName}' by a bare name");
            Assert.NotEqual(Path.GetFileName(command.FileName), command.FileName);
        }
    }

    [Fact]
    public void OnWindows_ShowInFolder_StartsExplorerFromTheWindowsFolder_SelectingTheFile()
    {
        var (service, launched) = Create(isMacOS: false);

        service.RevealInFolder(WindowsFile);

        var command = Assert.Single(launched);
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
            command.FileName);
        Assert.False(command.UseShellExecute);
        Assert.Equal($"/select,\"{WindowsFile}\"", command.Arguments);
        if (OperatingSystem.IsWindows())
        {
            Assert.True(Path.IsPathFullyQualified(command.FileName));
            Assert.True(File.Exists(command.FileName), $"{command.FileName} is not Explorer");
        }
    }

    [Fact]
    public void OnWindows_OpenFile_HandsTheDocumentItselfToTheShell()
    {
        var (service, launched) = Create(isMacOS: false);

        service.OpenFile(WindowsFile);

        var command = Assert.Single(launched);
        Assert.Equal(WindowsFile, command.FileName);
        Assert.True(command.UseShellExecute);
        Assert.Empty(command.Arguments);
    }

    [Theory]
    [InlineData("example.com/reading", "https://example.com/reading")]
    [InlineData("http://example.com", "http://example.com")]
    [InlineData("HTTPS://Example.com", "HTTPS://Example.com")]
    public void OpenUrl_HandsAWebAddressToTheShell(string given, string expected)
    {
        var (service, launched) = Create(isMacOS: false);

        service.OpenUrl(given);

        var command = Assert.Single(launched);
        Assert.Equal(expected, command.FileName);
        Assert.True(command.UseShellExecute);
        Assert.Empty(command.Arguments);
    }

    /// <summary>
    /// A macOS file name may hold quotes and spaces. The path travels as one argument, so no
    /// part of a name can become an option to <c>open</c>.
    /// </summary>
    [Fact]
    public void OnMacOS_OpenAndShowInFolder_StartOpenByItsFullPath_WithThePathAsOneArgument()
    {
        const string awkward = "/Users/sam/Course/a \" -a Calculator \".pdf";
        var (service, launched) = Create(isMacOS: true);

        service.OpenFile(awkward);
        service.RevealInFolder(awkward);

        Assert.Collection(
            launched,
            open =>
            {
                Assert.Equal("/usr/bin/open", open.FileName);
                Assert.False(open.UseShellExecute);
                Assert.Empty(open.Arguments);
                Assert.Equal(new[] { awkward }, open.ArgumentList);
            },
            reveal =>
            {
                Assert.Equal("/usr/bin/open", reveal.FileName);
                Assert.False(reveal.UseShellExecute);
                Assert.Empty(reveal.Arguments);
                Assert.Equal(new[] { "-R", awkward }, reveal.ArgumentList);
            });
    }

    /// <summary>The backstop under every launch: a program without its full path never starts.</summary>
    [Theory]
    [InlineData("explorer.exe", false)]
    [InlineData(@"tools\explorer.exe", false)]
    [InlineData(@"\Windows\explorer.exe", false)]
    [InlineData("open", true)]
    [InlineData("bin/open", true)]
    public void AProgramNamedWithoutItsFullPath_IsRefused_AndNothingStarts(string program, bool isMacOS)
    {
        var (service, launched) = Create(isMacOS);

        var refused = Assert.Throws<LaunchRefusedException>(
            () => service.Launch(new ProcessStartInfo(program) { UseShellExecute = false }));

        Assert.Equal(program, refused.Program);
        Assert.Empty(launched);
    }

    /// <summary>
    /// The one way a launch here can be refused in practice: Windows does not say where its own
    /// folder is, so Explorer has no full path. Nothing starts, and the refusal is its own
    /// exception type, so a caller can tell it from a launch that failed.
    /// </summary>
    [Fact]
    public void OnWindows_WhenTheWindowsFolderCannotBeLookedUp_ShowInFolderIsRefused_AndNothingStarts()
    {
        var launched = new List<ProcessStartInfo>();
        var service = new DefaultFileRevealService(
            isMacOS: false,
            command =>
            {
                launched.Add(command);
                return null;
            },
            windowsFolder: () => string.Empty);

        var refused = Assert.Throws<LaunchRefusedException>(() => service.RevealInFolder(WindowsFile));

        Assert.Equal("explorer.exe", refused.Program);
        Assert.Contains("Windows folder lookup", refused.Message, StringComparison.Ordinal);
        Assert.Empty(launched);
    }
}
