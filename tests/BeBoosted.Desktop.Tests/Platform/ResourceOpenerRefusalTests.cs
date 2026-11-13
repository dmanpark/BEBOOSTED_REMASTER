using BeBoosted.Desktop.Platform;
using BeBoosted.Desktop.Tests.ViewModels;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.Tests.Platform;

/// <summary>
/// What the dispatcher does when the reveal service refuses a launch because the program had no
/// full path. A refused Show in folder and a refused Open are each an outcome of their own, and
/// an outcome carries no message for anyone to show. Nothing escapes to the failure backstop.
/// </summary>
public sealed class ResourceOpenerRefusalTests
{
    private sealed class RefusingReveal : IFileRevealService
    {
        public void OpenFile(string path)
            => throw new LaunchRefusedException("open", "No folder lookup was involved.");

        public void RevealInFolder(string path)
            => throw new LaunchRefusedException("explorer.exe", "The Windows folder lookup returned ''.");

        public void OpenUrl(string url)
        {
        }
    }

    [Fact]
    public void ARefusedShowInFolder_IsItsOwnOutcome_AndCarriesNoMessage()
    {
        using var disk = new ResourceOpenPathTests.TempFile("setup.exe");
        var item = ResourceOpenPathTests.FolderItem(ProjectFileId.New(), "setup.exe", disk.Path);

        var result = new ResourceOpener(new RefusingReveal()).Reveal(item, storedAbsolutePath: null);

        Assert.Equal(OpenOutcome.CouldNotReveal, result.Outcome);
    }

    [Fact]
    public void ARefusedOpen_IsItsOwnOutcome_AndNothingEscapes()
    {
        using var disk = new ResourceOpenPathTests.TempFile("Week 3 reading.md");
        var item = ResourceOpenPathTests.FolderItem(ProjectFileId.New(), "Week 3 reading", disk.Path);

        var result = new ResourceOpener(new RefusingReveal()).Open(item, storedAbsolutePath: null);

        Assert.Equal(OpenOutcome.CouldNotOpen, result.Outcome);
    }
}
