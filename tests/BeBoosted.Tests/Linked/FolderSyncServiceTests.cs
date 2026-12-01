using System.Diagnostics;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Drive;
using BeBoosted.Application.Linked;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Ai;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Ai;
using BeBoosted.Infrastructure.Linked;
using BeBoosted.Tests.Support;

namespace BeBoosted.Tests.Linked;

/// <summary>
/// The folder sync over a real SQLite database, a real resources directory and a real
/// folder on disk: what it writes is the user's library, and what it reads is a folder it
/// must never write to.
/// </summary>
public sealed class FolderSyncServiceTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 8, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime T1 = new(2026, 8, 15, 10, 0, 0, DateTimeKind.Utc);

    /// <summary>How long a gated test waits on a sync before failing rather than hanging.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private sealed class RecordingInvalidator : IProvenanceInvalidator
    {
        public List<ResourceId> Calls { get; } = [];

        public void InvalidateForResource(ResourceId resourceId) => Calls.Add(resourceId);
    }

    /// <summary>The real source, counted, with a gate to hold a read open and a switch to make the root fail.</summary>
    private sealed class ControlledSource(IFolderSource inner) : IFolderSource
    {
        private int _reads;

        public int Reads => Volatile.Read(ref _reads);

        public TaskCompletionSource? Gate { get; set; }

        public DriveSyncProblem? Failure { get; set; }

        public async Task<FolderRead> ReadAsync(string root, CancellationToken ct)
        {
            Interlocked.Increment(ref _reads);
            if (Gate is { } gate)
            {
                await gate.Task.WaitAsync(ct);
            }

            if (Failure is { } problem)
            {
                throw new FolderSourceException(problem, "Simulated.");
            }

            return await inner.ReadAsync(root, ct);
        }
    }

    private readonly ResourceGroupFixture _f = new();
    private readonly TempFolder _folder = new();
    private readonly RecordingInvalidator _invalidator = new();
    private readonly ControlledSource _source = new(new LocalFolderSource());
    private readonly FolderSyncService _service;
    private readonly ProjectFileId _fileId;

    public FolderSyncServiceTests()
    {
        _service = new FolderSyncService(_source, _f.Projects, _f.Files, _f.Resources, _f.Groups,
            _f.Mutations, _f.Storage, _f, _invalidator);
        _fileId = AddFolderFile(_folder.Root).Id;
    }

    public void Dispose()
    {
        _f.Dispose();
        _folder.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<DriveSyncOutcome> Sync(bool force = true) => _service.SyncAsync(_fileId, force, Ct);

    private ProjectFile FolderFile() => _f.Files.GetById(_fileId)!;

    private ProjectFile AddFolderFile(string root)
    {
        var file = ProjectFile.CreateFolderLinked(_f.Project.Id, "Course notes", root, _f.Now);
        var claimed = _f.Files.GetForProject(_f.Project.Id).Select(x => x.FolderSegment)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        file.RelocateTo(_f.Storage.ReserveFolderSegment(_f.Project.FolderSegment, file.Title, claimed), _f.Now);
        _f.Files.Add(file);
        return file;
    }

    private Resource ByPath(string relativePath)
        => Assert.Single(_f.Resources.GetForFile(_fileId), r => r.Folder?.RelativePath == relativePath);

    private string? IndexText(ResourceId id)
    {
        using var connection = _f.Database.Factory.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT index_text FROM resources WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id.ToString());
        return command.ExecuteScalar() as string;
    }

    private static string Rel(params string[] parts) => Path.Combine(parts);

    /// <summary>
    /// Denies the current user the right to list <paramref name="folder"/> with a real ACL
    /// entry, as a folder whose permissions are briefly wrong would; dispose lifts it.
    /// </summary>
    private static IDisposable DenyListing(string folder)
    {
        var user = $"{Environment.UserDomainName}\\{Environment.UserName}";
        Run("icacls", folder, "/deny", $"{user}:(RD)");
        return new Lift(() => Run("icacls", folder, "/remove:d", user));
    }

    /// <summary>A directory junction at <paramref name="link"/>, made as a user would, without elevation.</summary>
    private static void Junction(string link, string target)
    {
        Run("cmd", "/c", "mklink", "/J", link, target);
        Assert.True(File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint));
    }

    private static void Run(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{program} {string.Join(' ', arguments)} failed: {output}");
    }

    private sealed class Lift(Action lift) : IDisposable
    {
        public void Dispose() => lift();
    }

    /// <summary>Directory.Move, retried briefly: an antivirus scan can hold a fresh folder for a moment.</summary>
    private static void MoveWithRetry(string from, string to)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 5)
            {
                Thread.Sleep(100);
            }
        }
    }

    [Fact]
    public async Task FirstSync_MirrorsTwoLooseFilesAndOneGroup()
    {
        _folder.Write("Syllabus.md", "Week one covers verbs.", T0);
        _folder.Write("Poster.pdf", "%PDF-1.4", T0);
        _folder.Write(Rel("Week 1", "Reading.txt"), "Chapter two.", T0);

        Assert.Equal(DriveSyncOutcome.Synced, await Sync());

        var items = _f.Resources.GetForFile(_fileId);
        Assert.Equal(3, items.Count);
        Assert.All(items, r =>
        {
            Assert.Equal(ResourceKind.Link, r.Kind);
            Assert.NotNull(r.Folder);
            Assert.Null(r.Drive);
            Assert.Null(r.StoredPath);
            Assert.Equal(ResourceIndexState.Indexed, r.IndexState);
            Assert.Equal(_folder.PathOf(r.Folder!.RelativePath), r.Url);
            Assert.Equal(new DateTimeOffset(T0), r.Folder.ModifiedTime);
        });

        var group = Assert.Single(_f.Groups.GetForFile(_fileId));
        Assert.Equal("Week 1", group.Title);
        Assert.Equal("Week 1", group.FolderItemPath);
        Assert.Null(group.DriveFolderId);

        Assert.Null(ByPath("Syllabus.md").GroupId);
        Assert.Equal("Syllabus.md", ByPath("Syllabus.md").Title);
        Assert.Null(ByPath("Poster.pdf").GroupId);
        var filed = ByPath(Rel("Week 1", "Reading.txt"));
        Assert.Equal(group.Id, filed.GroupId);
        Assert.Equal("Reading.txt", filed.Title);

        Assert.Equal(new FolderLink(_folder.Root, _f.Now, DriveSyncProblem.None, null), FolderFile().Folder);
        Assert.False(_service.IsSyncing(_fileId));
    }

    [Fact]
    public async Task DeeperFolder_FlattensIntoItsTopGroup()
    {
        _folder.Write(Rel("A", "top.txt"), "top", T0);
        _folder.Write(Rel("A", "B", "deep.txt"), "deep", T0);

        await Sync();

        var group = Assert.Single(_f.Groups.GetForFile(_fileId));
        Assert.Equal("A", group.FolderItemPath);
        var deep = ByPath(Rel("A", "B", "deep.txt"));
        Assert.Equal(group.Id, deep.GroupId);
        Assert.Contains("A / B", IndexText(deep.Id));
        Assert.Equal(group.Id, ByPath(Rel("A", "top.txt")).GroupId);
    }

    [Fact]
    public async Task MarkdownText_IsIndexed()
    {
        _folder.Write("Notes.md", "# Subjunctive\nUsed after ojalá.", T0);

        await Sync();

        var hit = Assert.Single(_f.Resources.SearchInProject(_f.Project.Id, "ojalá"));
        Assert.Equal("Notes.md", hit.Title);
    }

    [Fact]
    public async Task LargeTextAndBinaryFiles_AreTitleAndPathOnly()
    {
        _folder.Write("Huge.txt", "marker-huge " + new string('x', (int)LocalFolderSource.MaxIndexedBytes), T0);
        _folder.WriteBytes("Photo.bin", [.. "marker-binary"u8, 0, 1, 2]);

        await Sync();

        Assert.Equal(2, _f.Resources.GetForFile(_fileId).Count);
        Assert.Empty(_f.Resources.SearchInProject(_f.Project.Id, "marker-huge"));
        Assert.Empty(_f.Resources.SearchInProject(_f.Project.Id, "marker-binary"));
        Assert.Equal("Huge.txt", IndexText(ByPath("Huge.txt").Id));
    }

    [Fact]
    public async Task OnlineOnlyTextFile_IsMirroredByTitleAndPath_WithNoContentText()
    {
        _folder.Write("Notes.md", "marker-local", T0);
        var cloud = _folder.Write(Rel("Week 1", "Cloud.md"), "marker-cloud", T0);
        File.SetAttributes(cloud, FileAttributes.Offline);
        Assert.Equal(FileAttributes.Offline, File.GetAttributes(cloud));

        Assert.Equal(DriveSyncOutcome.Synced, await Sync());

        var row = ByPath(Rel("Week 1", "Cloud.md"));
        Assert.Equal("Cloud.md", row.Title);
        Assert.Equal(new DateTimeOffset(T0), row.Folder!.ModifiedTime);
        Assert.Equal("Cloud.md\nWeek 1", IndexText(row.Id));
        Assert.Empty(_f.Resources.SearchInProject(_f.Project.Id, "marker-cloud"));
        Assert.Single(_f.Resources.SearchInProject(_f.Project.Id, "marker-local"));

        // Changed in the cloud: listed again with its new time, not kept back as unreadable, still no text.
        File.SetLastWriteTimeUtc(cloud, T1);
        _f.Now = _f.Now.AddMinutes(5);
        Assert.Equal(DriveSyncOutcome.Synced, await Sync());

        var relisted = ByPath(Rel("Week 1", "Cloud.md"));
        Assert.Equal(row.Id, relisted.Id);
        Assert.Equal(new DateTimeOffset(T1), relisted.Folder!.ModifiedTime);
        Assert.Equal("Cloud.md\nWeek 1", IndexText(row.Id));
    }

    [Fact]
    public async Task HiddenAndSystemEntries_AreSkipped()
    {
        _folder.Write("Visible.txt", "v", T0);
        File.SetAttributes(_folder.Write("Hidden.txt", "h", T0), FileAttributes.Hidden);
        File.SetAttributes(_folder.Write("System.txt", "s", T0), FileAttributes.System);
        _folder.Write(Rel("Secret", "Inside.txt"), "i", T0);
        var secret = new DirectoryInfo(_folder.PathOf("Secret"));
        secret.Attributes |= FileAttributes.Hidden;

        await Sync();

        Assert.Equal("Visible.txt", Assert.Single(_f.Resources.GetForFile(_fileId)).Title);
        Assert.Empty(_f.Groups.GetForFile(_fileId));
    }

    [Fact]
    public async Task SecondSync_WithNoChanges_PlansNothing()
    {
        // Sub-second, as real NTFS times are: the stored time must round-trip to the tick.
        var stamp = T0.AddTicks(1_234_567);
        _folder.Write("Syllabus.md", "verbs", stamp);
        _folder.Write(Rel("Week 1", "Reading.txt"), "chapter", stamp);
        await Sync();

        var read = await new LocalFolderSource().ReadAsync(_folder.Root, Ct);
        var plan = FolderSyncPlanner.Plan(_f.Groups.GetForFile(_fileId), _f.Resources.GetForFile(_fileId), read);
        Assert.True(plan.IsEmpty);

        var before = _f.Resources.GetForFile(_fileId).Select(r => (r.Id, r.ModifiedAt)).ToList();
        _f.Now = _f.Now.AddMinutes(5);
        Assert.Equal(DriveSyncOutcome.Synced, await Sync());
        Assert.Equal(before, _f.Resources.GetForFile(_fileId).Select(r => (r.Id, r.ModifiedAt)));
        Assert.Empty(_invalidator.Calls);
    }

    [Fact]
    public async Task ChangedFile_UpdatesInPlace_AndDeletedFile_IsRemoved()
    {
        _folder.Write("Syllabus.md", "old words", T0);
        _folder.Write("Gone.txt", "bye", T0);
        await Sync();
        var syllabus = ByPath("Syllabus.md");
        var gone = ByPath("Gone.txt");

        _folder.Write("Syllabus.md", "new words", T1);
        File.Delete(_folder.PathOf("Gone.txt"));
        _f.Now = _f.Now.AddMinutes(5);
        Assert.Equal(DriveSyncOutcome.Synced, await Sync());

        var updated = Assert.Single(_f.Resources.GetForFile(_fileId));
        Assert.Equal(syllabus.Id, updated.Id);
        Assert.Equal(new DateTimeOffset(T1), updated.Folder!.ModifiedTime);
        Assert.Contains("new words", IndexText(updated.Id));
        Assert.Null(_f.Resources.GetById(gone.Id));
        // Removals are flagged first, then re-texted rows.
        Assert.Equal([gone.Id, syllabus.Id], _invalidator.Calls);
    }

    [Fact]
    public async Task RemovedSubfolder_RemovesItsGroup()
    {
        _folder.Write(Rel("Week 1", "Reading.txt"), "chapter", T0);
        await Sync();
        Directory.Delete(_folder.PathOf("Week 1"), recursive: true);

        await Sync();

        Assert.Empty(_f.Groups.GetForFile(_fileId));
        Assert.Empty(_f.Resources.GetForFile(_fileId));
    }

    [Fact]
    public async Task MovedRoot_RecordsSourceMissing_AndKeepsTheList()
    {
        _folder.Write("Syllabus.md", "verbs", T0);
        _folder.Write(Rel("Week 1", "Reading.txt"), "chapter", T0);
        await Sync();
        var syncedAt = _f.Now;
        var before = _f.Resources.GetForFile(_fileId).Select(r => r.Id.Value).Order().ToList();
        var moved = _folder.Root + "-moved";
        try
        {
            MoveWithRetry(_folder.Root, moved);

            _f.Now = _f.Now.AddMinutes(5);

            Assert.Equal(DriveSyncOutcome.Failed, await Sync());

            Assert.Equal(
                new FolderLink(_folder.Root, syncedAt, DriveSyncProblem.SourceMissing, _f.Now), FolderFile().Folder);
            Assert.Equal(before, _f.Resources.GetForFile(_fileId).Select(r => r.Id.Value).Order());
            Assert.Single(_f.Groups.GetForFile(_fileId));
            Assert.Empty(_invalidator.Calls);
        }
        finally
        {
            // Back where TempFolder cleans up, or deleted here: the moved folder never leaks.
            if (Directory.Exists(moved))
            {
                try
                {
                    MoveWithRetry(moved, _folder.Root);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Directory.Delete(moved, recursive: true);
                }
            }
        }
    }

    [Fact]
    public async Task UnreadableRoot_RecordsNoAccess_AndKeepsTheList()
    {
        _folder.Write("Syllabus.md", "verbs", T0);
        await Sync();
        _source.Failure = DriveSyncProblem.NoAccess;
        _f.Now = _f.Now.AddMinutes(5);

        Assert.Equal(DriveSyncOutcome.Failed, await Sync());

        Assert.Equal(DriveSyncProblem.NoAccess, FolderFile().Folder!.Problem);
        Assert.Single(_f.Resources.GetForFile(_fileId));
    }

    [Fact]
    public async Task Throttle_CountsFailedAttempts_AndForceBypassesIt()
    {
        _folder.Write("Syllabus.md", "verbs", T0);
        _source.Failure = DriveSyncProblem.NoAccess;
        Assert.Equal(DriveSyncOutcome.Failed, await Sync(force: false));
        var attempts = _source.Reads;

        _f.Now = _f.Now.AddMinutes(1);
        _source.Failure = null;
        Assert.Equal(DriveSyncOutcome.Throttled, await Sync(force: false));
        Assert.Equal(attempts, _source.Reads);

        Assert.Equal(DriveSyncOutcome.Synced, await Sync(force: true));
        var syncedAt = _f.Now;

        _f.Now = syncedAt.Add(FolderSyncService.OpenThrottle).AddSeconds(-1);
        Assert.Equal(DriveSyncOutcome.Throttled, await Sync(force: false));

        _f.Now = syncedAt.Add(FolderSyncService.OpenThrottle);
        Assert.Equal(DriveSyncOutcome.Synced, await Sync(force: false));
        Assert.Equal(_f.Now, FolderFile().Folder!.LastSyncedAt);
        Assert.Equal(DriveSyncService.OpenThrottle, FolderSyncService.OpenThrottle);
    }

    [Fact]
    public async Task ConcurrentRequest_ReturnsAlreadyRunning()
    {
        _folder.Write("Syllabus.md", "verbs", T0);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _source.Gate = gate;

        var first = Task.Run(() => Sync(), Ct);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Patience);
            while (_source.Reads == 0)
            {
                if (first.IsCompleted)
                {
                    Assert.Fail($"The sync ended before reading, with {await first}.");
                }

                await Task.Delay(10, timeout.Token);
            }

            Assert.True(_service.IsSyncing(_fileId));
            Assert.Equal(DriveSyncOutcome.AlreadyRunning, await Sync(force: true).WaitAsync(Patience, Ct));
            Assert.Equal(1, _source.Reads);
        }
        finally
        {
            gate.TrySetResult();
        }

        Assert.Equal(DriveSyncOutcome.Synced, await first.WaitAsync(Patience, Ct));
        Assert.False(_service.IsSyncing(_fileId));
        Assert.Single(_f.Resources.GetForFile(_fileId));
    }

    [Fact]
    public async Task OrdinaryAndDriveFiles_AreNotFolderSynced()
    {
        var drive = _f.CreateService().CreateLinkedFile(_f.Project.Id, "Drive", "root");

        Assert.Equal(DriveSyncOutcome.FileGone, await _service.SyncAsync(_f.File.Id, true, Ct));
        Assert.Equal(DriveSyncOutcome.FileGone, await _service.SyncAsync(drive.Id, true, Ct));
        Assert.Equal(DriveSyncOutcome.FileGone, await _service.SyncAsync(ProjectFileId.New(), true, Ct));
        Assert.Equal(0, _source.Reads);
    }

    [Fact]
    public async Task Sync_WritesNothingToTheFolder()
    {
        _folder.Write("Syllabus.md", "verbs", T0);
        _folder.Write("Poster.pdf", "%PDF", T0);
        _folder.Write(Rel("Week 1", "Reading.txt"), "chapter", T0);
        _folder.Write(Rel("Week 1", "Deep", "More.md"), "more", T0);

        // Folders get a fixed time too: the file system may still be settling a folder's
        // time from the writes above, and that is not the sync's doing.
        foreach (var folder in new[] { Rel("Week 1", "Deep"), "Week 1" })
        {
            Directory.SetLastWriteTimeUtc(_folder.PathOf(folder), T0);
        }

        var before = _folder.Snapshot();

        await Sync();
        _f.Now = _f.Now.AddMinutes(5);
        await Sync();

        Assert.Equal(before, _folder.Snapshot());
    }

    [Fact]
    public async Task Reconcile_IgnoresFolderFiles()
    {
        _folder.Write("Syllabus.md", "verbs", T0);
        await Sync();
        var elsewhere = _f.Storage.Store("Elsewhere", "forged.txt", _f.SourceFile("forged.txt", "x"),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var forged = Resource.Rehydrate(
            ResourceId.New(), _fileId, ResourceKind.Document, "Forged", null, null, "forged.txt",
            elsewhere, _f.Now, ResourceIndexState.Pending, _f.Now, null, null,
            new FolderItem("forged.txt", _f.Now), null, null);
        _f.Resources.Add(forged);
        var before = _f.Resources.GetForFile(_fileId).Select(r => (r.Id, r.StoredPath, r.GroupId)).ToList();

        Assert.Equal(0, _f.Reconciler().Reconcile());

        Assert.Equal(elsewhere, _f.Resources.GetById(forged.Id)!.StoredPath);
        Assert.True(_f.Storage.Exists(elsewhere));
        Assert.Equal(before, _f.Resources.GetForFile(_fileId).Select(r => (r.Id, r.StoredPath, r.GroupId)));
    }

    [Fact]
    public async Task LockedTextFile_KeepsItsRowAndText_AndIsReadAgainOnceFree()
    {
        _folder.Write("Open.txt", "visible", T0);
        var locked = _folder.Write("Locked.md", "busy", T0);
        await Sync();
        var row = ByPath("Locked.md");

        // Changed, then locked by another app before the sync can read it.
        _folder.Write("Locked.md", "busy again", T1);
        _f.Now = _f.Now.AddMinutes(5);
        DriveSyncOutcome outcome;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            outcome = await Sync();
        }

        Assert.Equal(DriveSyncOutcome.Synced, outcome);
        Assert.Equal(DriveSyncProblem.None, FolderFile().Folder!.Problem);
        Assert.Equal(2, _f.Resources.GetForFile(_fileId).Count);
        var kept = ByPath("Locked.md");
        Assert.Equal(row.Id, kept.Id);
        Assert.Equal(new DateTimeOffset(T0), kept.Folder!.ModifiedTime);
        Assert.Equal("Locked.md\nbusy", IndexText(row.Id));
        Assert.Empty(_invalidator.Calls);

        // Free again: the stored time still differs from the file's, so the text is re-read.
        _f.Now = _f.Now.AddMinutes(5);
        Assert.Equal(DriveSyncOutcome.Synced, await Sync());

        var reread = ByPath("Locked.md");
        Assert.Equal(row.Id, reread.Id);
        Assert.Equal(new DateTimeOffset(T1), reread.Folder!.ModifiedTime);
        Assert.Equal("Locked.md\nbusy again", IndexText(row.Id));
        Assert.Equal([row.Id], _invalidator.Calls);
    }

    /// <summary>
    /// A real ACL deny on a top-level subfolder and on a deeper one: neither can be listed, so
    /// everything stored at or below them stays exactly as it was, and nothing new appears.
    /// </summary>
    [Fact]
    public async Task UnlistableSubfolders_KeepEverythingBelowThem_AndAddNothing()
    {
        _folder.Write("Syllabus.md", "verbs", T0);
        _folder.Write(Rel("Week 1", "Reading.txt"), "chapter", T0);
        _folder.Write(Rel("Week 2", "Intro.txt"), "intro", T0);
        _folder.Write(Rel("Week 2", "Deep", "More.md"), "more", T0);
        await Sync();
        var rowsBefore = Rows();
        var groupsBefore = Groups();

        // Added while unreadable: nothing beneath a folder that cannot be listed may appear,
        // and a new top-level folder that cannot be listed gets no group.
        _folder.Write(Rel("Week 1", "Late.txt"), "late", T1);
        _folder.Write(Rel("Week 2", "Deep", "Late.md"), "late", T1);
        _folder.Write(Rel("Week 0", "Early.txt"), "early", T1);
        _f.Now = _f.Now.AddMinutes(5);
        DriveSyncOutcome outcome;
        using (DenyListing(_folder.PathOf("Week 1")))
        using (DenyListing(_folder.PathOf(Rel("Week 2", "Deep"))))
        using (DenyListing(_folder.PathOf("Week 0")))
        {
            outcome = await Sync();
        }

        Assert.Equal(DriveSyncOutcome.Synced, outcome);
        Assert.Equal(DriveSyncProblem.None, FolderFile().Folder!.Problem);
        Assert.Equal(rowsBefore, Rows());
        Assert.Equal(groupsBefore, Groups());
        Assert.Empty(_invalidator.Calls);
    }

    [Fact]
    public async Task AnnotationOnALockedFile_SurvivesTheSync()
    {
        var path = _folder.Write("Essay.md", "Led three DECA teams.", T0);
        await Sync();
        var essay = ByPath("Essay.md");
        var answers = new SqliteAiProvenanceRepository(_f.Database.Factory);
        var provenance = AiProvenance.Create(AiOperationKind.ProjectAnswer, [essay.Id], _f.Now);
        answers.Add(provenance);
        answers.AddAnswer(new AiAnswer(
            Guid.NewGuid(), provenance.Id, _f.Project.Id, "What did I lead?", "Three teams.", _f.Now,
            new PassageAnchor(essay.Id, "DECA", 10)));

        _f.Now = _f.Now.AddMinutes(5);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(DriveSyncOutcome.Synced, await Sync());
        }

        Assert.Equal(essay.Id, ByPath("Essay.md").Id);
        var annotation = Assert.Single(answers.GetAnnotations(essay.Id));
        Assert.Equal(new PassageAnchor(essay.Id, "DECA", 10), annotation.Answer.Anchor);
        Assert.False(annotation.NeedsReview);
        Assert.NotNull(answers.GetAnswerByProvenance(provenance.Id));
    }

    [Fact]
    public async Task Junctions_AreNotFollowed()
    {
        _folder.Write("Syllabus.md", "verbs", T0);
        _folder.Write(Rel("Week 1", "Reading.txt"), "chapter", T0);
        var outside = new TempFolder();
        var links = new[] { _folder.PathOf("Linked"), _folder.PathOf(Rel("Week 1", "Linked")) };
        try
        {
            outside.Write("Elsewhere.txt", "outside", T0);
            outside.Write(Rel("Sub", "Deeper.txt"), "outside", T0);
            foreach (var link in links)
            {
                Junction(link, outside.Root);
            }

            Assert.Equal(DriveSyncOutcome.Synced, await Sync());

            Assert.Equal(
                ["Syllabus.md", Rel("Week 1", "Reading.txt")],
                _f.Resources.GetForFile(_fileId).Select(r => r.Folder!.RelativePath).Order(StringComparer.Ordinal));
            Assert.Equal("Week 1", Assert.Single(_f.Groups.GetForFile(_fileId)).FolderItemPath);
            Assert.Empty(_f.Resources.SearchInProject(_f.Project.Id, "outside"));
        }
        finally
        {
            // The junctions themselves first, so nothing reaches through them into the target.
            foreach (var link in links.Where(Directory.Exists))
            {
                Directory.Delete(link);
            }

            outside.Dispose();
        }
    }

    private List<(ResourceId Id, string Title, ResourceGroupId? GroupId, DateTimeOffset? Modified, DateTimeOffset At, string? Text)> Rows()
        => _f.Resources.GetForFile(_fileId)
            .Select(r => (r.Id, r.Title, r.GroupId, r.Folder?.ModifiedTime, r.ModifiedAt, IndexText(r.Id)))
            .OrderBy(r => r.Id.Value)
            .ToList();

    private List<(ResourceGroupId Id, string Title, int SortOrder, string? Key)> Groups()
        => _f.Groups.GetForFile(_fileId)
            .Select(g => (g.Id, g.Title, g.SortOrder, g.FolderItemPath))
            .OrderBy(g => g.Id.Value)
            .ToList();
}
