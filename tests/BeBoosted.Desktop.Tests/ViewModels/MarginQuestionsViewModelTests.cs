using System.Globalization;
using BeBoosted.Application.Ai;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Ai;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// Margin questions on the File view's model: selecting a passage of a note, pinning it,
/// asking about it, and the annotation cards that answer beside it.
/// </summary>
public sealed class MarginQuestionsViewModelTests
{
    private const string NoteContent =
        "Chapters 9–12 deepen the novel's concern with memory. Notably, the fire motif returns "
        + "at Thornfield, linking Rochester's secrecy to turmoil. By the end of ch. 12, the tension "
        + "is pronounced.";

    private const string Passage = "the fire motif returns at Thornfield,";

    private const string Answer = "The motif appears three times in these chapters.";

    private const string GenericFailure =
        "That didn't save. Settings → About shows your data folder; the log is in its logs subfolder.";

    /// <summary>
    /// Answers every passage question with <see cref="AnswerText"/> and the resources
    /// <see cref="Citations"/> picks, and records how and where it was called.
    /// </summary>
    private sealed class ScriptedProvider : IAiProvider
    {
        private int _calls;

        public string AnswerText { get; set; } = Answer;

        public Func<IReadOnlyList<Resource>> Citations { get; set; } = () => [];

        public Exception? Failure { get; set; }

        /// <summary>When set, the answer waits (up to five seconds) for the test to open it.</summary>
        public ManualResetEventSlim? Gate { get; set; }

        /// <summary>When set, signalled once the answer has recorded its thread.</summary>
        public ManualResetEventSlim? Started { get; set; }

        /// <summary>When set, the answer is held open until the test completes this.</summary>
        public TaskCompletionSource? Hold { get; set; }

        public int Calls => Volatile.Read(ref _calls);

        public int? ThreadId { get; private set; }

        public Task<CaptureExtractionResult> ExtractTasksAsync(
            string message, AiContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(new CaptureExtractionResult([]));

        public Task<TaskMetadataSuggestion> SuggestMetadataAsync(
            string title, AiContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(new TaskMetadataSuggestion(null, null));

        public Task<ProjectAnswerResult> AnswerQuestionAsync(
            ProjectId projectId, string question, CancellationToken cancellationToken = default)
            => Task.FromResult(new ProjectAnswerResult("unused", []));

        public Task<ProjectAnswerResult> AnswerPassageAsync(
            Resource resource,
            string passage,
            string question,
            AiContext context,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            ThreadId = Environment.CurrentManagedThreadId;
            Started?.Set();
            Gate?.Wait(TimeSpan.FromSeconds(5), CancellationToken.None);
            if (Failure is { } failure)
            {
                throw failure;
            }

            var result = new ProjectAnswerResult(AnswerText, Citations());
            return Hold is { } hold ? AnswerWhenReleasedAsync(hold, result) : Task.FromResult(result);
        }

        private static async Task<ProjectAnswerResult> AnswerWhenReleasedAsync(
            TaskCompletionSource hold, ProjectAnswerResult result)
        {
            await hold.Task;
            return result;
        }
    }

    private sealed class Rig
    {
        public required ShellViewModel Shell { get; init; }

        public required ScriptedProvider Provider { get; init; }

        public required InMemoryAiProvenanceRepository Provenance { get; init; }

        public required ResourceId NoteId { get; init; }

        public required ResourceId OtherNoteId { get; init; }

        public required ResourceId LongNoteId { get; init; }

        public required ResourceId LinkId { get; init; }

        public FileDetailViewModel File => Shell.Projects.FileDetail!;

        public Resource ResourceTitled(string title) => File.Resources.Single(row => row.Title == title).Resource;
    }

    private static Rig CreateRig()
    {
        var provider = new ScriptedProvider();
        var provenance = new InMemoryAiProvenanceRepository();
        var shell = TestShell.Create(aiProvider: provider, provenance: provenance);
        var projects = shell.Projects;
        projects.NewProjectName = "English Literature";
        projects.TryCreateProject();
        projects.Detail!.NewFileTitle = "Jane Eyre";
        projects.Detail.TryCreateFile();
        var file = projects.FileDetail!;

        ResourceId AddNote(string title, string content)
        {
            file.NewNoteTitle = title;
            file.NewNoteContent = content;
            Assert.True(file.TryAddNote());
            return file.Resources.Single(row => row.Title == title).Resource.Id;
        }

        var note = AddNote("Ch. 9-12 notes", NoteContent);
        var other = AddNote("Zeta outline", "An outline of the fire scenes.");
        var longNote = AddNote("Long note", string.Join(' ', Enumerable.Repeat("memory", 200)));
        AddNote("Beta draft", "A draft about Thornfield.");
        file.NewLinkTitle = "alpha sources";
        file.NewLinkUrl = "https://example.org/sources";
        Assert.True(file.TryAddLink());
        var link = file.Resources.Single(row => row.Title == "alpha sources").Resource.Id;

        file.SelectResource(note);
        Assert.Equal(note, file.Selected?.Resource.Id);
        return new Rig
        {
            Shell = shell,
            Provider = provider,
            Provenance = provenance,
            NoteId = note,
            OtherNoteId = other,
            LongNoteId = longNote,
            LinkId = link,
        };
    }

    private static void Select(FileDetailViewModel file, string passage)
    {
        var content = file.Selected!.Resource.Content!;
        file.SetTextSelection(content.IndexOf(passage, StringComparison.Ordinal), passage.Length);
    }

    private static void Pin(FileDetailViewModel file, string passage = Passage)
    {
        Select(file, passage);
        file.AskAboutThisCommand.Execute(null);
    }

    private static async Task<AnnotationCardViewModel> AskAsync(Rig rig, string question = "Where else does it appear?")
    {
        Pin(rig.File);
        rig.File.QuestionText = question;
        await rig.File.SubmitQuestionCommand.ExecuteAsync(null);
        return Assert.Single(rig.File.Annotations);
    }

    private static string[] HighlightedTexts(FileDetailViewModel file)
        => [.. file.NoteSegments.Where(segment => segment.IsHighlighted).Select(segment => segment.Text)];

    // Selection

    [Fact]
    public void SelectingTextInANote_EnablesAskAboutThis()
    {
        var rig = CreateRig();

        Select(rig.File, "the fire motif");

        Assert.True(rig.File.CanAskAboutSelection);
        Assert.True(rig.File.AskAboutThisCommand.CanExecute(null));
    }

    [Fact]
    public void AnEmptySelection_DisablesAskAboutThis()
    {
        var rig = CreateRig();
        Select(rig.File, "the fire motif");

        rig.File.SetTextSelection(12, 0);

        Assert.False(rig.File.CanAskAboutSelection);
        Assert.False(rig.File.AskAboutThisCommand.CanExecute(null));
    }

    [Fact]
    public void AWhitespaceOnlySelection_DisablesAskAboutThis()
    {
        var rig = CreateRig();

        rig.File.SetTextSelection(NoteContent.IndexOf(' ', StringComparison.Ordinal), 1);

        Assert.False(rig.File.CanAskAboutSelection);
    }

    [Fact]
    public void SelectingInALink_NeverEnablesAskAboutThis()
    {
        var rig = CreateRig();
        rig.File.SelectResource(rig.LinkId);

        rig.File.SetTextSelection(0, 5);

        Assert.False(rig.File.CanAskAboutSelection);
        Assert.False(rig.File.AskAboutThisCommand.CanExecute(null));
    }

    [Fact]
    public void SelectingText_DoesNotTouchTheAnnotationColumn()
    {
        var rig = CreateRig();
        var changed = new List<string?>();
        rig.File.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Select(rig.File, "the fire motif");
        rig.File.SetTextSelection(0, 0);
        Select(rig.File, "memory");

        Assert.False(rig.File.HasAnnotationColumn);
        Assert.DoesNotContain(nameof(FileDetailViewModel.HasAnnotationColumn), changed);
        Assert.DoesNotContain(nameof(FileDetailViewModel.NoteSegments), changed);
    }

    // Pinning

    [Fact]
    public void Pinning_CopiesThePassage_ShowsTheColumn_HighlightsIt_AndAsksForFocus()
    {
        var rig = CreateRig();
        var focusRequests = 0;
        rig.File.QuestionFocusRequested += () => focusRequests++;
        Assert.False(rig.File.HasAnnotationColumn);

        Pin(rig.File);

        Assert.Equal(
            new PassageRange(NoteContent.IndexOf(Passage, StringComparison.Ordinal), Passage.Length, Passage),
            rig.File.PinnedPassage);
        Assert.True(rig.File.HasAnnotationColumn);
        Assert.Equal([Passage], HighlightedTexts(rig.File));
        Assert.Equal(1, focusRequests);
    }

    [Fact]
    public void Pinning_TrimsTheSelection()
    {
        var rig = CreateRig();

        Select(rig.File, " the fire motif ");
        rig.File.AskAboutThisCommand.Execute(null);

        Assert.Equal(
            new PassageRange(NoteContent.IndexOf("the fire motif", StringComparison.Ordinal), 14, "the fire motif"),
            rig.File.PinnedPassage);
    }

    [Fact]
    public void Unpinning_ClearsThePinAndQuestion_AndHidesTheColumnWhenTheNoteHasNoAnnotations()
    {
        var rig = CreateRig();
        Pin(rig.File);
        rig.File.QuestionText = "Where else?";

        rig.File.UnpinCommand.Execute(null);

        Assert.Null(rig.File.PinnedPassage);
        Assert.Equal(string.Empty, rig.File.QuestionText);
        Assert.False(rig.File.HasAnnotationColumn);
        Assert.Empty(HighlightedTexts(rig.File));
    }

    [Fact]
    public async Task Unpinning_KeepsTheColumn_WhenTheNoteHasAnnotations()
    {
        var rig = CreateRig();
        await AskAsync(rig);
        Pin(rig.File, "the tension");

        rig.File.UnpinCommand.Execute(null);

        Assert.True(rig.File.HasAnnotationColumn);
    }

    // Asking

    [Fact]
    public async Task Asking_AddsACardWithTheHeaderAndAnswer_AndClearsThePinAndQuestion()
    {
        var rig = CreateRig();

        var card = await AskAsync(rig);

        Assert.Equal("AUG 11", card.HeaderText);
        Assert.Equal("Aug 11", card.AccessibleHeader);
        Assert.Equal(Answer, card.AnswerText);
        Assert.True(card.IsPlaced);
        Assert.Equal(NoteContent.IndexOf(Passage, StringComparison.Ordinal), card.Start);
        Assert.Equal(Passage.Length, card.Length);
        Assert.Null(rig.File.PinnedPassage);
        Assert.Equal(string.Empty, rig.File.QuestionText);
        Assert.False(rig.File.IsAsking);
        Assert.True(rig.File.HasAnnotationColumn);
        Assert.Equal([Passage], HighlightedTexts(rig.File));
        Assert.Null(rig.Shell.Failures.Message);
    }

    [Fact]
    public async Task Asking_ReadsTheNotesAnnotationsOnce()
    {
        var rig = CreateRig();
        Pin(rig.File);
        rig.File.QuestionText = "Where else does it appear?";
        var before = rig.Provenance.AnnotationReads;

        await rig.File.SubmitQuestionCommand.ExecuteAsync(null);

        Assert.Equal(before + 1, rig.Provenance.AnnotationReads);
    }

    /// <summary>
    /// The heuristic scores a long passage with many synchronous queries, so the ask leaves
    /// the calling thread. This thread blocks until the provider has recorded its own, so the
    /// two are alive at once and can only be equal if the ask ran inline (when it does, the
    /// provider's five-second gate times out and the comparison fails).
    /// </summary>
    [Fact]
    public async Task TheAskRunsOffTheCallingThread_AndIsAskingCoversIt()
    {
        var rig = CreateRig();
        using var gate = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        rig.Provider.Gate = gate;
        rig.Provider.Started = started;
        Pin(rig.File);
        rig.File.QuestionText = "Where else does it appear?";
        var caller = Environment.CurrentManagedThreadId;

        var asking = rig.File.SubmitQuestionCommand.ExecuteAsync(null);
        var providerStarted = started.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var askingWhileRunning = rig.File.IsAsking;
        gate.Set();
        await asking;

        Assert.True(providerStarted);
        Assert.True(askingWhileRunning);
        Assert.False(rig.File.IsAsking);
        Assert.NotNull(rig.Provider.ThreadId);
        Assert.NotEqual(caller, rig.Provider.ThreadId);
        Assert.Single(rig.File.Annotations);
    }

    [Fact]
    public async Task ASubmitWhileAsking_IsIgnored()
    {
        var rig = CreateRig();
        using var gate = new ManualResetEventSlim();
        rig.Provider.Gate = gate;
        Pin(rig.File);
        rig.File.QuestionText = "Where else does it appear?";

        var first = rig.File.SubmitQuestionCommand.ExecuteAsync(null);
        var second = rig.File.SubmitQuestionCommand.ExecuteAsync(null);
        gate.Set();
        await Task.WhenAll(first, second);

        Assert.Equal(1, rig.Provider.Calls);
        Assert.Single(rig.File.Annotations);
    }

    /// <summary>
    /// Starts an ask that the provider holds open until <paramref name="hold"/> completes, and
    /// returns once the provider has the question, so nothing else runs alongside the test.
    /// </summary>
    private static Task StartHeldAsk(Rig rig, TaskCompletionSource hold)
    {
        using var started = new ManualResetEventSlim();
        rig.Provider.Hold = hold;
        rig.Provider.Started = started;
        Pin(rig.File);
        rig.File.QuestionText = "Where else does it appear?";

        var asking = rig.File.SubmitQuestionCommand.ExecuteAsync(null);
        Assert.True(started.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        rig.Provider.Started = null;
        return asking;
    }

    /// <summary>
    /// A success that lands after the user moved to another note clears only the pin it asked
    /// about. The other note is a copy, so its pin has the same range and text as the one
    /// asked about: only identity tells the two apart.
    /// </summary>
    [Fact]
    public async Task ALateSuccess_AfterSwitchingNotes_KeepsTheNewNotesPinAndQuestion()
    {
        var rig = CreateRig();
        rig.File.NewNoteTitle = "Ch. 9-12 notes, copy";
        rig.File.NewNoteContent = NoteContent;
        Assert.True(rig.File.TryAddNote());
        var copyId = rig.File.Resources.Single(row => row.Title == "Ch. 9-12 notes, copy").Resource.Id;
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asking = StartHeldAsk(rig, hold);

        rig.File.SelectResource(copyId);
        Pin(rig.File);
        var pinned = rig.File.PinnedPassage;
        rig.File.QuestionText = "And in the copy?";
        hold.SetResult();
        await asking;

        Assert.Equal(copyId, rig.File.Selected?.Resource.Id);
        Assert.NotNull(pinned);
        Assert.Same(pinned, rig.File.PinnedPassage);
        Assert.Equal("And in the copy?", rig.File.QuestionText);
        Assert.Empty(rig.File.Annotations);
        Assert.Equal([Passage], HighlightedTexts(rig.File));
        Assert.Null(rig.Shell.Failures.Message);

        rig.File.SelectResource(rig.NoteId);

        Assert.Equal(Answer, Assert.Single(rig.File.Annotations).AnswerText);
    }

    /// <summary>Escape, then the same selection pinned again while the ask runs: that pin is the
    /// user's next question, equal to the asked one but not it, and the success leaves it.</summary>
    [Fact]
    public async Task ALateSuccess_KeepsAnIdenticalPinMadeAfterUnpinning()
    {
        var rig = CreateRig();
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var asking = StartHeldAsk(rig, hold);
        var asked = rig.File.PinnedPassage;

        rig.File.UnpinCommand.Execute(null);
        Pin(rig.File);
        var repinned = rig.File.PinnedPassage;
        hold.SetResult();
        await asking;

        Assert.Equal(asked, repinned);
        Assert.NotNull(repinned);
        Assert.Same(repinned, rig.File.PinnedPassage);
        Assert.Single(rig.File.Annotations);
        Assert.Null(rig.Shell.Failures.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ABlankQuestion_IsIgnored(string question)
    {
        var rig = CreateRig();
        Pin(rig.File);
        rig.File.QuestionText = question;

        await rig.File.SubmitQuestionCommand.ExecuteAsync(null);

        // Ignored, not refused: the service would refuse it too, but through the notice sink.
        Assert.Null(rig.Shell.Failures.Message);
        Assert.Equal(0, rig.Provider.Calls);
        Assert.NotNull(rig.File.PinnedPassage);
        Assert.Empty(rig.File.Annotations);
    }

    [Fact]
    public async Task ASubmitWithNoPin_IsIgnored()
    {
        var rig = CreateRig();
        Select(rig.File, Passage);
        rig.File.QuestionText = "Where else does it appear?";

        await rig.File.SubmitQuestionCommand.ExecuteAsync(null);

        Assert.Equal(0, rig.Provider.Calls);
        Assert.Equal("Where else does it appear?", rig.File.QuestionText);
        Assert.Empty(rig.File.Annotations);
    }

    // Failure

    [Fact]
    public async Task AnOverLongPassage_ReportsTheSentence_AndKeepsThePinAndQuestion()
    {
        var rig = CreateRig();
        rig.File.SelectResource(rig.LongNoteId);
        var content = rig.File.Selected!.Resource.Content!;
        rig.File.SetTextSelection(0, content.Length);
        rig.File.AskAboutThisCommand.Execute(null);
        var pinned = rig.File.PinnedPassage;
        rig.File.QuestionText = "Why so much memory?";

        await rig.File.SubmitQuestionCommand.ExecuteAsync(null);

        Assert.Equal("Select a shorter passage — up to 1,000 characters.", rig.Shell.Failures.Message);
        Assert.NotNull(pinned);
        Assert.Equal(pinned, rig.File.PinnedPassage);
        Assert.Equal("Why so much memory?", rig.File.QuestionText);
        Assert.False(rig.File.IsAsking);
        Assert.Empty(rig.File.Annotations);
        Assert.Equal(0, rig.Provider.Calls);
    }

    [Fact]
    public async Task AFailingProvider_ReportsThroughTheNoticeSink_AndKeepsThePinAndQuestion()
    {
        var rig = CreateRig();
        rig.Provider.Failure = new InvalidOperationException("The model is unreachable.");
        Pin(rig.File);
        var pinned = rig.File.PinnedPassage;
        rig.File.QuestionText = "Where else does it appear?";

        await rig.File.SubmitQuestionCommand.ExecuteAsync(null);

        Assert.Equal(GenericFailure, rig.Shell.Failures.Message);
        Assert.Equal(pinned, rig.File.PinnedPassage);
        Assert.Equal("Where else does it appear?", rig.File.QuestionText);
        Assert.False(rig.File.IsAsking);
        Assert.Empty(rig.File.Annotations);
    }

    // Header and citations

    [Fact]
    public async Task ANeedsReviewAnnotation_HeaderCarriesTheFlag()
    {
        var rig = CreateRig();
        var asked = await AskAsync(rig);
        var record = rig.Provenance.GetAnnotations(rig.NoteId).Single().Answer.ProvenanceId;
        var provenance = rig.Provenance.GetById(record)!;
        provenance.MarkNeedsReview();
        rig.Provenance.Update(provenance);

        rig.File.Refresh();

        var card = Assert.Single(rig.File.Annotations);
        Assert.NotSame(asked, card);
        Assert.Equal("AUG 11 · NEEDS REVIEW", card.HeaderText);
        Assert.Equal("Aug 11 · Needs review", card.AccessibleHeader);
    }

    [Fact]
    public async Task TheHeader_IsWrittenInEnglish_WhateverTheMachinesCulture()
    {
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-FR");
            var rig = CreateRig();

            var asked = await AskAsync(rig);
            Assert.Equal("AUG 11", asked.HeaderText);

            var record = rig.Provenance.GetAnnotations(rig.NoteId).Single().Answer.ProvenanceId;
            var provenance = rig.Provenance.GetById(record)!;
            provenance.MarkNeedsReview();
            rig.Provenance.Update(provenance);
            rig.File.Refresh();

            Assert.Equal("AUG 11 · NEEDS REVIEW", Assert.Single(rig.File.Annotations).HeaderText);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }

    [Fact]
    public async Task Citations_WithTheSameTitleIgnoringCase_AreOrderedById()
    {
        var rig = CreateRig();
        foreach (var title in new[] { "thornfield map", "Thornfield Map" })
        {
            rig.File.NewNoteTitle = title;
            rig.File.NewNoteContent = "A map of the house.";
            Assert.True(rig.File.TryAddNote());
        }

        var lower = rig.ResourceTitled("thornfield map");
        var upper = rig.ResourceTitled("Thornfield Map");
        var (first, second) = lower.Id.Value.CompareTo(upper.Id.Value) < 0 ? (lower, upper) : (upper, lower);
        rig.Provider.Citations = () => [second, first];

        var card = await AskAsync(rig);

        Assert.Equal([first.Title, second.Title], card.Citations.Select(chip => chip.Label));
    }

    [Fact]
    public async Task Citations_AreOrderedByTitle_AndAMissingResourceIsSkipped()
    {
        var rig = CreateRig();
        rig.Provider.Citations = () =>
            [rig.ResourceTitled("Zeta outline"), rig.ResourceTitled("Beta draft"), rig.ResourceTitled("alpha sources")];

        var card = await AskAsync(rig);

        Assert.True(card.HasCitations);
        Assert.Equal(["alpha sources", "Beta draft", "Zeta outline"], card.Citations.Select(chip => chip.Label));

        rig.File.DeleteResource(rig.File.Resources.Single(row => row.Title == "Beta draft"));

        var reloaded = Assert.Single(rig.File.Annotations);
        Assert.Equal(["alpha sources", "Zeta outline"], reloaded.Citations.Select(chip => chip.Label));
    }

    [Fact]
    public async Task OpenSource_OpensTheFirstCitationShown_ThroughShowResource()
    {
        var rig = CreateRig();
        rig.Provider.Citations = () => [rig.ResourceTitled("Zeta outline"), rig.ResourceTitled("alpha sources")];
        var card = await AskAsync(rig);

        Assert.True(card.OpenSourceCommand.CanExecute(null));
        card.OpenSourceCommand.Execute(null);

        Assert.Equal(rig.LinkId, rig.Shell.Projects.FileDetail?.Selected?.Resource.Id);
    }

    [Fact]
    public async Task WithNoCitations_HasCitationsIsFalse_AndOpenSourceCannotRun()
    {
        var rig = CreateRig();

        var card = await AskAsync(rig);

        Assert.False(card.HasCitations);
        Assert.Empty(card.Citations);
        Assert.False(card.OpenSourceCommand.CanExecute(null));
    }

    // Remove

    [Fact]
    public async Task Remove_DeletesTheAnnotation_AndTheCardGoes_WithOneReadPerRefresh()
    {
        var rig = CreateRig();
        var card = await AskAsync(rig);
        var before = rig.Provenance.AnnotationReads;

        card.RemoveCommand.Execute(null);

        Assert.Equal(before + 1, rig.Provenance.AnnotationReads);
        Assert.Empty(rig.File.Annotations);
        Assert.False(rig.File.HasAnnotationColumn);
        Assert.Empty(HighlightedTexts(rig.File));
        Assert.Empty(rig.Provenance.GetAnnotations(rig.NoteId));
        Assert.Null(rig.Shell.Failures.Message);
    }

    // Placement and order

    [Fact]
    public void Cards_PlaceMovedPassagesByText_PutUnplacedFirst_ThenOrderByStartAndCreation()
    {
        var rig = CreateRig();
        var now = new DateTimeOffset(2026, 8, 11, 14, 10, 0, TimeSpan.Zero);
        void Seed(string answer, string text, int offset, DateTimeOffset createdAt)
        {
            var record = AiProvenance.Create(AiOperationKind.ProjectAnswer, [rig.NoteId], createdAt);
            rig.Provenance.AddWithAnswer(record, new AiAnswer(
                Guid.NewGuid(), record.Id, rig.File.Project.Id, "q", answer, createdAt,
                new PassageAnchor(rig.NoteId, text, offset)));
        }

        var tension = NoteContent.IndexOf("the tension", StringComparison.Ordinal);
        var fire = NoteContent.IndexOf("the fire motif", StringComparison.Ordinal);
        Seed("late", "the tension", tension, now);
        Seed("moved", "the fire motif", 0, now.AddMinutes(1));
        Seed("gone", "a vanished passage", 3, now.AddMinutes(2));
        Seed("same start, earlier", "the fire motif returns", fire, now.AddMinutes(-1));

        rig.File.Refresh();

        Assert.Equal(
            ["gone", "same start, earlier", "moved", "late"],
            rig.File.Annotations.Select(card => card.AnswerText));
        var moved = rig.File.Annotations.Single(card => card.AnswerText == "moved");
        Assert.True(moved.IsPlaced);
        Assert.Equal(fire, moved.Start);
        Assert.Equal("the fire motif".Length, moved.Length);
        Assert.False(rig.File.Annotations.Single(card => card.AnswerText == "gone").IsPlaced);
        Assert.Equal(["the fire motif returns", "the tension"], HighlightedTexts(rig.File));
        Assert.Equal(NoteContent, string.Concat(rig.File.NoteSegments.Select(segment => segment.Text)));
    }

    [Fact]
    public void ACardWhosePassageRepeats_HighlightsTheOccurrenceAtItsOffset()
    {
        var rig = CreateRig();
        const string content = "The fire motif opens the chapter. Later, the fire motif returns at Thornfield.";
        rig.File.NewNoteTitle = "Repeats";
        rig.File.NewNoteContent = content;
        Assert.True(rig.File.TryAddNote());
        var noteId = rig.File.Resources.Single(row => row.Title == "Repeats").Resource.Id;
        var first = content.IndexOf("fire motif", StringComparison.Ordinal);
        var second = content.LastIndexOf("fire motif", StringComparison.Ordinal);
        Assert.NotEqual(first, second);
        var createdAt = new DateTimeOffset(2026, 8, 11, 14, 10, 0, TimeSpan.Zero);
        var record = AiProvenance.Create(AiOperationKind.ProjectAnswer, [noteId], createdAt);
        rig.Provenance.AddWithAnswer(record, new AiAnswer(
            Guid.NewGuid(), record.Id, rig.File.Project.Id, "q", "second", createdAt,
            new PassageAnchor(noteId, "fire motif", second)));

        rig.File.SelectResource(noteId);

        var card = Assert.Single(rig.File.Annotations);
        Assert.True(card.IsPlaced);
        Assert.Equal(second, card.Start);
        var highlight = Assert.Single(rig.File.NoteSegments, segment => segment.IsHighlighted);
        Assert.Equal(new NoteSegment("fire motif", true, second), highlight);
    }

    // Switching notes

    [Fact]
    public async Task SwitchingNotes_ClearsTheSelectionPinAndQuestion_AndLoadsTheNewNotesAnnotations()
    {
        var rig = CreateRig();
        await AskAsync(rig);
        Pin(rig.File, "the tension");
        rig.File.QuestionText = "Why tense?";

        rig.File.SelectResource(rig.OtherNoteId);

        Assert.Null(rig.File.PinnedPassage);
        Assert.Equal(string.Empty, rig.File.QuestionText);
        Assert.False(rig.File.CanAskAboutSelection);
        Assert.Empty(rig.File.Annotations);
        Assert.False(rig.File.HasAnnotationColumn);
        Assert.Equal("An outline of the fire scenes.", Assert.Single(rig.File.NoteSegments).Text);

        rig.File.SelectResource(rig.NoteId);

        Assert.Single(rig.File.Annotations);
        Assert.Null(rig.File.PinnedPassage);
    }

    [Fact]
    public async Task SelectingALink_ClearsTheAnnotationsAndSegments()
    {
        var rig = CreateRig();
        await AskAsync(rig);

        rig.File.SelectResource(rig.LinkId);

        Assert.Empty(rig.File.Annotations);
        Assert.Empty(rig.File.NoteSegments);
        Assert.False(rig.File.HasAnnotationColumn);
    }

    [Fact]
    public void ARefreshOfTheSameNote_KeepsThePinAndQuestion()
    {
        var rig = CreateRig();
        Pin(rig.File);
        var pinned = rig.File.PinnedPassage;
        rig.File.QuestionText = "Where else does it appear?";
        var before = rig.Provenance.AnnotationReads;

        rig.File.Refresh();

        Assert.Equal(before + 1, rig.Provenance.AnnotationReads);
        Assert.Equal(pinned, rig.File.PinnedPassage);
        Assert.Equal("Where else does it appear?", rig.File.QuestionText);
        Assert.True(rig.File.HasAnnotationColumn);
        Assert.Equal([Passage], HighlightedTexts(rig.File));
    }
}
