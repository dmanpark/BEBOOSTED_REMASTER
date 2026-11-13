using BeBoosted.Desktop.Platform;
using BeBoosted.Desktop.Tests.ViewModels;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.Tests.Platform;

/// <summary>
/// What the dispatcher does when the reveal service refuses a launch because the program had no
/// full path. A refused Show in folder is an outcome of its own, with no message for anyone to
/// show. A refused Open is not turned into a notice at all: no launch that opens a file can be
/// refused today, so if one ever is, it is a defect and goes to the app's failure backstop.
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
        Assert.Null(result.FailureMessage);
    }

    [Fact]
    public void ARefusedOpen_IsNotTurnedIntoANotice()
    {
        using var disk = new ResourceOpenPathTests.TempFile("Week 3 reading.md");
        var item = ResourceOpenPathTests.FolderItem(ProjectFileId.New(), "Week 3 reading", disk.Path);
        var opener = new ResourceOpener(new RefusingReveal());

        Assert.Throws<LaunchRefusedException>(() => opener.Open(item, storedAbsolutePath: null));
    }
}
