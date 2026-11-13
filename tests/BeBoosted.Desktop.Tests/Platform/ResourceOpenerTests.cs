using BeBoosted.Desktop.Platform;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using static BeBoosted.Desktop.Tests.ViewModels.ResourceOpenPathTests;

namespace BeBoosted.Desktop.Tests.Platform;

/// <summary>
/// The one dispatcher that turns a resource into a launch. A folder item opens its local
/// path through OpenFile and is never handed to OpenUrl; an executable folder item is never
/// opened; everything else keeps the behavior it had.
/// </summary>
public sealed class ResourceOpenerTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 11, 14, 10, 0, TimeSpan.Zero);

    private static readonly ProjectFileId FileId = ProjectFileId.New();

    private static readonly string[] Executables =
    [
        ".exe", ".msi", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".wsf", ".scr", ".com", ".lnk",
        ".hta", ".cpl", ".pif", ".jse", ".vbe", ".wsh", ".msp", ".reg", ".url", ".appref-ms",
        ".application", ".jar", ".msc", ".scf", ".settingcontent-ms",
        ".msix", ".msixbundle", ".appx", ".appxbundle", ".appinstaller",
    ];

    private sealed class ThrowingReveal : IFileRevealService
    {
        public void OpenFile(string path) => throw new IOException("no handler");

        public void RevealInFolder(string path) => throw new IOException("no handler");

        public void OpenUrl(string url) => throw new IOException("no handler");
    }

    private static string NowhereFile(string name)
        => Path.Combine(Path.GetTempPath(), $"beboosted-nowhere-{Guid.NewGuid():N}", name);

    // ---- Folder items ----

    [Fact]
    public void AFolderItem_OpensItsLocalPathThroughOpenFile_NeverOpenUrl()
    {
        using var disk = new TempFile("Week 3 reading.md");
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "Week 3 reading", disk.Path);

        var result = opener.Open(item, storedAbsolutePath: null);

        Assert.Equal(OpenOutcome.Launched, result.Outcome);
        Assert.Equal([disk.Path], reveal.OpenedFiles);
        Assert.Empty(reveal.OpenedUrls);
        Assert.True(opener.CanOpen(item));
        Assert.True(opener.CanReveal(item));
    }

    [Fact]
    public void AFolderItem_RevealsItsLocalPathInItsFolder()
    {
        using var disk = new TempFile("Week 3 reading.md");
        var reveal = new FakeFileReveal();
        var item = FolderItem(FileId, "Week 3 reading", disk.Path);

        var result = new ResourceOpener(reveal).Reveal(item, storedAbsolutePath: null);

        Assert.Equal(OpenOutcome.Launched, result.Outcome);
        Assert.Equal([disk.Path], reveal.Revealed);
        Assert.Equal([disk.Path], reveal.Opened);
    }

    [Fact]
    public void AFolderItemMissingFromDisk_IsMissing_AndNothingIsCalled()
    {
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "Week 3 reading", NowhereFile("Week 3 reading.md"));

        Assert.Equal(OpenOutcome.Missing, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Equal(OpenOutcome.Missing, opener.Reveal(item, storedAbsolutePath: null).Outcome);
        Assert.Empty(reveal.Opened);
    }

    [Fact]
    public void AFolderItemWhoseLaunchThrows_ReportsTheFailure()
    {
        using var disk = new TempFile("Week 3 reading.md");
        var item = FolderItem(FileId, "Week 3 reading", disk.Path);

        var result = new ResourceOpener(new ThrowingReveal()).Open(item, storedAbsolutePath: null);

        Assert.Equal(OpenOutcome.Failed, result.Outcome);
        Assert.Equal("no handler", result.FailureMessage);
    }

    [Fact]
    public void AnExecutableFolderItem_IsRefused_WithNoCall_ButCanStillBeRevealed()
    {
        using var disk = new TempFile("setup.exe");
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "setup", disk.Path);

        Assert.False(opener.CanOpen(item));
        Assert.True(opener.CanReveal(item));
        Assert.Equal(OpenOutcome.Refused, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Empty(reveal.Opened);

        Assert.Equal(OpenOutcome.Launched, opener.Reveal(item, storedAbsolutePath: null).Outcome);
        Assert.Equal([disk.Path], reveal.Revealed);
        Assert.Empty(reveal.OpenedFiles);
    }

    [Fact]
    public void TheExecutableSet_IsExactlyTheOwnersList()
    {
        Assert.Equal(31, Executables.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(31, ResourceOpener.ExecutableExtensions.Count);
        Assert.Equal(Executables.Order(StringComparer.Ordinal), ResourceOpener.ExecutableExtensions.Order(StringComparer.Ordinal));
    }

    public static TheoryData<string> EveryExecutableInEveryCase()
    {
        var data = new TheoryData<string>();
        foreach (var extension in Executables)
        {
            data.Add($"tool{extension}");
            data.Add($"TOOL{extension.ToUpperInvariant()}");
            data.Add($"Tool{MixedCase(extension)}");
        }

        return data;
    }

    private static string MixedCase(string extension)
        => string.Concat(extension.Select((c, i) => i % 2 == 0 ? char.ToUpperInvariant(c) : c));

    [Theory]
    [MemberData(nameof(EveryExecutableInEveryCase))]
    public void EveryExecutableExtension_InAnyCase_IsRefused(string name)
    {
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "tool", NowhereFile(name));

        Assert.False(opener.CanOpen(item));
        Assert.True(opener.CanReveal(item));
        Assert.Equal(OpenOutcome.Refused, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Empty(reveal.Opened);
    }

    [Theory]
    [InlineData("Page.HTA")]
    [InlineData("Shortcut.Url")]
    [InlineData("Tweak.REG")]
    [InlineData("Launcher.AppRef-MS")]
    [InlineData("Panel.SettingContent-Ms")]
    [InlineData("Tool.Jar")]
    [InlineData("Installer.MsixBundle")]
    [InlineData("Package.AppInstaller")]
    public void AScriptShortcutOrInstallerInMixedCase_IsRefused(string name)
    {
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "tool", NowhereFile(name));

        Assert.False(opener.CanOpen(item));
        Assert.Equal(OpenOutcome.Refused, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Empty(reveal.Opened);
    }

    [Theory]
    [InlineData("data.json")]
    [InlineData("App.jsx")]
    [InlineData("mail.msg")]
    [InlineData("tweak.regx")]
    public void ABenignNeighborOfAnExecutableExtension_Opens(string name)
    {
        using var disk = new TempFile(name);
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "file", disk.Path);

        Assert.True(opener.CanOpen(item));
        Assert.Equal(OpenOutcome.Launched, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Equal([disk.Path], reveal.OpenedFiles);
    }

    [Theory]
    [InlineData("setup.exe.")]
    [InlineData("setup.exe ")]
    [InlineData("setup.exe. .")]
    public void ATrailingDotOrSpace_DoesNotHideAnExecutable(string name)
    {
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "setup", NowhereFile(name));

        Assert.False(opener.CanOpen(item));
        Assert.Equal(OpenOutcome.Refused, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Empty(reveal.Opened);
    }

    [Fact]
    public void AFolderItemWhoseLaunchedPathIsAnExecutable_IsRefused_EvenWhenItsRelativePathIsNot()
    {
        using var disk = new TempFile("setup.exe");
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = Resource.CreateFromFolder(
            FileId, "notes", disk.Path, new FolderItem("notes.txt", Now), groupId: null, Now);

        Assert.Equal(OpenOutcome.Refused, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Empty(reveal.Opened);
        Assert.False(opener.CanOpen(item));
    }

    [Theory]
    [InlineData("a.exe", "::$DATA")]
    [InlineData("a.exe", ":s")]
    [InlineData("notes.txt", ":x")]
    public void AFolderItemNamingAStream_IsRefused_WithNoCall_ButCanStillBeRevealed(string name, string stream)
    {
        using var disk = new TempFile(name);
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "file", disk.Path + stream);

        Assert.Equal(OpenOutcome.Refused, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Empty(reveal.Opened);
        Assert.False(opener.CanOpen(item));
        Assert.True(opener.CanReveal(item));
    }

    [Theory]
    [InlineData("setup.exe.md")]
    [InlineData("notes.txt")]
    [InlineData("README")]
    public void AFolderItemThatOnlyMentionsAnExecutable_Opens(string name)
    {
        using var disk = new TempFile(name);
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "file", disk.Path);

        Assert.True(opener.CanOpen(item));
        Assert.Equal(OpenOutcome.Launched, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Equal([disk.Path], reveal.OpenedFiles);
    }

    // ---- Everything else, as before ----

    [Fact]
    public void ALink_OpensItsUrl_AndHasNothingToReveal()
    {
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var link = Resource.CreateLink(FileId, "Study guide", "https://example.org/guide", Now);

        Assert.True(opener.CanOpen(link));
        Assert.False(opener.CanReveal(link));
        Assert.Equal(OpenOutcome.Launched, opener.Open(link, storedAbsolutePath: null).Outcome);
        Assert.Equal(["https://example.org/guide"], reveal.OpenedUrls);
        Assert.Equal(OpenOutcome.NothingToOpen, opener.Reveal(link, storedAbsolutePath: null).Outcome);
        Assert.Equal(["https://example.org/guide"], reveal.Opened);
    }

    [Fact]
    public void ADriveItem_OpensItsUrl()
    {
        var reveal = new FakeFileReveal();
        var drive = Resource.CreateFromDrive(
            FileId, "Syllabus", "https://drive.google.com/open?id=d1",
            new DriveItem("d1", "application/pdf", Now, null), groupId: null, Now);

        var result = new ResourceOpener(reveal).Open(drive, storedAbsolutePath: null);

        Assert.Equal(OpenOutcome.Launched, result.Outcome);
        Assert.Equal(["https://drive.google.com/open?id=d1"], reveal.OpenedUrls);
        Assert.Empty(reveal.OpenedFiles);
    }

    [Fact]
    public void AStoredDocument_OpensAndRevealsItsStoredPath()
    {
        using var disk = new TempFile("syllabus.pdf");
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var stored = Resource.CreateStored(
            FileId, ResourceKind.Document, "Syllabus", "syllabus.pdf", "Schoolwork/Reading/syllabus.pdf", Now);

        Assert.True(opener.CanOpen(stored));
        Assert.True(opener.CanReveal(stored));
        Assert.Equal(OpenOutcome.Launched, opener.Open(stored, disk.Path).Outcome);
        Assert.Equal(OpenOutcome.Launched, opener.Reveal(stored, disk.Path).Outcome);
        Assert.Equal([disk.Path], reveal.OpenedFiles);
        Assert.Equal([disk.Path], reveal.Revealed);
        Assert.Empty(reveal.OpenedUrls);
    }

    [Fact]
    public void AStoredDocumentMissingFromDisk_IsMissing_AndNothingIsCalled()
    {
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var stored = Resource.CreateStored(
            FileId, ResourceKind.Document, "Syllabus", "syllabus.pdf", "Schoolwork/Reading/syllabus.pdf", Now);
        var path = NowhereFile("syllabus.pdf");

        Assert.Equal(OpenOutcome.Missing, opener.Open(stored, path).Outcome);
        Assert.Equal(OpenOutcome.Missing, opener.Reveal(stored, path).Outcome);
        Assert.Empty(reveal.Opened);
    }

    [Fact]
    public void ANote_HasNothingToOpenOrReveal()
    {
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var note = Resource.CreateNote(FileId, "Ch. 9 notes", "Rochester arrives.", Now);

        Assert.False(opener.CanOpen(note));
        Assert.False(opener.CanReveal(note));
        Assert.Equal(OpenOutcome.NothingToOpen, opener.Open(note, storedAbsolutePath: null).Outcome);
        Assert.Equal(OpenOutcome.NothingToOpen, opener.Reveal(note, storedAbsolutePath: null).Outcome);
        Assert.Empty(reveal.Opened);
    }
}
