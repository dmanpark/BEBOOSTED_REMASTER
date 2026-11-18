using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Platform;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;
using static BeBoosted.Desktop.Tests.ViewModels.ResourceOpenPathTests;

namespace BeBoosted.Desktop.Tests.Platform;

/// <summary>
/// The one dispatcher that turns a resource into a launch. A folder item opens its local
/// path through OpenFile and is never handed to OpenUrl; a folder item whose type is not on
/// the owner's open list is never opened; everything else keeps the behavior it had.
/// </summary>
public sealed class ResourceOpenerTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 11, 14, 10, 0, TimeSpan.Zero);

    private static readonly ProjectFileId FileId = ProjectFileId.New();

    /// <summary>
    /// The owner's open list of 2026-11-13, written out here as the ruling gives it, with the
    /// four the second ruling dropped (<c>.xml</c>, <c>.doc</c>, <c>.xls</c>, <c>.ppt</c>).
    /// </summary>
    private static readonly string[] Openable =
    [
        // Documents
        ".pdf", ".docx", ".pptx", ".xlsx", ".csv", ".txt", ".md", ".rtf",
        ".odt", ".ods", ".odp", ".tex", ".json", ".yaml", ".yml", ".log", ".ipynb",

        // Images
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp",

        // Audio and video
        ".mp3", ".wav", ".m4a", ".mp4", ".mov", ".mkv",
    ];

    /// <summary>The denylist the open list replaced: every entry stays refused.</summary>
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

    /// <summary>
    /// A launch the platform fails is an outcome with no message: the platform's words go to the
    /// log, and a result has nowhere to carry them.
    /// </summary>
    [Fact]
    public void AFolderItemWhoseOpenThrows_IsCouldNotOpen()
    {
        using var disk = new TempFile("Week 3 reading.md");
        var item = FolderItem(FileId, "Week 3 reading", disk.Path);

        var result = new ResourceOpener(new ThrowingReveal()).Open(item, storedAbsolutePath: null);

        Assert.Equal(OpenOutcome.CouldNotOpen, result.Outcome);
    }

    [Fact]
    public void AFolderItemWhoseRevealThrows_IsCouldNotReveal()
    {
        using var disk = new TempFile("setup.exe");
        var item = FolderItem(FileId, "setup.exe", disk.Path);

        var result = new ResourceOpener(new ThrowingReveal()).Reveal(item, storedAbsolutePath: null);

        Assert.Equal(OpenOutcome.CouldNotReveal, result.Outcome);
    }

    /// <summary>A link opens through the same guarded launch as a file, so its failure does not escape.</summary>
    [Fact]
    public void ALinkWhoseOpenThrows_IsCouldNotOpen()
    {
        var link = Resource.CreateLink(FileId, "Study guide", "https://example.org/guide", Now);

        var result = new ResourceOpener(new ThrowingReveal()).Open(link, storedAbsolutePath: null);

        Assert.Equal(OpenOutcome.CouldNotOpen, result.Outcome);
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
    public void TheOpenList_IsExactlyTheOwnersList()
    {
        Assert.Equal(29, Openable.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(29, OpenableFolderItems.Extensions.Count);
        Assert.Equal(Openable.Order(StringComparer.Ordinal), OpenableFolderItems.Extensions.Order(StringComparer.Ordinal));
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

    /// <summary>The list is matched exactly: a type that only resembles a listed one is not on it.</summary>
    [Theory]
    [InlineData("App.jsx")]
    [InlineData("mail.msg")]
    [InlineData("tweak.regx")]
    [InlineData("report.pdfx")]
    [InlineData("data.jsonl")]
    [InlineData("Notes.mdx")]
    public void ANearMissOfAListedType_IsRefused(string name)
    {
        using var disk = new TempFile(name);
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "file", disk.Path);

        Assert.Equal(OpenOutcome.Refused, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Empty(reveal.Opened);
        Assert.False(opener.CanOpen(item));
        Assert.True(opener.CanReveal(item));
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

    // ---- The open list ----

    public static TheoryData<string> EveryListedType()
    {
        var data = new TheoryData<string>();
        foreach (var extension in Openable)
        {
            data.Add(extension);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryListedType))]
    public void EveryListedType_HasOpen_AndReachesOpenFile(string extension)
    {
        using var disk = new TempFile($"Week 3 reading{extension}");
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "Week 3 reading", disk.Path);

        Assert.True(opener.CanOpen(item));
        Assert.True(opener.CanReveal(item));
        Assert.Equal(OpenOutcome.Launched, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Equal([disk.Path], reveal.OpenedFiles);
        Assert.Empty(reveal.OpenedUrls);
    }

    [Theory]
    [InlineData("Syllabus.PDF")]
    [InlineData("Essay.Docx")]
    [InlineData("Lab photo.JPG")]
    [InlineData("Lecture.Mp4")]
    public void AListedTypeInUpperOrMixedCase_Opens(string name)
    {
        using var disk = new TempFile(name);
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "file", disk.Path);

        Assert.True(opener.CanOpen(item));
        Assert.Equal(OpenOutcome.Launched, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Equal([disk.Path], reveal.OpenedFiles);
    }

    /// <summary>
    /// Anything not on the list has no Open and is refused by the dispatcher itself, with no
    /// call, but is still shown in its folder: programs and shortcuts, scripts, web pages and
    /// SVG, archives, macro-enabled Office files, a name with no extension, an unknown type.
    /// </summary>
    [Theory]
    [InlineData("setup.exe")]
    [InlineData("Shortcut.lnk")]
    [InlineData("Site.url")]
    [InlineData("analysis.py")]
    [InlineData("app.js")]
    [InlineData("tool.ps1")]
    [InlineData("page.html")]
    [InlineData("page.htm")]
    [InlineData("diagram.svg")]
    [InlineData("backup.zip")]
    [InlineData("backup.7z")]
    [InlineData("backup.rar")]
    [InlineData("report.docm")]
    [InlineData("budget.xlsm")]
    [InlineData("deck.pptm")]
    [InlineData("README")]
    [InlineData("notes.xyz")]
    public void AnUnlistedType_HasNoOpen_IsRefused_AndCanStillBeRevealed(string name)
    {
        using var disk = new TempFile(name);
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "file", disk.Path);

        Assert.Equal(OpenOutcome.Refused, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Empty(reveal.Opened);
        Assert.False(opener.CanOpen(item));
        Assert.True(opener.CanReveal(item));

        Assert.Equal(OpenOutcome.Launched, opener.Reveal(item, storedAbsolutePath: null).Outcome);
        Assert.Equal([disk.Path], reveal.Revealed);
        Assert.Empty(reveal.OpenedFiles);
    }

    /// <summary>
    /// The four the owner dropped from the list: <c>.xml</c> can be a web page under another
    /// extension, and <c>.doc</c>, <c>.xls</c> and <c>.ppt</c> can carry macros as a <c>.docm</c>
    /// can. In upper case as in lower, they have no Open, the dispatcher refuses them with no
    /// call, and they are still shown in their folder.
    /// </summary>
    [Theory]
    [InlineData("lecture.xml")]
    [InlineData("LECTURE.XML")]
    [InlineData("Old notes.doc")]
    [InlineData("OLD NOTES.DOC")]
    [InlineData("marks.xls")]
    [InlineData("MARKS.XLS")]
    [InlineData("Week 2 slides.ppt")]
    [InlineData("WEEK 2 SLIDES.PPT")]
    [InlineData("Week 2 slides.Ppt")]
    public void ATypeTheOwnerDroppedFromTheList_HasNoOpen_IsRefused_AndCanStillBeRevealed(string name)
    {
        using var disk = new TempFile(name);
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "file", disk.Path);

        Assert.False(opener.CanOpen(item));
        Assert.Equal(OpenOutcome.Refused, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Empty(reveal.Opened);

        Assert.True(opener.CanReveal(item));
        Assert.Equal(OpenOutcome.Launched, opener.Reveal(item, storedAbsolutePath: null).Outcome);
        Assert.Equal([disk.Path], reveal.Revealed);
        Assert.Empty(reveal.OpenedFiles);
    }

    /// <summary>
    /// Trailing dots and spaces are trimmed before the type is read, as Windows trims them. The
    /// item's path inside the folder keeps them verbatim; its stored location is the domain's
    /// (which trims whitespace), and that is what is launched.
    /// </summary>
    [Theory]
    [InlineData(".")]
    [InlineData(" ")]
    [InlineData(". .")]
    public void ATrailingDotOrSpace_IsTrimmedBeforeTheTypeIsRead(string trailing)
    {
        using var disk = new TempFile("report.pdf");
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "report", disk.Path + trailing);

        Assert.True(opener.CanOpen(item));
        Assert.Equal(OpenOutcome.Launched, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Equal(item.Url, Assert.Single(reveal.OpenedFiles));
    }

    /// <summary>
    /// A stream is refused for naming a stream, not for its type: the last two name a stream
    /// whose own name ends in a listed type, which the type check alone would let through.
    /// </summary>
    [Theory]
    [InlineData("notes.txt", "::$DATA")]
    [InlineData("a.pdf", ":stream")]
    [InlineData("setup.exe", ":notes.pdf")]
    [InlineData("notes.txt", ":a.pdf")]
    public void AListedTypeNamingAStream_IsRefused_WithNoCall(string name, string stream)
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

    /// <summary>Only the last extension counts: a listed type in the middle of the name opens nothing.</summary>
    [Theory]
    [InlineData("evil.pdf.exe")]
    [InlineData("notes.txt.py")]
    [InlineData("photo.jpg.html")]
    public void AListedTypeFollowedByAnUnlistedOne_IsRefused(string name)
    {
        using var disk = new TempFile(name);
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = FolderItem(FileId, "file", disk.Path);

        Assert.Equal(OpenOutcome.Refused, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Empty(reveal.Opened);
        Assert.False(opener.CanOpen(item));
    }

    /// <summary>Both the item's path inside the folder and the path it would launch are judged; it opens only if both pass.</summary>
    [Theory]
    [InlineData("notes.txt", "analysis.py")]
    [InlineData("analysis.py", "notes.txt")]
    public void AFolderItem_IsRefused_UnlessBothItsPathAndItsLocationAreListed(string relativePath, string onDisk)
    {
        using var disk = new TempFile(onDisk);
        var reveal = new FakeFileReveal();
        var opener = new ResourceOpener(reveal);
        var item = Resource.CreateFromFolder(
            FileId, "notes", disk.Path, new FolderItem(relativePath, Now), groupId: null, Now);

        Assert.Equal(OpenOutcome.Refused, opener.Open(item, storedAbsolutePath: null).Outcome);
        Assert.Empty(reveal.Opened);
        Assert.False(opener.CanOpen(item));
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
