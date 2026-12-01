using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Tests.Domain;

/// <summary>
/// A stored resource records where its bytes now live after the layout reconciler
/// moves them. Links and notes have no bytes and can never be relocated.
/// </summary>
public sealed class ResourceTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 19, 9, 0, 0, TimeSpan.FromHours(-7));

    private static Resource StoredDocument()
        => Resource.CreateStored(
            ProjectFileId.New(), ResourceKind.Document, "Transcript",
            "Transcript.pdf", "old-guid.pdf", Now);

    [Fact]
    public void RelocateTo_RecordsTheNewPath_AndTouchesTheResource()
    {
        var resource = StoredDocument();

        resource.RelocateTo("College/Metric Proof/Transcript.pdf", Now.AddMinutes(5));

        Assert.Equal("College/Metric Proof/Transcript.pdf", resource.StoredPath);
        Assert.Equal(Now.AddMinutes(5), resource.ModifiedAt);
    }

    [Fact]
    public void RelocateTo_RejectsABlankPath()
    {
        var resource = StoredDocument();

        Assert.Throws<DomainException>(() => resource.RelocateTo("  ", Now));

        Assert.Equal("old-guid.pdf", resource.StoredPath);
    }

    [Fact]
    public void RelocateTo_RejectsAResourceThatHasNoStoredBytes()
    {
        var link = Resource.CreateLink(ProjectFileId.New(), "Source", "https://example.com", Now);

        Assert.Throws<DomainException>(() => link.RelocateTo("Anywhere/thing.pdf", Now));

        Assert.Null(link.StoredPath);
    }

    private static readonly DriveItem DriveSource = new("fileA", "application/pdf", Now, "Track/Ideas");

    [Fact]
    public void Pin_SetsPinnedAtAndUnpinClearsIt()
    {
        var resource = StoredDocument();

        resource.Pin(Now.AddMinutes(1));
        Assert.Equal(Now.AddMinutes(1), resource.PinnedAt);
        Assert.Equal(Now.AddMinutes(1), resource.ModifiedAt);

        resource.Unpin(Now.AddMinutes(2));
        Assert.Null(resource.PinnedAt);
        Assert.Equal(Now.AddMinutes(2), resource.ModifiedAt);
    }

    [Fact]
    public void SetCustomTitle_TrimsAndBlankClears_AndDisplayTitleFallsBackToTitle()
    {
        var resource = StoredDocument();
        Assert.Equal("Transcript", resource.DisplayTitle);

        resource.SetCustomTitle("  Final copy  ", Now.AddMinutes(1));
        Assert.Equal("Final copy", resource.CustomTitle);
        Assert.Equal("Final copy", resource.DisplayTitle);
        Assert.Equal("Transcript", resource.Title);

        resource.SetCustomTitle("   ", Now.AddMinutes(2));
        Assert.Null(resource.CustomTitle);
        Assert.Equal("Transcript", resource.DisplayTitle);
    }

    [Fact]
    public void UpdateFromDrive_KeepsThePinAndTheCustomTitle()
    {
        var resource = Resource.CreateFromDrive(ProjectFileId.New(), "Old", "https://old", DriveSource, null, Now);
        resource.Pin(Now.AddMinutes(1));
        resource.SetCustomTitle("Mine", Now.AddMinutes(1));

        resource.UpdateFromDrive("New", "https://new", DriveSource, null, Now.AddMinutes(2));

        Assert.Equal("New", resource.Title);
        Assert.Equal(Now.AddMinutes(1), resource.PinnedAt);
        Assert.Equal("Mine", resource.CustomTitle);
        Assert.Equal("Mine", resource.DisplayTitle);
    }

    [Fact]
    public void UpdateFromFolder_KeepsThePinAndTheCustomTitle()
    {
        var root = Path.Combine(Path.GetTempPath(), "Courses");
        var item = new FolderItem("notes.md", Now);
        var resource = Resource.CreateFromFolder(
            ProjectFileId.New(), "Old", Path.Combine(root, "notes.md"), item, null, Now);
        resource.Pin(Now.AddMinutes(1));
        resource.SetCustomTitle("Mine", Now.AddMinutes(1));

        resource.UpdateFromFolder("New", Path.Combine(root, "notes.md"), item, null, Now.AddMinutes(2));

        Assert.Equal("New", resource.Title);
        Assert.Equal(Now.AddMinutes(1), resource.PinnedAt);
        Assert.Equal("Mine", resource.CustomTitle);
    }
}
