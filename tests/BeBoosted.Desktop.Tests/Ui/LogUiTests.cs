using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.Seeding;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;
using BeBoosted.Domain.Projects.Sections;
using BoardView = BeBoosted.Desktop.Views.BoardView;
using Path = Avalonia.Controls.Shapes.Path;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// The Log view (Slice D, Task D3; frame D2), rendered at 1440 on the <c>bb seed</c> sample set
/// with a Log "Load tests" added to Physics Bridge: the mono summary line, the Add entry row
/// prefilled with today, entries newest first with the date and result in mono and the note on a
/// second line; + Section offering Log with its unit and direction; the rail's Edit labels
/// editing all three.
/// </summary>
public sealed class LogUiTests
{
    private static readonly DateOnly Today = TestShell.DesignDate;

    private sealed record Scene(MainWindow Window, ShellViewModel Shell, SectionService Sections, SeededWorkspace Seeded, ProjectSection LoadTests)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");
    }

    private static Scene Show(bool select = true, bool withResults = true)
    {
        var shell = TestShell.Create();
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        var sections = TestShell.SectionServiceOf(shell);
        var log = sections.CreateSection(seeded.PhysicsBridge.Id, SectionKind.Log, "Load tests", "Failure load", "kg");
        sections.AddLogEntry(log.Id, Today.AddDays(-21), "Test 1 · prototype", withResults ? 12 : null, "No gussets yet.");
        sections.AddLogEntry(log.Id, Today.AddDays(-14), "Test 2 · single truss", withResults ? 19 : null, null);
        sections.AddLogEntry(log.Id, Today.AddDays(-7), "Test 3 · full bridge v1", withResults ? 31 : null, "Deflected about 6 mm before failure.");
        sections.AddLogEntry(
            log.Id, Today.AddDays(-3), "Test 4 · full bridge v2", withResults ? 28 : null,
            "Snapped at the left gusset. Glue joint failed, not the wood.");

        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(seeded.PhysicsBridge.Id);
        Render(window);
        var scene = new Scene(window, shell, sections, seeded, log);
        if (select)
        {
            Click(window, RailEntry(window, "Load tests"));
        }

        return scene;
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Window window, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Render(window);
    }

    private static ProjectWorkspaceView Workspace(Window window)
        => Assert.Single(window.GetVisualDescendants().OfType<ProjectWorkspaceView>(), v => v.IsEffectivelyVisible);

    private static T Named<T>(Visual root, string name)
        where T : Control
        => Assert.Single(root.GetVisualDescendants().OfType<T>(), c => c.Name == name);

    private static Button VisibleButton(Visual root, string automationName)
        => Assert.Single(
            root.GetVisualDescendants().OfType<Button>(),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == automationName);

    private static List<TextBlock> VisibleTextBlocks(Visual root)
        => [.. root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))];

    private static List<string> VisibleTexts(Visual root) => [.. VisibleTextBlocks(root).Select(t => t.Text!)];

    private static Control RailEntry(Window window, string title)
        => Assert.Single(
            Workspace(window).GetVisualDescendants().OfType<Control>(),
            c => c.Name == "RailEntry" && c.DataContext is ProjectRailEntryViewModel { Title: var shown } && shown == title);

    private static LogSectionView Log(Window window) => Named<LogSectionView>(Workspace(window), "LogCenter");

    private static List<Control> Rows(Window window)
        => [.. Log(window).GetVisualDescendants().OfType<Control>()
            .Where(c => c.Name == "LogRow" && c.IsEffectivelyVisible)
            .OrderBy(c => c.TranslatePoint(default, window)!.Value.Y)];

    private static List<string> RowTitles(Window window)
        => [.. Rows(window).Select(r => ((LogEntryRowViewModel)r.DataContext!).Title)];

    private static Control Row(Window window, string title)
        => Assert.Single(Rows(window), r => ((LogEntryRowViewModel)r.DataContext!).Title == title);

    private static IEnumerable<FlyoutPresenter> FlyoutPresenters(Window window)
        => window.GetVisualDescendants().OfType<FlyoutPresenter>().Where(p => p.IsEffectivelyVisible);

    private static List<string> PopupTexts(Window window)
        => [.. FlyoutPresenters(window).SelectMany(p => p.GetVisualDescendants().OfType<TextBlock>())
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!)];

    private static TextBox PopupTextBox(Window window, string name)
        => Assert.Single(
            FlyoutPresenters(window).SelectMany(p => p.GetVisualDescendants().OfType<TextBox>()),
            t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == name);

    private static Button PopupButton(Window window, string name)
        => Assert.Single(
            FlyoutPresenters(window).SelectMany(p => p.GetVisualDescendants().OfType<Button>()),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);

    private static RadioButton PopupRadio(Window window, string name)
        => Assert.Single(
            FlyoutPresenters(window).SelectMany(p => p.GetVisualDescendants().OfType<RadioButton>()),
            b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);

    // ---- the rail and the view --------------------------------------------------------------

    [AvaloniaFact]
    public void TheRail_ListsTheLog_WithItsOwnGlyph()
    {
        var scene = Show(select: false);

        var glyph = Assert.Single(
            RailEntry(scene.Window, "Load tests").GetVisualDescendants().OfType<Path>(), p => p.IsEffectivelyVisible);
        var trackerGlyph = Assert.Single(
            RailEntry(scene.Window, "Materials").GetVisualDescendants().OfType<Path>(), p => p.IsEffectivelyVisible);
        Assert.NotEqual(trackerGlyph.Data, glyph.Data);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ClickingALog_ShowsD2sSummary_AddRow_AndEntriesNewestFirst_InPlaceOfTheBoard()
    {
        var scene = Show();
        var window = scene.Window;

        Assert.True(Log(window).IsEffectivelyVisible);
        Assert.False(Named<BoardView>(Workspace(window), "ProjectCenter").IsEffectivelyVisible);
        var texts = VisibleTexts(Log(window));
        Assert.Contains("Load tests", texts);
        Assert.Contains("LOG", texts);
        Assert.Contains("LATEST 28 kg · BEST 31 kg", texts);
        Assert.Contains("AUG 11", texts);
        Assert.Equal(
            ["Test 4 · full bridge v2", "Test 3 · full bridge v1", "Test 2 · single truss", "Test 1 · prototype"],
            RowTitles(window));
        var newest = VisibleTexts(Row(window, "Test 4 · full bridge v2"));
        Assert.Equal(["AUG 8", "Test 4 · full bridge v2", "Snapped at the left gusset. Glue joint failed, not the wood.", "28 kg"], newest);
        Assert.DoesNotContain("No gussets yet.", VisibleTexts(Row(window, "Test 2 · single truss")));
        window.Close();
    }

    [AvaloniaFact]
    public void TheNoteSitsUnderTheTitle_AndTheResultIsRightAligned()
    {
        var scene = Show();
        var window = scene.Window;
        var row = Row(window, "Test 3 · full bridge v1");
        var title = Named<TextBlock>(row, "EntryTitle");
        var note = Named<TextBlock>(row, "EntryNote");
        var result = Named<TextBlock>(row, "EntryResult");

        var titleAt = title.TranslatePoint(default, window)!.Value;
        var noteAt = note.TranslatePoint(default, window)!.Value;
        Assert.True(noteAt.Y > titleAt.Y + title.Bounds.Height - 1, "The note is on a second line.");
        Assert.Equal(titleAt.X, noteAt.X, 1);
        var rights = Rows(window)
            .Select(r => Named<TextBlock>(r, "EntryResult"))
            .Select(t => t.TranslatePoint(new Point(t.Bounds.Width, 0), window)!.Value.X)
            .ToList();
        Assert.All(rights, x => Assert.Equal(rights[0], x, 1));
        Assert.True(result.TranslatePoint(default, window)!.Value.X > titleAt.X + title.Bounds.Width);
        window.Close();
    }

    [AvaloniaFact]
    public void TheSummaryDatesAndResultsAreInMono_NothingIsUnder11px_AndNothingMeasuresProgress()
    {
        var scene = Show();
        var log = Log(scene.Window);
        var texts = VisibleTextBlocks(log);

        Assert.All(texts, t => Assert.True(t.FontSize >= 11, $"\"{t.Text}\" is {t.FontSize}px"));
        foreach (var mono in new[] { "LOG", "LATEST 28 kg · BEST 31 kg", "AUG 11", "AUG 8", "28 kg", "12 kg" })
        {
            Assert.Contains("IBM Plex Mono", texts.First(t => t.Text == mono).FontFamily.ToString(), StringComparison.Ordinal);
        }

        Assert.Empty(log.GetVisualDescendants().OfType<ProgressBar>());
        Assert.DoesNotContain(VisibleTexts(log), t => t.Contains('%', StringComparison.Ordinal) || t.Contains("streak", StringComparison.OrdinalIgnoreCase));
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ALogWithNoResults_ShowsNoSummaryLine()
    {
        var scene = Show(withResults: false);

        Assert.False(Named<TextBlock>(Log(scene.Window), "LogSummary").IsEffectivelyVisible);
        Assert.DoesNotContain(VisibleTexts(Log(scene.Window)), t => t.StartsWith("LATEST", StringComparison.Ordinal));
        Assert.Equal(4, Rows(scene.Window).Count);
        scene.Window.Close();
    }

    // ---- Add entry ------------------------------------------------------------------------------

    [AvaloniaFact]
    public void TypingAnEntry_AndPressingEnter_AddsItFirst_WithTodaysDate_AndTheSummaryFollows()
    {
        var scene = Show();
        var window = scene.Window;
        var result = Named<TextBox>(Log(window), "AddEntryResult");
        Assert.Equal("kg", result.PlaceholderText);
        Click(window, result);
        window.KeyTextInput("33");
        Click(window, Named<TextBox>(Log(window), "AddEntryTitle"));
        window.KeyTextInput("Test 5 · full bridge v3");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, keySymbol: null);
        Render(window);

        Assert.Equal("Test 5 · full bridge v3", RowTitles(window)[0]);
        Assert.Equal(["AUG 11", "Test 5 · full bridge v3", "33 kg"], VisibleTexts(Row(window, "Test 5 · full bridge v3")));
        Assert.Contains("LATEST 33 kg · BEST 33 kg", VisibleTexts(Log(window)));
        Assert.True(string.IsNullOrEmpty(Named<TextBox>(Log(window), "AddEntryTitle").Text));
        Assert.True(string.IsNullOrEmpty(Named<TextBox>(Log(window), "AddEntryResult").Text));
        window.Close();
    }

    [AvaloniaFact]
    public void TheAddButton_AddsTheEntry()
    {
        var scene = Show();
        var window = scene.Window;
        Named<TextBox>(Log(window), "AddEntryTitle").Text = "Test 5 · glue only";

        Click(window, VisibleButton(Log(window), "Add entry"));

        Assert.Equal("Test 5 · glue only", RowTitles(window)[0]);
        Assert.Contains(VisibleTextBlocks(VisibleButton(Log(window), "Add entry")), t => t.Text == "Add");
        window.Close();
    }

    [AvaloniaFact]
    public void TheNoteField_IsOptional_AndATypedNoteShowsUnderTheNewEntrysTitle()
    {
        var scene = Show();
        var window = scene.Window;
        var note = Named<TextBox>(Log(window), "AddEntryNote");
        Assert.True(note.IsEffectivelyVisible);
        Assert.Equal("Note", note.PlaceholderText);
        Assert.Equal("Entry note", AutomationProperties.GetName(note));

        Named<TextBox>(Log(window), "AddEntryTitle").Text = "Test 5 · full bridge v3";
        Click(window, note);
        window.KeyTextInput("Held until the clamp slipped.");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, keySymbol: null);
        Render(window);

        Assert.Equal("Test 5 · full bridge v3", RowTitles(window)[0]);
        Assert.Equal(
            ["AUG 11", "Test 5 · full bridge v3", "Held until the clamp slipped."],
            VisibleTexts(Row(window, "Test 5 · full bridge v3")));
        Assert.Equal("Held until the clamp slipped.", scene.Sections.GetLogEntries(scene.LoadTests.Id)[0].Note);
        Assert.True(string.IsNullOrEmpty(Named<TextBox>(Log(window), "AddEntryNote").Text));
        window.Close();
    }

    [AvaloniaFact]
    public void TheAddEntryRow_WithItsNoteField_FitsAt1280By800()
    {
        var scene = Show();
        var window = scene.Window;
        window.Width = 1280;
        window.Height = 800;
        Render(window);

        var log = Log(window);
        var logRight = log.TranslatePoint(new Point(log.Bounds.Width, 0), window)!.Value.X;
        foreach (var name in new[] { "EntryDateButton", "AddEntryTitle", "AddEntryResult", "AddEntryNote", "AddEntryButton" })
        {
            var control = Named<Control>(log, name);
            Assert.True(control.IsEffectivelyVisible, name);
            var right = control.TranslatePoint(new Point(control.Bounds.Width, 0), window)!.Value.X;
            Assert.True(right <= logRight, $"{name} ends at {right}, past the Log's {logRight}.");
            Assert.True(control.Bounds.Width > 0, name);
        }

        window.Close();
    }

    [AvaloniaFact]
    public void TheEntryDate_OpensTheAppsDatePicker_OnToday_AndAPickedDateIsTheOneStored()
    {
        var scene = Show();
        var window = scene.Window;

        Click(window, VisibleButton(Log(window), "Entry date AUG 11"));
        var picker = Assert.Single(window.GetVisualDescendants().OfType<DatePickerPresenter>(), p => p.IsEffectivelyVisible);
        Assert.Equal(new DateTime(2026, 8, 11), picker.Date.Date);
        picker.Date = new DateTimeOffset(new DateTime(2026, 8, 6));
        Render(window);
        Click(window, Assert.Single(picker.GetVisualDescendants().OfType<Button>(), b => b.Name == "PART_AcceptButton"));

        Assert.Contains("AUG 6", VisibleTexts(VisibleButton(Log(window), "Entry date AUG 6")));
        Named<TextBox>(Log(window), "AddEntryTitle").Text = "Test 3b · repaired v1";
        Click(window, VisibleButton(Log(window), "Add entry"));
        Assert.Equal(new DateOnly(2026, 8, 6), scene.Sections.GetLogEntries(scene.LoadTests.Id)[1].LoggedOn);
        Assert.Equal("Test 3b · repaired v1", RowTitles(window)[1]);
        window.Close();
    }

    // ---- + Section and the rail's menu -------------------------------------------------------------------

    [AvaloniaFact]
    public void PlusSection_OffersLog_WithTheLabelUnitAndDirection_AndCreatesALogThatOpens()
    {
        var scene = Show(select: false);
        var window = scene.Window;
        Click(window, VisibleButton(Named<Border>(Workspace(window), "SectionRail"), "Add a section"));
        Assert.Contains("Log · Dated entries with a result", PopupTexts(window));
        Assert.DoesNotContain("Unit", PopupTexts(window));

        Click(window, PopupButton(window, "Log · Dated entries with a result"));

        var texts = PopupTexts(window);
        Assert.Contains("Result label", texts);
        Assert.DoesNotContain("Number label", texts);
        Assert.Contains("Unit", texts);
        Assert.Contains("Higher is better", texts);
        Assert.Contains("Lower is better", texts);
        PopupTextBox(window, "Section name").Text = "Sprint times";
        PopupTextBox(window, "Unit").Text = "s";
        Click(window, PopupRadio(window, "Lower is better"));
        Click(window, PopupButton(window, "Create section"));

        Assert.Empty(PopupTexts(window));
        Assert.True(Log(window).IsEffectivelyVisible);
        Assert.Contains("Sprint times", VisibleTexts(Log(window)));
        var stored = scene.Sections.GetSections(scene.Seeded.PhysicsBridge.Id).Single(s => s.Title == "Sprint times");
        Assert.Equal((SectionKind.Log, "s", false), (stored.Kind, stored.ResultUnit, stored.HigherIsBetter));
        window.Close();
    }

    [AvaloniaFact]
    public void ALogsMenu_EditLabels_EditsTheLabelUnitAndDirection_AndTheSummaryFollows()
    {
        var scene = Show();
        var window = scene.Window;
        var entry = RailEntry(window, "Load tests");
        var menu = Assert.IsType<ContextMenu>(entry.ContextMenu);
        entry.RaiseEvent(new ContextRequestedEventArgs());
        Render(window);
        Assert.Equal(
            ["Rename", "Edit labels", "Delete"],
            menu.Items.OfType<MenuItem>().Where(m => m.IsVisible).Select(m => m.Header as string ?? string.Empty));
        var edit = Assert.Single(menu.Items.OfType<MenuItem>(), m => (m.Header as string) == "Edit labels");
        edit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
        Render(window);

        Assert.Equal("Failure load", PopupTextBox(window, "Result label").Text);
        Assert.Equal("kg", PopupTextBox(window, "Unit").Text);
        Assert.True(PopupRadio(window, "Higher is better").IsChecked);
        PopupTextBox(window, "Unit").Text = "lb";
        Click(window, PopupRadio(window, "Lower is better"));
        Click(window, PopupButton(window, "Save labels"));

        Assert.Contains("LATEST 28 lb · BEST 12 lb", VisibleTexts(Log(window)));
        window.Close();
    }

    // ---- a row's menu: Edit and Delete (F4) -----------------------------------------------------

    private static MenuItem OpenRowMenu(Window window, string title, string header)
    {
        var row = Row(window, title);
        var menu = Assert.IsType<ContextMenu>(row.ContextMenu);
        row.RaiseEvent(new ContextRequestedEventArgs());
        Render(window);
        Assert.True(menu.IsOpen);
        var item = Assert.Single(menu.Items.OfType<MenuItem>(), m => (m.Header as string) == header);
        item.Command!.Execute(item.CommandParameter);
        menu.Close();
        Render(window);
        return item;
    }

    private static Control EditRow(Window window, string title)
        => Named<Grid>(Row(window, title), "LogEditRow");

    private static TextBox EditBox(Window window, string title, string name)
        => Assert.Single(
            EditRow(window, title).GetVisualDescendants().OfType<TextBox>(),
            t => t.IsEffectivelyVisible && AutomationProperties.GetName(t) == name);

    [AvaloniaFact]
    public void AnEntrysMenu_OffersEditAndDelete()
    {
        var scene = Show();
        var window = scene.Window;
        var row = Row(window, "Test 2 · single truss");
        var menu = Assert.IsType<ContextMenu>(row.ContextMenu);

        row.RaiseEvent(new ContextRequestedEventArgs());
        Render(window);

        Assert.True(menu.IsOpen);
        Assert.Equal(
            ["Edit", "Delete"],
            menu.Items.OfType<MenuItem>().Where(m => m.IsVisible).Select(m => m.Header as string ?? string.Empty));
        Assert.Equal(
            ["Edit entry Test 2 · single truss", "Delete entry Test 2 · single truss"],
            menu.Items.OfType<MenuItem>().Select(m => AutomationProperties.GetName(m)));
        menu.Close();
        window.Close();
    }

    [AvaloniaFact]
    public void Delete_FromAnEntrysMenu_AsksOnTheCard_AndConfirmingRemovesTheEntry_AndTheSummaryFollows()
    {
        var scene = Show();
        var window = scene.Window;

        OpenRowMenu(window, "Test 3 · full bridge v1", "Delete");

        var card = Named<Border>(Workspace(window), "ProjectConfirmationCard");
        Assert.Contains("Delete 'Test 3 · full bridge v1'? Nothing else is deleted.", VisibleTexts(card));
        Click(window, Named<Button>(card, "ProjectPromptConfirmButton"));

        Assert.Equal(["Test 4 · full bridge v2", "Test 2 · single truss", "Test 1 · prototype"], RowTitles(window));
        Assert.Contains("LATEST 28 kg · BEST 28 kg", VisibleTexts(Log(window)));
        window.Close();
    }

    [AvaloniaFact]
    public void Edit_TurnsTheRowIntoItsFourFields_InPlace_WithTheirAccessibleNames()
    {
        var scene = Show();
        var window = scene.Window;

        OpenRowMenu(window, "Test 3 · full bridge v1", "Edit");

        Assert.False(Named<Grid>(Row(window, "Test 3 · full bridge v1"), "LogDisplayRow").IsEffectivelyVisible);
        var edit = EditRow(window, "Test 3 · full bridge v1");
        Assert.True(edit.IsEffectivelyVisible);
        var date = VisibleButton(edit, "Entry date AUG 4");
        Assert.Contains("AUG 4", VisibleTexts(date));
        Assert.Equal("Test 3 · full bridge v1", EditBox(window, "Test 3 · full bridge v1", "Entry title").Text);
        Assert.Equal("31", EditBox(window, "Test 3 · full bridge v1", "Result").Text);
        Assert.Equal(
            "Deflected about 6 mm before failure.", EditBox(window, "Test 3 · full bridge v1", "Entry note").Text);

        // The other rows still show their entries.
        Assert.False(EditRow(window, "Test 4 · full bridge v2").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Enter_InAnEditedResult_SavesIt_TheSummaryFollows_AndTheRowStaysInEditMode()
    {
        var scene = Show();
        var window = scene.Window;
        OpenRowMenu(window, "Test 4 · full bridge v2", "Edit");
        var result = EditBox(window, "Test 4 · full bridge v2", "Result");
        Click(window, result);
        result.SelectAll();
        window.KeyTextInput("35");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, keySymbol: null);
        Render(window);

        Assert.Equal(35, scene.Sections.GetLogEntries(scene.LoadTests.Id)[0].Result);
        Assert.Contains("LATEST 35 kg · BEST 35 kg", VisibleTexts(Log(window)));
        Assert.True(EditRow(window, "Test 4 · full bridge v2").IsEffectivelyVisible);
        Assert.True(EditBox(window, "Test 4 · full bridge v2", "Result").IsFocused);
        window.Close();
    }

    [AvaloniaFact]
    public void Escape_InAnEditedField_SavesWhatWasTyped_AndReturnsTheRowToDisplay()
    {
        var scene = Show();
        var window = scene.Window;
        OpenRowMenu(window, "Test 2 · single truss", "Edit");
        var title = EditBox(window, "Test 2 · single truss", "Entry title");
        Click(window, title);
        title.CaretIndex = title.Text?.Length ?? 0;
        window.KeyTextInput(", braced");
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, keySymbol: null);
        Render(window);

        Assert.Equal("Test 2 · single truss, braced", scene.Sections.GetLogEntries(scene.LoadTests.Id)[2].Title);
        var row = Row(window, "Test 2 · single truss, braced");
        Assert.True(Named<Grid>(row, "LogDisplayRow").IsEffectivelyVisible);
        Assert.False(Named<Grid>(row, "LogEditRow").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Escape_WithABlankTitle_IsRefused_AndTheRowStaysInEditMode()
    {
        var scene = Show();
        var window = scene.Window;
        OpenRowMenu(window, "Test 2 · single truss", "Edit");
        var title = EditBox(window, "Test 2 · single truss", "Entry title");
        Click(window, title);
        title.Text = "  ";
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, keySymbol: null);
        Render(window);

        Assert.Equal("A log entry needs a title.", scene.Shell.Failures.Message);
        Assert.True(EditRow(window, "Test 2 · single truss").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void Edit_PutsFocusInTheTitle_AndTheResultShowsTheSectionsUnitAsItsPlaceholder()
    {
        var scene = Show();
        var window = scene.Window;

        OpenRowMenu(window, "Test 2 · single truss", "Edit");
        Render(window);

        Assert.True(EditBox(window, "Test 2 · single truss", "Entry title").IsFocused);
        Assert.Equal("kg", EditBox(window, "Test 2 · single truss", "Result").PlaceholderText);
        window.Close();
    }

    [AvaloniaFact]
    public void AnOutsideRefresh_WhileAFieldIsTypedIn_KeepsItsTextAndFocus_AndWritesNothing()
    {
        var scene = Show();
        var window = scene.Window;
        OpenRowMenu(window, "Test 2 · single truss", "Edit");
        var note = EditBox(window, "Test 2 · single truss", "Entry note");
        Click(window, note);
        window.KeyTextInput("Cross-bracing added.");
        Render(window);

        scene.Shell.Calendar.NotifyTasksMutated();
        Render(window);

        var reloaded = EditBox(window, "Test 2 · single truss", "Entry note");
        Assert.Equal("Cross-bracing added.", reloaded.Text);
        Assert.True(reloaded.IsFocused);
        Assert.Null(scene.Sections.GetLogEntries(scene.LoadTests.Id)[2].Note);
        window.Close();
    }
}
