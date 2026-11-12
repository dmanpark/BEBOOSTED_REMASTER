using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Ai;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain;
using BeBoosted.Domain.Ai;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// Margin questions as the window renders them: a note's passage selected with the pointer,
/// pinned from the reading pane's header row or the note's context menu, asked about from the
/// field at the foot of the annotation column, and answered by a card beside the passage.
/// Setup (the project, the File, the note, seeded annotations) goes through view-model entry
/// points; every action under test starts at a rendered control, and every assertion reads
/// what the window shows.
/// </summary>
public sealed class MarginQuestionsUiTests
{
    private const string NoteTitle = "Ch. 9-12 notes";

    private const string NoteContent =
        "Chapters 9–12 deepen the novel’s concern with memory, desire, and the boundaries of the "
        + "self. Jane’s growing attachment to Rochester is rendered through a more introspective and "
        + "hesitant voice, which complicates the earlier sense of emotional clarity. The narrative also "
        + "spends more time at Thornfield, allowing the house to function not only as a setting but as "
        + "a kind of moral and psychological space.\n\n"
        + "A key thread in these chapters is the way the past presses into the present, especially "
        + "through recurring images and disrupted memories. Notably, the fire motif returns at "
        + "Thornfield, linking Rochester’s secrecy to broader questions of turmoil and concealment. The "
        + "scene also suggests that what is contained within the house cannot remain hidden "
        + "indefinitely, anticipating the later revelation in the novel.\n\n"
        + "By the end of ch. 12, the tension between affection and unease is pronounced. Jane "
        + "recognizes the depth of her feeling for Rochester, yet the narrative continues to withhold "
        + "key information, maintaining an atmosphere of uncertainty. These chapters therefore mark a "
        + "transition from growing intimacy to the first clear signs of the novel’s central conflict.";

    private const string Passage = "the fire motif returns at Thornfield,";

    private const string NextPassage = "linking Rochester’s secrecy";

    private const string LastPassage = "the tension between affection and unease";

    private const string Placeholder = "Ask about the selected passage…";

    private static readonly DateTimeOffset Nov6 = new(2026, 11, 6, 15, 0, 0, TimeSpan.Zero);

    private sealed record Fixture(
        MainWindow Window,
        ShellViewModel Shell,
        FileDetailViewModel File,
        InMemoryAiProvenanceRepository Provenance,
        FakeClock Clock,
        ResourceId NoteId) : IDisposable
    {
        /// <summary>Every test closes the window it opened, pass or fail: an open window keeps
        /// its placement and view-model subscriptions alive for the rest of the session.</summary>
        public void Dispose() => Window.Close();
    }

    /// <summary>English Literature → Jane Eyre, open on the note, as the app opens it.</summary>
    private static Fixture Open(double width = 1440, double height = 960, IAiProvider? provider = null)
    {
        var provenance = new InMemoryAiProvenanceRepository();
        var clock = new FakeClock(TestShell.DesignDate);
        var shell = TestShell.Create(provenance: provenance, clock: clock, aiProvider: provider);
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        var projects = shell.Projects;
        projects.NewProjectName = "English Literature";
        Assert.True(projects.TryCreateProject());
        projects.Detail!.NewFileTitle = "Jane Eyre";
        Assert.True(projects.Detail.TryCreateFile());
        var file = projects.FileDetail!;
        var noteId = AddNote(file, NoteTitle, NoteContent);
        file.SelectResource(noteId);
        Render(window);
        return new Fixture(window, shell, file, provenance, clock, noteId);
    }

    private static ResourceId AddNote(FileDetailViewModel file, string title, string content)
    {
        file.NewNoteTitle = title;
        file.NewNoteContent = content;
        Assert.True(file.TryAddNote());
        return file.Resources.Single(row => row.Title == title).Resource.Id;
    }

    /// <summary>An annotation on the open note, as the service would have saved it.</summary>
    private static AiProvenanceId Seed(
        Fixture fixture, string text, int offset, string answer, DateTimeOffset createdAt, params ResourceId[] cited)
    {
        var record = AiProvenance.Create(AiOperationKind.ProjectAnswer, [fixture.NoteId, .. cited], createdAt);
        fixture.Provenance.AddWithAnswer(record, new AiAnswer(
            Guid.NewGuid(), record.Id, fixture.File.Project.Id, "q", answer, createdAt,
            new PassageAnchor(fixture.NoteId, text, offset)));
        return record.Id;
    }

    private static AiProvenanceId SeedAt(Fixture fixture, string text, string answer)
        => Seed(fixture, text, NoteContent.IndexOf(text, StringComparison.Ordinal), answer, Nov6);

    private static void ShowSeeded(Fixture fixture)
    {
        fixture.File.Refresh();
        Render(fixture.Window);
    }

    private static void Render(TopLevel window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
    }

    // ---- rendered-control lookup -------------------------------------------------

    private static IEnumerable<T> Visible<T>(Visual root) where T : Visual
        => root.GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);

    private static SelectableTextBlock NoteText(Visual root)
        => Visible<SelectableTextBlock>(root).Single(block => block.Name == "NoteText");

    private static Button? AskButton(Visual root)
        => Visible<Button>(root).SingleOrDefault(b => AutomationProperties.GetName(b) == "Ask about this");

    private static bool ColumnShows(Visual root)
        => Visible<Control>(root).Any(control => control.Name == "AnnotationColumn");

    private static TextBox QuestionField(Visual root)
        => Visible<TextBox>(root).Single(box => box.Name == "QuestionField");

    private static List<Border> Cards(Visual root)
        => [.. Visible<Border>(root).Where(border => border.Name == "AnnotationCard")];

    private static Border CardAnswering(Visual root, string answer)
        => Cards(root).Single(card => card.DataContext is AnnotationCardViewModel { AnswerText: var text } && text == answer);

    private static IBrush LimeWash(Visual anchor)
    {
        Assert.True(anchor.TryFindResource("BrushLimeWash", out var brush));
        return Assert.IsAssignableFrom<IBrush>(brush);
    }

    /// <summary>Every run of the note as (start, text, highlighted), in order.</summary>
    private static List<(int Start, string Text, bool Lime)> Runs(SelectableTextBlock note)
    {
        var lime = LimeWash(note);
        var runs = new List<(int, string, bool)>();
        var position = 0;
        foreach (var inline in note.Inlines ?? [])
        {
            var run = Assert.IsType<Run>(inline);
            var text = run.Text ?? string.Empty;
            runs.Add((position, text, ReferenceEquals(run.Background, lime)));
            position += text.Length;
        }

        return runs;
    }

    private static List<(int Start, string Text)> LimeRuns(SelectableTextBlock note)
        => [.. Runs(note).Where(run => run.Lime).Select(run => (run.Start, run.Text))];

    private static IInputElement? Focused(TopLevel window) => window.FocusManager?.GetFocusedElement();

    /// <summary>The name a screen reader is given: through the control's automation peer, not
    /// just the attached property.</summary>
    private static string PeerName(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    private static Rect BoundsIn(Visual visual, Visual host)
        => new(visual.TranslatePoint(default, host)!.Value, visual.Bounds.Size);

    private static ListBoxItem RowItem(Visual root, string title)
        => Visible<ListBoxItem>(root).Single(item => item.DataContext is ResourceRowViewModel row && row.Title == title);

    private static ScrollViewer ReadingPane(Visual root)
        => Visible<ScrollViewer>(root).Single(viewer => viewer.Name == "ReadingPane");

    // ---- input ---------------------------------------------------------------------

    private static void Click(TopLevel host, Control control)
    {
        var point = control.TranslatePoint(
            new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host)!.Value;
        ClickAt(host, point);
    }

    private static void ClickAt(TopLevel host, Point point, MouseButton button = MouseButton.Left)
    {
        host.MouseDown(point, button);
        host.MouseUp(point, button);
        Render(host);
    }

    /// <summary>The window point over the left half of the character at <paramref name="index"/>.</summary>
    private static Point CharacterPoint(SelectableTextBlock note, int index, Visual host)
    {
        var caret = note.TextLayout.HitTestTextPosition(index);
        return note.TranslatePoint(new Point(caret.X + 1, caret.Y + caret.Height / 2), host)!.Value;
    }

    /// <summary>Selects a passage of the note by dragging across it with the left button.</summary>
    private static void DragSelect(MainWindow window, string passage, bool backwards = false)
    {
        var note = NoteText(window);
        var start = NoteContent.IndexOf(passage, StringComparison.Ordinal);
        var from = CharacterPoint(note, start, window);
        var to = CharacterPoint(note, start + passage.Length, window);
        if (backwards)
        {
            (from, to) = (to, from);
        }

        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2), RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        Render(window);

        Assert.Equal(start, Math.Min(note.SelectionStart, note.SelectionEnd));
        Assert.Equal(start + passage.Length, Math.Max(note.SelectionStart, note.SelectionEnd));
    }

    private static void Press(MainWindow window, Key key, PhysicalKey physical)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, keySymbol: null);
        Render(window);
    }

    /// <summary>Pins <paramref name="passage"/> through the header-row button, by pointer.</summary>
    private static void Pin(MainWindow window, string passage = Passage)
    {
        DragSelect(window, passage);
        Click(window, AskButton(window)!);
    }

    private static async Task SettleAsync(Fixture fixture, Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!done() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken);
            Dispatcher.UIThread.RunJobs();
        }

        Render(fixture.Window);
    }

    // ---- selecting ---------------------------------------------------------------------

    [AvaloniaFact]
    public void SelectingAPassage_EnablesAskAboutThis_WithoutShowingTheColumnOrMovingTheNote()
    {
        using var fixture = Open();
        var window = fixture.Window;
        var note = NoteText(window);
        var noteBorder = Assert.IsType<Border>(note.Parent);
        var titleRow = window.GetVisualDescendants().OfType<TextBlock>()
            .Single(block => block.Name == "SelectedResourceTitle").GetVisualParent<Control>()!;

        var ask = AskButton(window);
        Assert.NotNull(ask);
        Assert.Equal("Ask about this", ask.Content);
        Assert.False(ask.IsEffectivelyEnabled);
        Assert.False(ColumnShows(window));

        // An unannotated note keeps the full width of the reading pane, as it always has.
        Assert.Equal(titleRow.Bounds.Width, noteBorder.Bounds.Width, 0.5);
        var widthBefore = note.Bounds.Width;
        var heightBefore = note.Bounds.Height;

        DragSelect(window, Passage);

        Assert.True(ask.IsEffectivelyEnabled);
        Assert.False(ColumnShows(window));
        Assert.Equal(widthBefore, note.Bounds.Width);
        Assert.Equal(heightBefore, note.Bounds.Height);
        Assert.Empty(LimeRuns(note));
    }

    [AvaloniaFact]
    public void TheNotesTextIsItsContentExactly_InTheSerifAtTheReadingSize()
    {
        using var fixture = Open();
        var note = NoteText(fixture.Window);

        Assert.Equal(NoteContent, string.Concat(Runs(note).Select(run => run.Text)));
        Assert.Contains("serif", note.Classes);
        Assert.Equal(22, note.LineHeight);
        Assert.Equal(TextWrapping.Wrap, note.TextWrapping);
        Assert.True(note.TryFindResource("FontSerif", out var serif));
        Assert.Equal(serif, note.FontFamily);
        Assert.True(note.TryFindResource("TextSizeBodyLarge", out var size));
        Assert.Equal(size, note.FontSize);
    }

    [AvaloniaFact]
    public void AskAboutThis_IsOfferedForNotesOnly()
    {
        using var fixture = Open();
        fixture.File.NewLinkTitle = "Sources";
        fixture.File.NewLinkUrl = "https://example.org/sources";
        Assert.True(fixture.File.TryAddLink());
        fixture.File.SelectResource(fixture.File.Resources.Single(row => row.Title == "Sources").Resource.Id);
        Render(fixture.Window);

        Assert.Null(AskButton(fixture.Window));
        Assert.False(ColumnShows(fixture.Window));
    }

    // ---- pinning ---------------------------------------------------------------------

    [AvaloniaFact]
    public void AskAboutThis_PinsThePassageInLimeWash_AndShowsTheColumnWithTheFieldFocused()
    {
        using var fixture = Open();
        var window = fixture.Window;

        Pin(window);

        var note = NoteText(window);
        var start = NoteContent.IndexOf(Passage, StringComparison.Ordinal);
        Assert.Equal([(start, Passage)], LimeRuns(note));
        Assert.True(ColumnShows(window));
        var field = QuestionField(window);
        Assert.Equal(Placeholder, field.PlaceholderText);
        Assert.Equal(Placeholder, PeerName(field));
        Assert.Same(field, Focused(window));
        Assert.Empty(Cards(window));
    }

    [AvaloniaFact]
    public void ADragFromRightToLeft_PinsTheSamePassage()
    {
        using var fixture = Open();
        var window = fixture.Window;

        DragSelect(window, Passage, backwards: true);
        Assert.True(NoteText(window).SelectionStart > NoteText(window).SelectionEnd, "the drag was not reversed");
        Click(window, AskButton(window)!);

        var start = NoteContent.IndexOf(Passage, StringComparison.Ordinal);
        Assert.Equal([(start, Passage)], LimeRuns(NoteText(window)));
    }

    [AvaloniaFact]
    public void Escape_InTheField_Unpins_AndTheColumnHides()
    {
        using var fixture = Open();
        var window = fixture.Window;
        Pin(window);
        window.KeyTextInput("Where else");
        Assert.Same(QuestionField(window), Focused(window));

        Press(window, Key.Escape, PhysicalKey.Escape);

        Assert.Null(fixture.File.PinnedPassage);
        Assert.Equal(string.Empty, fixture.File.QuestionText);
        Assert.Empty(LimeRuns(NoteText(window)));
        Assert.False(ColumnShows(window));
    }

    [AvaloniaFact]
    public void TheNotesContextMenu_KeepsCopy_AndOffersAskAboutThis()
    {
        using var fixture = Open();
        var window = fixture.Window;
        DragSelect(window, Passage);
        var note = NoteText(window);
        var start = NoteContent.IndexOf(Passage, StringComparison.Ordinal);

        ClickAt(window, CharacterPoint(note, start + 4, window), MouseButton.Right);

        var menu = Assert.IsType<MenuFlyout>(note.ContextFlyout);
        Assert.True(menu.IsOpen, "right-clicking the selection did not open the note's context menu");
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["Copy", "Ask about this"], items.Select(item => item.Header as string));
        Assert.True(items[0].IsEffectivelyEnabled, "Copy is not offered for a selection");

        var ask = items[1];
        Assert.True(ask.IsEffectivelyEnabled);
        Click(TopLevel.GetTopLevel(ask)!, ask);
        Render(window);

        Assert.Equal([(start, Passage)], LimeRuns(NoteText(window)));
        Assert.True(ColumnShows(window));
        Assert.False(menu.IsOpen);
        Assert.Same(QuestionField(window), Focused(window));
    }

    // ---- asking ---------------------------------------------------------------------

    [AvaloniaFact]
    public async Task TypingAQuestionAndPressingEnter_AddsACardWithTheHeader_BesideTheHighlightedPassage()
    {
        using var fixture = Open();
        var window = fixture.Window;
        Pin(window);

        window.KeyTextInput("Where else does the fire appear?");
        Press(window, Key.Enter, PhysicalKey.Enter);
        await SettleAsync(fixture, () => fixture.File.Annotations.Count == 1 && !fixture.File.IsAsking);

        var card = Assert.Single(Cards(window));
        var expected = fixture.Clock.Now.LocalDateTime
            .ToString("MMM d", CultureInfo.GetCultureInfo("en-US")).ToUpperInvariant();
        Assert.Contains(Visible<TextBlock>(card), block => block.Text == expected);
        Assert.True(ControlAutomationPeer.CreatePeerForElement(card).IsContentElement(), "the card is not a content element");
        Assert.Equal(expected, PeerName(card).ToUpperInvariant());
        Assert.Contains(Visible<TextBlock>(card), block => block.Text == fixture.File.Annotations[0].AnswerText);

        var start = NoteContent.IndexOf(Passage, StringComparison.Ordinal);
        Assert.Equal([(start, Passage)], LimeRuns(NoteText(window)));
        Assert.Equal(string.Empty, QuestionField(window).Text ?? string.Empty);
    }

    [AvaloniaFact]
    public async Task WhileAsking_TheFieldIsDisabled_AndSaysAsking()
    {
        var provider = new HeldProvider();
        using var fixture = Open(provider: provider);
        var window = fixture.Window;
        Pin(window);
        window.KeyTextInput("Where else?");
        Press(window, Key.Enter, PhysicalKey.Enter);
        await SettleAsync(fixture, () => provider.Asked);

        var field = QuestionField(window);
        Assert.False(field.IsEffectivelyEnabled);
        Assert.Contains(Visible<TextBlock>(window), block => block.Text == "Asking…");

        provider.Release();
        await SettleAsync(fixture, () => !fixture.File.IsAsking);

        Assert.True(QuestionField(window).IsEffectivelyEnabled);
        Assert.DoesNotContain(Visible<TextBlock>(window), block => block.Text == "Asking…");
        Assert.Single(Cards(window));
    }

    [AvaloniaFact]
    public async Task WhileAsking_ALongQuestionNeverRunsUnderAsking()
    {
        const string LongQuestion = "Where else in these chapters does the fire motif appear?";
        Assert.True(LongQuestion.Length >= 40);
        var provider = new HeldProvider();
        using var fixture = Open(provider: provider);
        var window = fixture.Window;
        Pin(window);
        window.KeyTextInput(LongQuestion);
        Press(window, Key.Enter, PhysicalKey.Enter);
        await SettleAsync(fixture, () => provider.Asked);

        var field = QuestionField(window);
        Assert.Equal(LongQuestion, field.Text);
        var label = BoundsIn(Visible<TextBlock>(window).Single(block => block.Text == "Asking…"), window);
        var textArea = BoundsIn(field.GetVisualDescendants().OfType<ScrollViewer>().Single(), window);
        var shownText = BoundsIn(field.GetVisualDescendants().OfType<TextPresenter>().Single(), window)
            .Intersect(textArea);

        Assert.False(shownText.Intersects(label), $"the question's text {shownText} runs under Asking… {label}");
        Assert.True(textArea.Right <= label.Left + 0.5, $"the text area ends at {textArea.Right}, Asking… starts at {label.Left}");

        provider.Release();
        await SettleAsync(fixture, () => !fixture.File.IsAsking);
    }

    [AvaloniaFact]
    public async Task AFailedAsk_GivesTheFieldItsFocusBack_WithThePinAndTheQuestion()
    {
        var provider = new HeldProvider(new InvalidOperationException("The model is unreachable."));
        using var fixture = Open(provider: provider);
        var window = fixture.Window;
        Pin(window);
        window.KeyTextInput("Where else?");
        Press(window, Key.Enter, PhysicalKey.Enter);
        await SettleAsync(fixture, () => provider.Asked);
        Assert.NotSame(QuestionField(window), Focused(window));

        provider.Release();
        await SettleAsync(fixture, () => !fixture.File.IsAsking);

        var field = QuestionField(window);
        Assert.Empty(Cards(window));
        Assert.NotNull(fixture.File.PinnedPassage);
        Assert.Equal("Where else?", field.Text);
        Assert.True(field.IsEffectivelyEnabled);
        Assert.Same(field, Focused(window));
    }

    // ---- cards ---------------------------------------------------------------------

    [AvaloniaFact]
    public void ANeedsReviewAnnotation_ShowsTheFlagInItsHeader()
    {
        using var fixture = Open();
        var id = SeedAt(fixture, Passage, "The motif appears three times.");
        var record = fixture.Provenance.GetById(id)!;
        record.MarkNeedsReview();
        fixture.Provenance.Update(record);
        ShowSeeded(fixture);

        var card = Assert.Single(Cards(fixture.Window));
        Assert.Contains(Visible<TextBlock>(card), block => block.Text == "NOV 6 · NEEDS REVIEW");
        Assert.True(ControlAutomationPeer.CreatePeerForElement(card).IsContentElement(), "the card is not a content element");
        Assert.Equal("Nov 6 · Needs review", PeerName(card));
    }

    [AvaloniaFact]
    public void ACard_ShowsItsCitations_AndOpenSourceOpensTheFirst()
    {
        using var fixture = Open();
        var cited = AddNote(fixture.File, "Thornfield passages", "Fire, the dream, the attic.");
        fixture.File.SelectResource(fixture.NoteId);
        Seed(fixture, Passage, NoteContent.IndexOf(Passage, StringComparison.Ordinal),
            "The motif appears three times.", Nov6, cited);
        ShowSeeded(fixture);

        var card = Assert.Single(Cards(fixture.Window));
        Assert.Contains(Visible<TextBlock>(card), block => block.Text == "Thornfield passages");

        // The actions are mono labels in pencil gray, as drawn.
        var openSource = Visible<Button>(card).Single(button => AutomationProperties.GetName(button) == "Open source");
        var label = Visible<TextBlock>(openSource).Single(block => block.Text == "Open source");
        Assert.True(card.TryFindResource("FontMono", out var mono));
        Assert.Equal(mono, label.FontFamily);
        Assert.True(card.TryFindResource("BrushPencilGray", out var gray));
        Assert.Same(gray, label.Foreground);

        // Named for a screen reader through their peers.
        Assert.Equal("Open source", PeerName(openSource));
        Assert.Equal("Remove", PeerName(
            Visible<Button>(card).Single(button => AutomationProperties.GetName(button) == "Remove")));

        Click(fixture.Window, openSource);

        // Opened the way a chat chip opens it: ShowResource reopens the File on that resource.
        Assert.Equal(cited, fixture.Shell.Projects.FileDetail?.Selected?.Resource.Id);
        Assert.Equal("Thornfield passages", Visible<TextBlock>(fixture.Window)
            .Single(block => block.Name == "SelectedResourceTitle").Text);
    }

    [AvaloniaFact]
    public void ACardWithNoCitations_OffersNoOpenSource()
    {
        using var fixture = Open();
        SeedAt(fixture, Passage, "Nothing else in this project mentions it.");
        ShowSeeded(fixture);

        var card = Assert.Single(Cards(fixture.Window));
        Assert.DoesNotContain(Visible<Button>(card), button => AutomationProperties.GetName(button) == "Open source");
        Assert.Contains(Visible<Button>(card), button => AutomationProperties.GetName(button) == "Remove");
    }

    [AvaloniaFact]
    public void Remove_TakesTheCardAndItsHighlightAway()
    {
        using var fixture = Open();
        SeedAt(fixture, Passage, "The motif appears three times.");
        ShowSeeded(fixture);
        var window = fixture.Window;
        Assert.NotEmpty(LimeRuns(NoteText(window)));
        var card = Assert.Single(Cards(window));

        Click(window, Visible<Button>(card).Single(button => AutomationProperties.GetName(button) == "Remove"));

        Assert.Empty(Cards(window));
        Assert.Empty(LimeRuns(NoteText(window)));
        Assert.False(ColumnShows(window));
        Assert.Empty(fixture.Provenance.GetAnnotations(fixture.NoteId));
    }

    [AvaloniaFact]
    public void AMovedPassage_IsFoundByItsText()
    {
        using var fixture = Open();
        Seed(fixture, Passage, 3, "Saved before the note was edited.", Nov6);
        ShowSeeded(fixture);

        var start = NoteContent.IndexOf(Passage, StringComparison.Ordinal);
        Assert.Equal([(start, Passage)], LimeRuns(NoteText(fixture.Window)));
        Assert.Single(Cards(fixture.Window));
    }

    [AvaloniaFact]
    public void BesideTheColumn_TheNoteKeepsAReadableMeasure_EvenAt1280()
    {
        using var fixture = Open(1280, 800);
        SeedAt(fixture, Passage, "first");
        ShowSeeded(fixture);

        // The column is 280; the note beside it is never narrower than that.
        Assert.True(NoteText(fixture.Window).Bounds.Width >= 280,
            $"the note is {NoteText(fixture.Window).Bounds.Width}px wide beside the column");
    }

    [AvaloniaFact]
    public void WithoutTheColumn_TheFileKeepsItsListAndPaneSplit()
    {
        using var fixture = Open();
        var pane = Visible<ScrollViewer>(fixture.Window).Single(viewer => viewer.Name == "ReadingPane");
        var folio = Assert.IsType<Grid>(pane.Parent);
        Assert.Equal(folio.Bounds.Width / 2.15, pane.Bounds.Width, 1.0);

        SeedAt(fixture, Passage, "first");
        ShowSeeded(fixture);
        Click(fixture.Window, Visible<Button>(Assert.Single(Cards(fixture.Window)))
            .Single(button => AutomationProperties.GetName(button) == "Remove"));

        Assert.False(ColumnShows(fixture.Window));
        Assert.Equal(folio.Bounds.Width / 2.15, pane.Bounds.Width, 1.0);
    }

    [AvaloniaFact]
    public void SwitchingToAnUnannotatedNote_DropsTheHighlightAndTheColumn_AndSwitchingBackRestoresThem()
    {
        const string OtherTitle = "Reading list";
        const string OtherContent = "Villette next, then Shirley; Wide Sargasso Sea alongside Jane Eyre.";
        using var fixture = Open();
        AddNote(fixture.File, OtherTitle, OtherContent);
        fixture.File.SelectResource(fixture.NoteId);
        SeedAt(fixture, Passage, "first");
        ShowSeeded(fixture);
        var window = fixture.Window;
        var start = NoteContent.IndexOf(Passage, StringComparison.Ordinal);
        Assert.Equal([(start, Passage)], LimeRuns(NoteText(window)));
        Assert.Single(Cards(window));
        Assert.True(ColumnShows(window));

        Click(window, RowItem(window, OtherTitle));

        Assert.Equal(OtherTitle, fixture.File.Selected?.Title);
        var note = NoteText(window);
        Assert.Equal(OtherContent, string.Concat(Runs(note).Select(run => run.Text)));
        Assert.Empty(LimeRuns(note));
        Assert.False(ColumnShows(window));
        var pane = ReadingPane(window);
        var folio = Assert.IsType<Grid>(pane.Parent);
        Assert.Equal(folio.Bounds.Width / 2.15, pane.Bounds.Width, 1.0);
        var titleRow = Visible<TextBlock>(window)
            .Single(block => block.Name == "SelectedResourceTitle").GetVisualParent<Control>()!;
        Assert.Equal(titleRow.Bounds.Width, Assert.IsType<Border>(note.Parent).Bounds.Width, 0.5);

        Click(window, RowItem(window, NoteTitle));

        Assert.Equal(NoteTitle, fixture.File.Selected?.Title);
        Assert.Equal([(start, Passage)], LimeRuns(NoteText(window)));
        Assert.True(ColumnShows(window));
        Assert.Contains(Visible<TextBlock>(Assert.Single(Cards(window))), block => block.Text == "first");
    }

    // ---- placement ---------------------------------------------------------------------

    private static double LineTop(SelectableTextBlock note, int index, Visual host)
        => note.TranslatePoint(new Point(0, note.TextLayout.HitTestTextPosition(index).Top), host)!.Value.Y;

    private static double Top(Control control, Visual host) => control.TranslatePoint(default, host)!.Value.Y;

    [AvaloniaFact]
    public void EachCard_SitsLevelWithItsPassage_PushedDownSoNoneOverlap_UnplacedAtTheTop()
    {
        using var fixture = Open();
        SeedAt(fixture, Passage, "first");
        SeedAt(fixture, NextPassage, "second");
        SeedAt(fixture, LastPassage, "third");
        Seed(fixture, "a passage the note no longer has", 0, "gone", Nov6);
        ShowSeeded(fixture);
        var window = fixture.Window;
        var note = NoteText(window);

        var gone = CardAnswering(window, "gone");
        var first = CardAnswering(window, "first");
        var second = CardAnswering(window, "second");
        var third = CardAnswering(window, "third");
        var column = Visible<Control>(window).Single(control => control.Name == "AnnotationColumn");

        Assert.Equal(Top(column, window), Top(gone, window), 0.5);
        Assert.True(Top(first, window) >= Top(gone, window) + gone.Bounds.Height);
        var firstLine = LineTop(note, NoteContent.IndexOf(Passage, StringComparison.Ordinal), window);
        Assert.True(Top(first, window) >= firstLine - 0.5, "the first card sits above its passage");
        Assert.True(Top(second, window) >= Top(first, window) + first.Bounds.Height, "the second card overlaps the first");

        // Level with its own line, unless the card above reaches past it: then just below that.
        var lastLine = LineTop(note, NoteContent.IndexOf(LastPassage, StringComparison.Ordinal), window);
        var belowSecond = Top(second, window) + second.Bounds.Height + 10;
        Assert.Equal(Math.Max(lastLine, belowSecond), Top(third, window), 0.5);
    }

    [AvaloniaFact]
    public void ACardWithRoomBesideItsPassage_SitsExactlyLevelWithItsFirstLine()
    {
        using var fixture = Open();
        SeedAt(fixture, Passage, "first");
        ShowSeeded(fixture);
        var window = fixture.Window;
        var note = NoteText(window);

        var line = LineTop(note, NoteContent.IndexOf(Passage, StringComparison.Ordinal), window);
        Assert.Equal(line, Top(CardAnswering(window, "first"), window), 0.5);
    }

    [AvaloniaFact]
    public void ClickingAHighlightedPassage_FocusesItsCard()
    {
        using var fixture = Open();
        SeedAt(fixture, Passage, "first");
        SeedAt(fixture, NextPassage, "second");
        ShowSeeded(fixture);
        var window = fixture.Window;
        var note = NoteText(window);

        var index = NoteContent.IndexOf(NextPassage, StringComparison.Ordinal) + 3;
        ClickAt(window, CharacterPoint(note, index, window));

        Assert.Same(CardAnswering(window, "second"), Focused(window));
    }

    [AvaloniaFact]
    public void ClickingACard_ScrollsTheNoteToItsPassage()
    {
        const string ThirdPassage = "broader questions of turmoil";
        using var fixture = Open(1100, 720);
        SeedAt(fixture, Passage, "first");
        SeedAt(fixture, NextPassage, "second");
        SeedAt(fixture, ThirdPassage, "third");
        ShowSeeded(fixture);
        var window = fixture.Window;
        var note = NoteText(window);
        var pane = Visible<ScrollViewer>(window).Single(viewer => viewer.Name == "ReadingPane");
        var third = CardAnswering(window, "third");
        var passageIndex = NoteContent.IndexOf(ThirdPassage, StringComparison.Ordinal);

        // Two cards above push the third well below its passage. Scroll so the third card
        // sits at the top of the viewport and its passage's line is above it, out of view.
        pane.Offset = new Vector(0, Top(third, pane) + pane.Offset.Y);
        Render(window);
        Assert.True(LineTop(note, passageIndex, pane) < 0, "the passage should start out of view");
        var answer = Visible<TextBlock>(third).Single(block => block.Text == "third");
        Assert.True(Top(answer, pane) >= 0, "the third card's answer should be in view");

        Click(window, answer);

        var line = LineTop(note, passageIndex, pane);
        Assert.True(line >= -0.5 && line < pane.Viewport.Height, $"the passage's line is at {line} after the click");
        Assert.Same(third, Focused(window));
    }

    // ---- captures ---------------------------------------------------------------------

    [AvaloniaFact]
    public void CaptureMarginQuestions()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            using var fixture = Open(width, height);
            var cited = AddNote(fixture.File, "Thornfield passages", "Fire, the dream, the attic.");
            fixture.File.SelectResource(fixture.NoteId);
            Seed(fixture, Passage, NoteContent.IndexOf(Passage, StringComparison.Ordinal),
                "The motif appears three times in these chapters; see the Thornfield passage and the dream in ch. 11.",
                Nov6, cited);
            ShowSeeded(fixture);
            Capture(fixture.Window, directory!, $"margin-questions-{width}x{height}.png");
        }

        using var pinned = Open(1280, 800);
        Pin(pinned.Window);
        Capture(pinned.Window, directory!, "margin-questions-pinned-1280x800.png");
    }

    private static void Capture(Window window, string directory, string fileName)
    {
        Render(window);
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, fileName), new PngBitmapEncoderOptions());
    }

    /// <summary>Holds every passage answer open until the test releases it; then answers, or
    /// throws <paramref name="failure"/> when one is given.</summary>
    private sealed class HeldProvider(Exception? failure = null) : IAiProvider
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool _asked;

        public bool Asked => _asked;

        public void Release() => _release.TrySetResult();

        public Task<CaptureExtractionResult> ExtractTasksAsync(
            string message, AiContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(new CaptureExtractionResult([]));

        public Task<TaskMetadataSuggestion> SuggestMetadataAsync(
            string title, AiContext context, CancellationToken cancellationToken = default)
            => Task.FromResult(new TaskMetadataSuggestion(null, null));

        public Task<ProjectAnswerResult> AnswerQuestionAsync(
            ProjectId projectId, string question, CancellationToken cancellationToken = default)
            => Task.FromResult(new ProjectAnswerResult("unused", []));

        public async Task<ProjectAnswerResult> AnswerPassageAsync(
            Resource resource,
            string passage,
            string question,
            AiContext context,
            CancellationToken cancellationToken = default)
        {
            _asked = true;
            await _release.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
            if (failure is not null)
            {
                throw failure;
            }

            return new ProjectAnswerResult("Held answer.", []);
        }
    }
}
