using BeBoosted.Application.Linked;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Linked;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Linked;

/// <summary>The walk of a local folder: what it lists, how it shapes it, and what it refuses to follow.</summary>
public sealed class LocalFolderSourceTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 8, 1, 10, 0, 0, DateTimeKind.Utc);

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<IReadOnlyList<LinkedEntry>> Read() => (await new LocalFolderSource().ReadAsync(_folder.Root, Ct)).Entries;

    private static string Rel(params string[] parts) => Path.Combine(parts);

    [Fact]
    public async Task Walk_ShapesTopFoldersLooseItemsAndFlattenedPaths()
    {
        _folder.Write("Syllabus.md", "verbs", T0);
        _folder.Write(Rel("A", "top.txt"), "top", T0);
        _folder.Write(Rel("A", "B", "C", "deep.pdf"), "%PDF", T0);
        Directory.CreateDirectory(_folder.PathOf("Empty"));

        var entries = await Read();

        Assert.Equal(
            [new LinkedEntry("A", "A", true, null, null, null, _folder.PathOf("A"), null),
             new LinkedEntry("Empty", "Empty", true, null, null, null, _folder.PathOf("Empty"), null)],
            entries.Where(e => e.IsFolder).OrderBy(e => e.Key, StringComparer.Ordinal));

        var items = entries.Where(e => !e.IsFolder).ToDictionary(e => e.Key);
        Assert.Equal(3, items.Count);

        var loose = items["Syllabus.md"];
        Assert.Equal(
            new LinkedEntry("Syllabus.md", "Syllabus.md", false, null, null, new DateTimeOffset(T0),
                _folder.PathOf("Syllabus.md"), "Syllabus.md\nverbs"),
            loose);
        Assert.Equal(TimeSpan.Zero, loose.Modified!.Value.Offset);

        var top = items[Rel("A", "top.txt")];
        Assert.Equal("A", top.TopFolderKey);
        Assert.Equal("A", top.Path);
        Assert.Equal("top.txt\nA\ntop", top.IndexText);

        var deep = items[Rel("A", "B", "C", "deep.pdf")];
        Assert.Equal("A", deep.TopFolderKey);
        Assert.Equal("A / B / C", deep.Path);
        Assert.Equal("deep.pdf", deep.Title);
        Assert.Equal(_folder.PathOf(Rel("A", "B", "C", "deep.pdf")), deep.Open);
        Assert.Equal("deep.pdf\nA / B / C", deep.IndexText);
    }

    [Fact]
    public async Task TextAtTheLimit_IsIndexed_AndOneByteOver_IsNot()
    {
        var atLimit = "y" + new string('a', (int)LocalFolderSource.MaxIndexedBytes - 1);
        _folder.Write("AtLimit.TXT", atLimit, T0);
        _folder.Write("Over.md", atLimit + "z", T0);

        var items = (await Read()).ToDictionary(e => e.Key);

        Assert.Equal("AtLimit.TXT\n" + atLimit, items["AtLimit.TXT"].IndexText);
        Assert.Equal("Over.md", items["Over.md"].IndexText);
    }

    [Fact]
    public async Task TextFileHeldOpenForWriting_IsStillIndexed()
    {
        var path = _folder.Write("Log.txt", "appending", T0);

        // Another app appending to the file, letting others read and write alongside it.
        using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        var entries = await Read();

        Assert.Equal("Log.txt\nappending", Assert.Single(entries).IndexText);
    }

    [Fact]
    public async Task WhileATextFileIsRead_AnotherAppCanStillOpenItForWriting()
    {
        _folder.Write("Notes.md", "draft", T0);
        var reads = 0;
        Exception? refused = null;
        var source = new LocalFolderSource(whileReading: path =>
        {
            reads++;
            try
            {
                // How an editor saves: write access, sharing only reads.
                using var editor = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);
            }
            catch (IOException e)
            {
                refused = e;
            }
        });

        var read = await source.ReadAsync(_folder.Root, Ct);

        Assert.Equal(1, reads);
        Assert.Null(refused);
        Assert.Equal("Notes.md\ndraft", Assert.Single(read.Entries).IndexText);
    }

    [Fact]
    public async Task OnlineOnlyTextFile_IsListedByTitleAndPath_AndNeverOpened()
    {
        var local = _folder.Write("Notes.md", "draft", T0);
        var cloud = _folder.Write(Rel("A", "Cloud.md"), "marker-cloud", T0);
        File.SetAttributes(cloud, FileAttributes.Offline);
        Assert.Equal(FileAttributes.Offline, File.GetAttributes(cloud));

        // The hook runs for every text file the walk holds open; the local one shows it live.
        var opened = new List<string>();
        var read = await new LocalFolderSource(whileReading: opened.Add).ReadAsync(_folder.Root, Ct);

        Assert.Equal([local], opened);
        Assert.Empty(read.Unreadable);
        var item = Assert.Single(read.Entries, e => e.Key == Rel("A", "Cloud.md"));
        Assert.Equal(
            new LinkedEntry(Rel("A", "Cloud.md"), "Cloud.md", false, "A", "A", new DateTimeOffset(T0), cloud, "Cloud.md\nA"),
            item);
        Assert.DoesNotContain("marker-cloud", item.IndexText);
    }

    [Fact]
    public async Task MissingRoot_IsSourceMissing()
    {
        var missing = _folder.PathOf("nowhere");

        var e = await Assert.ThrowsAsync<FolderSourceException>(
            () => new LocalFolderSource().ReadAsync(missing, Ct));

        Assert.Equal(DriveSyncProblem.SourceMissing, e.Problem);
    }

    [Fact]
    public async Task RootThatIsAFile_IsSourceMissing()
    {
        var file = _folder.Write("plain.txt", "x", T0);

        var e = await Assert.ThrowsAsync<FolderSourceException>(
            () => new LocalFolderSource().ReadAsync(file, Ct));

        Assert.Equal(DriveSyncProblem.SourceMissing, e.Problem);
    }

    [Theory]
    [InlineData(FileAttributes.Hidden)]
    [InlineData(FileAttributes.System)]
    [InlineData(FileAttributes.ReparsePoint)]
    [InlineData(FileAttributes.Directory | FileAttributes.ReparsePoint)]
    [InlineData(FileAttributes.Archive | FileAttributes.Hidden | FileAttributes.System)]
    public void Filter_SkipsHiddenSystemAndReparsePoints(FileAttributes attributes)
        => Assert.True(LocalFolderSource.IsSkipped(attributes));

    [Theory]
    [InlineData(FileAttributes.Normal)]
    [InlineData(FileAttributes.Archive)]
    [InlineData(FileAttributes.Directory)]
    [InlineData(FileAttributes.ReadOnly | FileAttributes.Archive)]
    public void Filter_KeepsOrdinaryEntries(FileAttributes attributes)
        => Assert.False(LocalFolderSource.IsSkipped(attributes));

    [Theory]
    [InlineData(FileAttributes.Offline)]
    [InlineData((FileAttributes)0x40000)] // RECALL_ON_OPEN
    [InlineData((FileAttributes)0x400000)] // RECALL_ON_DATA_ACCESS
    [InlineData(FileAttributes.Archive | FileAttributes.Offline | (FileAttributes)0x400000)]
    [InlineData(FileAttributes.ReadOnly | (FileAttributes)0x40000 | (FileAttributes)0x400000)]
    public void OnlineOnly_IsAnyOfflineOrRecallFlag(FileAttributes attributes)
        => Assert.True(LocalFolderSource.IsOnlineOnly(attributes));

    [Theory]
    [InlineData(FileAttributes.Normal)]
    [InlineData(FileAttributes.Archive)]
    [InlineData(FileAttributes.ReadOnly)]
    public void OnlineOnly_IsFalseForALocalFile(FileAttributes attributes)
        => Assert.False(LocalFolderSource.IsOnlineOnly(attributes));

    [Fact]
    public void Classify_NamesTheRootProblem()
    {
        Assert.Equal(DriveSyncProblem.SourceMissing, LocalFolderSource.Classify(new DirectoryNotFoundException()));
        Assert.Equal(DriveSyncProblem.SourceMissing, LocalFolderSource.Classify(new DriveNotFoundException()));
        Assert.Equal(DriveSyncProblem.NoAccess, LocalFolderSource.Classify(new UnauthorizedAccessException()));
        Assert.Equal(DriveSyncProblem.NoAccess, LocalFolderSource.Classify(new IOException()));
        Assert.Equal(DriveSyncProblem.NoAccess, LocalFolderSource.Classify(new PathTooLongException()));
    }
}
