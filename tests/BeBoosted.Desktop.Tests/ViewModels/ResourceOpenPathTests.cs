using BeBoosted.Application.Ai;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Calendar;
using BeBoosted.Domain.Projects;
using BeBoosted.Domain.Tasks;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// One open path for resources: every surface that launches a resource — the File row, the
/// Desk material, and the rows a margin card's Open source or a chat citation chip lands on —
/// opens a folder item's local path through OpenFile, never OpenUrl, and never opens an
/// executable one.
/// </summary>
public sealed class ResourceOpenPathTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 11, 14, 10, 0, TimeSpan.Zero);

    /// <summary>A real file in its own temp folder, deleted with the folder.</summary>
    internal sealed class TempFile : IDisposable
    {
        private readonly string _folder =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"beboosted-open-{Guid.NewGuid():N}");

        public TempFile(string name)
        {
            Directory.CreateDirectory(_folder);
            Path = System.IO.Path.Combine(_folder, name);
            System.IO.File.WriteAllText(Path, "bytes");
        }

        public string Path { get; }

        public void Dispose() => Directory.Delete(_folder, recursive: true);
    }

    internal static Resource FolderItem(ProjectFileId fileId, string title, string path)
        => Resource.CreateFromFolder(
            fileId, title, path, new FolderItem(Path.GetFileName(path), Now), groupId: null, Now);

    /// <summary>Cites whatever <see cref="Citations"/> returns, for a chat question or a passage.</summary>
    private sealed class CitingProvider : IAiProvider
    {
        public Func<IReadOnlyList<Resource>> Citations { get; set; } = () => [];

        public Task<CaptureExtractionResult> ExtractTasksAsync(
            string message, AiContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(new CaptureExtractionResult([]));

        public Task<TaskMetadataSuggestion> SuggestMetadataAsync(
            string title, AiContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(new TaskMetadataSuggestion(null, null));

        public Task<ProjectAnswerResult> AnswerQuestionAsync(
            ProjectId projectId, string question, CancellationToken cancellationToken = default)
            => Task.FromResult(new ProjectAnswerResult("See the reading.", Citations()));

        public Task<ProjectAnswerResult> AnswerPassageAsync(
            Resource resource, string passage, string question, AiContext context,
            CancellationToken cancellationToken = default)
            => Task.FromResult(new ProjectAnswerResult("See the reading.", Citations()));
    }

    private sealed class FileRig
    {
        public FileRig(CitingProvider? provider = null, bool navigateToProjects = false)
        {
            Shell = TestShell.Create(reveal: Reveal, resources: Resources, aiProvider: provider);
            if (navigateToProjects)
            {
                Shell.NavigateCommand.Execute(AppSection.Projects);
            }

            Shell.Projects.NewProjectName = "English Literature";
            Shell.Projects.TryCreateProject();
            Shell.Projects.Detail!.NewFileTitle = "Jane Eyre";
            Shell.Projects.Detail.TryCreateFile();
        }

        public FakeFileReveal Reveal { get; } = new();

        public InMemoryResourceRepository Resources { get; } = new();

        public ShellViewModel Shell { get; }

        public FileDetailViewModel File => Shell.Projects.FileDetail!;

        public Resource AddFolderItem(string title, string path)
        {
            var item = FolderItem(File.File.Id, title, path);
            Resources.Add(item);
            File.Refresh();
            return item;
        }

        public ResourceRowViewModel Row(ResourceId id) => File.Resources.Single(row => row.Resource.Id == id);
    }

    private sealed class DeskRig
    {
        private static readonly DateOnly Today = TestShell.DesignDate;

        public DeskRig()
        {
            Shell = TestShell.Create(
                tasks: Tasks, blocks: Blocks, projects: Projects, files: Files, resources: Resources,
                reveal: Reveal);
            Project = Project.Create("Schoolwork", "#7B8FA6", Now);
            Projects.Add(Project);
            File = ProjectFile.Create(Project.Id, "Reading notes", null, Now);
            Files.Add(File);
        }

        public InMemoryTaskRepository Tasks { get; } = new();

        public InMemoryCalendarBlockRepository Blocks { get; } = new();

        public InMemoryProjectRepository Projects { get; } = new();

        public InMemoryProjectFileRepository Files { get; } = new();

        public InMemoryResourceRepository Resources { get; } = new();

        public FakeFileReveal Reveal { get; } = new();

        public ShellViewModel Shell { get; }

        public Project Project { get; }

        public ProjectFile File { get; }

        /// <summary>Opens the Desk on a session of a task in the project, and opens the File's material.</summary>
        public IReadOnlyList<DeskResourceViewModel> OpenMaterial()
        {
            var task = TaskItem.Create(
                "Read", Now, estimatedDuration: TimeSpan.FromMinutes(90), projectId: Project.Id);
            Tasks.Add(task);
            var session = CalendarBlock.CreateTaskSession(
                task.Id, Today, new TimeOnly(9, 0), new TimeOnly(10, 30), Now);
            Blocks.Add(session);
            Shell.OpenDesk(session.Id, Today);
            var desk = Assert.IsType<DeskViewModel>(Shell.ActiveDesk);
            desk.OpenMaterialCommand.Execute(desk.Materials.Single());
            return desk.OpenFile!.Resources;
        }
    }

    // ---- Surface 1: the File row ----

    [Fact]
    public void FileRow_OpeningAFolderItem_OpensItsLocalPath_NeverAUrl()
    {
        using var disk = new TempFile("Week 3 reading.md");
        var rig = new FileRig();
        var item = rig.AddFolderItem("Week 3 reading", disk.Path);
        var row = rig.Row(item.Id);

        row.OpenExternallyCommand.Execute(null);

        Assert.Equal([disk.Path], rig.Reveal.OpenedFiles);
        Assert.Empty(rig.Reveal.OpenedUrls);
        Assert.Null(row.OpenNotice);
    }

    [Fact]
    public void FileRow_AnExecutableFolderItem_LaunchesNothing()
    {
        using var disk = new TempFile("setup.exe");
        var rig = new FileRig();
        var item = rig.AddFolderItem("setup", disk.Path);
        var row = rig.Row(item.Id);

        Assert.False(row.CanOpenExternally);
        Assert.True(row.CanRevealInFolder);
        row.OpenExternallyCommand.Execute(null);

        Assert.Empty(rig.Reveal.Opened);
    }

    [Fact]
    public void FileRow_AFolderItem_OffersOpenAndShowInFolder_AndRevealsItsLocalPath()
    {
        using var disk = new TempFile("Week 3 reading.md");
        var rig = new FileRig();
        var item = rig.AddFolderItem("Week 3 reading", disk.Path);
        var row = rig.Row(item.Id);

        Assert.True(row.CanOpenExternally);
        Assert.True(row.CanRevealInFolder);
        row.RevealInFolderCommand.Execute(null);

        Assert.Equal([disk.Path], rig.Reveal.Revealed);
        Assert.Equal([disk.Path], rig.Reveal.Opened);
    }

    [Theory]
    [InlineData("Lab report.pdf")]
    [InlineData("Essay.DOCX")]
    [InlineData("Lecture.mp4")]
    public void FileRow_AListedFolderItem_OffersOpenAndShowInFolder_AndOpensItsLocalPath(string name)
    {
        using var disk = new TempFile(name);
        var rig = new FileRig();
        var item = rig.AddFolderItem("file", disk.Path);
        var row = rig.Row(item.Id);

        Assert.True(row.CanOpenExternally);
        Assert.True(row.CanRevealInFolder);
        row.OpenExternallyCommand.Execute(null);

        Assert.Equal([disk.Path], rig.Reveal.OpenedFiles);
        Assert.Empty(rig.Reveal.OpenedUrls);
    }

    [Theory]
    [InlineData("analysis.py")]
    [InlineData("index.html")]
    [InlineData("backup.zip")]
    [InlineData("budget.xlsm")]
    [InlineData("README")]
    [InlineData("data.xyz")]
    public void FileRow_AnUnlistedFolderItem_OffersOnlyShowInFolder_AndLaunchesNothing(string name)
    {
        using var disk = new TempFile(name);
        var rig = new FileRig();
        var item = rig.AddFolderItem("file", disk.Path);
        var row = rig.Row(item.Id);

        row.OpenExternallyCommand.Execute(null);

        Assert.Empty(rig.Reveal.Opened);
        Assert.Null(row.OpenNotice);
        Assert.False(row.CanOpenExternally);
        Assert.True(row.CanRevealInFolder);
        row.RevealInFolderCommand.Execute(null);
        Assert.Equal([disk.Path], rig.Reveal.Revealed);
        Assert.Empty(rig.Reveal.OpenedFiles);
    }

    [Fact]
    public void FileRow_AFolderItemMissingFromDisk_SaysSo_AndLaunchesNothing()
    {
        var rig = new FileRig();
        var gone = Path.Combine(Path.GetTempPath(), $"beboosted-nowhere-{Guid.NewGuid():N}", "Week 3 reading.md");
        var item = rig.AddFolderItem("Week 3 reading", gone);
        var row = rig.Row(item.Id);

        row.OpenExternallyCommand.Execute(null);

        Assert.Equal("The stored file for 'Week 3 reading' is missing from disk.", row.OpenNotice);
        Assert.Empty(rig.Reveal.Opened);
    }

    [Fact]
    public void FileRow_ExistingKinds_OfferWhatTheyAlwaysDid()
    {
        var rig = new FileRig();
        rig.File.NewNoteTitle = "Ch. 9 notes";
        rig.File.NewNoteContent = "Rochester arrives.";
        Assert.True(rig.File.TryAddNote());
        rig.File.NewLinkTitle = "Study guide";
        rig.File.NewLinkUrl = "https://example.org/guide";
        Assert.True(rig.File.TryAddLink());
        rig.File.Import(ResourceKind.Document, [@"C:\anywhere\Syllabus.pdf"]);

        var note = rig.File.Resources.Single(row => row.IsNote);
        var link = rig.File.Resources.Single(row => row.IsLink);
        var document = rig.File.Resources.Single(row => row.IsDocument);

        Assert.Equal((false, false), (note.CanOpenExternally, note.CanRevealInFolder));
        Assert.Equal((true, false), (link.CanOpenExternally, link.CanRevealInFolder));
        Assert.Equal((true, true), (document.CanOpenExternally, document.CanRevealInFolder));
    }

    // ---- Surface 2: the Desk material ----

    [Fact]
    public void DeskMaterial_OpeningAFolderItem_OpensItsLocalPath_NeverAUrl()
    {
        using var disk = new TempFile("Week 3 reading.md");
        var rig = new DeskRig();
        rig.Resources.Add(FolderItem(rig.File.Id, "Week 3 reading", disk.Path));
        var row = Assert.Single(rig.OpenMaterial());

        Assert.True(row.CanOpen);
        row.OpenCommand.Execute(null);

        Assert.Equal([disk.Path], rig.Reveal.OpenedFiles);
        Assert.Empty(rig.Reveal.OpenedUrls);
        Assert.Null(row.OpenNotice);
    }

    [Fact]
    public void DeskMaterial_AnExecutableFolderItem_CannotBeOpened_AndLaunchesNothing()
    {
        using var disk = new TempFile("setup.exe");
        var rig = new DeskRig();
        rig.Resources.Add(FolderItem(rig.File.Id, "setup", disk.Path));
        var row = Assert.Single(rig.OpenMaterial());

        Assert.False(row.CanOpen);
        row.OpenCommand.Execute(null);

        Assert.Empty(rig.Reveal.Opened);
    }

    [Theory]
    [InlineData("Lab report.pdf")]
    [InlineData("Essay.DOCX")]
    [InlineData("Lecture.mp4")]
    public void DeskMaterial_AListedFolderItem_Opens(string name)
    {
        using var disk = new TempFile(name);
        var rig = new DeskRig();
        rig.Resources.Add(FolderItem(rig.File.Id, "file", disk.Path));
        var row = Assert.Single(rig.OpenMaterial());

        Assert.True(row.CanOpen);
        row.OpenCommand.Execute(null);

        Assert.Equal([disk.Path], rig.Reveal.OpenedFiles);
        Assert.Empty(rig.Reveal.OpenedUrls);
    }

    [Theory]
    [InlineData("analysis.py")]
    [InlineData("index.html")]
    [InlineData("backup.zip")]
    [InlineData("budget.xlsm")]
    [InlineData("README")]
    [InlineData("data.xyz")]
    public void DeskMaterial_AnUnlistedFolderItem_CannotBeOpened_AndLaunchesNothing(string name)
    {
        using var disk = new TempFile(name);
        var rig = new DeskRig();
        rig.Resources.Add(FolderItem(rig.File.Id, "file", disk.Path));
        var row = Assert.Single(rig.OpenMaterial());

        row.OpenCommand.Execute(null);

        Assert.Empty(rig.Reveal.Opened);
        Assert.Null(row.OpenNotice);
        Assert.False(row.CanOpen);
    }

    // ---- Surface 3: the margin card's Open source ----

    [Fact]
    public async Task MarginCard_OpenSourceOnAFolderItemCitation_LandsOnItsRow_WhichOpensItsLocalPath()
    {
        using var disk = new TempFile("Week 3 reading.md");
        var provider = new CitingProvider();
        var rig = new FileRig(provider);
        rig.File.NewNoteTitle = "Ch. 9 notes";
        rig.File.NewNoteContent = "The fire motif returns at Thornfield.";
        Assert.True(rig.File.TryAddNote());
        var note = rig.File.Resources.Single(row => row.Title == "Ch. 9 notes").Resource.Id;
        var item = rig.AddFolderItem("Week 3 reading", disk.Path);
        provider.Citations = () => [item];
        rig.File.SelectResource(note);
        rig.File.SetTextSelection(4, "fire motif".Length);
        rig.File.AskAboutThisCommand.Execute(null);
        rig.File.QuestionText = "Where else does it appear?";
        await rig.File.SubmitQuestionCommand.ExecuteAsync(null);
        var card = Assert.Single(rig.File.Annotations);

        card.OpenSourceCommand.Execute(null);

        var selected = rig.Shell.Projects.FileDetail?.Selected;
        Assert.Equal(item.Id, selected?.Resource.Id);
        selected!.OpenExternallyCommand.Execute(null);
        Assert.Equal([disk.Path], rig.Reveal.OpenedFiles);
        Assert.Empty(rig.Reveal.OpenedUrls);
    }

    // ---- Surface 4: the chat citation chip ----

    [Fact]
    public async Task ChatCitation_OnAFolderItem_LandsOnItsRow_WhichOpensItsLocalPath()
    {
        using var disk = new TempFile("Week 3 reading.md");
        var provider = new CitingProvider();
        var rig = new FileRig(provider, navigateToProjects: true);
        var item = rig.AddFolderItem("Week 3 reading", disk.Path);
        provider.Citations = () => [item];
        rig.Shell.Chat.InputText = "What does the week 3 reading say?";
        await rig.Shell.Chat.SubmitCommand.ExecuteAsync(null);
        var answer = Assert.IsType<ChatAssistantMessageViewModel>(rig.Shell.Chat.Items[^1]);
        var chip = Assert.Single(answer.Citations);

        chip.OpenCommand.Execute(null);

        Assert.True(rig.Shell.Projects.IsFileVisible);
        var selected = rig.Shell.Projects.FileDetail?.Selected;
        Assert.Equal(item.Id, selected?.Resource.Id);
        selected!.OpenExternallyCommand.Execute(null);
        Assert.Equal([disk.Path], rig.Reveal.OpenedFiles);
        Assert.Empty(rig.Reveal.OpenedUrls);
    }
}
