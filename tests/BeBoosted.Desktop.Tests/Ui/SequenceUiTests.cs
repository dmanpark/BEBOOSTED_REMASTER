using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Calendar;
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
/// The Sequence view (Slice D, Task D2; frame D1), rendered at 1440 on the <c>bb seed</c> sample
/// set with a Sequence "Build procedure" added to Physics Bridge: numbered steps in mono, the round
/// checkbox, a checked title receding, spec text and the linked-task line expanding under a step,
/// Add step and drag by real input; the item panel's done flag; + Section offering Sequence.
/// </summary>
public sealed class SequenceUiTests
{
    private sealed record Scene(MainWindow Window, ShellViewModel Shell, SectionService Sections, SeededWorkspace Seeded, ProjectSection Procedure)
    {
        public ProjectDetailViewModel Detail => Shell.Projects.Detail ?? throw new InvalidOperationException("No detail.");

        public SectionItem Stored(string title) => Sections.GetItems(Procedure.Id).Single(i => i.Title == title);
    }

    private static Scene Show(bool select = true)
    {
        var shell = TestShell.Create();
        var seeded = TestShell.SeedWorkspacesThroughSliceC(shell);
        var sections = TestShell.SectionServiceOf(shell);
        var calendar = TestShell.CalendarServiceOf(shell);
        var procedure = sections.CreateSection(seeded.PhysicsBridge.Id, SectionKind.Sequence, "Build procedure", null);
        var cut = sections.CreateItem(procedure.Id, "Cut balsa strips to length");
        sections.SetItemStatus(cut.Id, ItemStatus.Done);
        sections.CreateItem(procedure.Id, "Glue the bottom chords");
        var gussets = sections.CreateItem(procedure.Id, "Glue the gussets");
        sections.SetItemSpec(gussets.Id, "PVA, clamp 30 min.");
        sections.CreateItem(procedure.Id, "Assemble the side trusses");
        var task = calendar.CreateTask(new TaskDetailsRequest("Glue gussets", seeded.PhysicsBridge.Id, null, null, gussets.Id));
        calendar.AddSession(task.Id, new TaskScheduleRequest(
            TestShell.DesignDate.AddDays(2), new TimeOnly(15, 0), new TimeOnly(16, 30), null));

        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        shell.NavigateCommand.Execute(AppSection.Projects);
        shell.Projects.OpenProject(seeded.PhysicsBridge.Id);
        Render(window);
        var scene = new Scene(window, shell, sections, seeded, procedure);
        if (select)
        {
            Click(window, RailEntry(window, "Build procedure"));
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

    private static SequenceSectionView Sequence(Window window) => Named<SequenceSectionView>(Workspace(window), "SequenceCenter");

    private static List<Control> Rows(Window window)
        => [.. Sequence(window).GetVisualDescendants().OfType<Control>()
            .Where(c => c.Name == "SequenceRow" && c.IsEffectivelyVisible)
            .OrderBy(c => c.TranslatePoint(default, window)!.Value.Y)];

    private static List<string> RowTitles(Window window)
        => [.. Rows(window).Select(r => ((SequenceStepViewModel)r.DataContext!).Title)];

    private static Control Row(Window window, string title)
        => Assert.Single(Rows(window), r => ((SequenceStepViewModel)r.DataContext!).Title == title);

    // ---- the rail and the view --------------------------------------------------------------

    [AvaloniaFact]
    public void TheRail_ListsTheSequence_WithItsOwnGlyph()
    {
        var scene = Show(select: false);
        var entry = RailEntry(scene.Window, "Build procedure");

        var glyph = Assert.Single(entry.GetVisualDescendants().OfType<Path>(), p => p.IsEffectivelyVisible);
        var trackerGlyph = Assert.Single(
            RailEntry(scene.Window, "Materials").GetVisualDescendants().OfType<Path>(), p => p.IsEffectivelyVisible);
        Assert.NotEqual(trackerGlyph.Data, glyph.Data);
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void ClickingASequence_ShowsD1sNumberedSteps_InPlaceOfTheBoard()
    {
        var scene = Show();
        var window = scene.Window;
        var sequence = Sequence(window);

        Assert.True(sequence.IsEffectivelyVisible);
        Assert.False(Named<BoardView>(Workspace(window), "ProjectCenter").IsEffectivelyVisible);
        Assert.False(Named<TrackerSectionView>(Workspace(window), "TrackerCenter").IsEffectivelyVisible);
        Assert.Contains("Build procedure", VisibleTexts(sequence));
        Assert.Contains("SEQUENCE", VisibleTexts(sequence));
        Assert.Equal(
            ["Cut balsa strips to length", "Glue the bottom chords", "Glue the gussets", "Assemble the side trusses"],
            RowTitles(window));
        Assert.Equal(["02", "Glue the bottom chords"], VisibleTexts(Row(window, "Glue the bottom chords")));
        Assert.Equal("Add step", Named<TextBox>(sequence, "AddStepField").PlaceholderText);
        window.Close();
    }

    [AvaloniaFact]
    public void TheNumbersAndKindAreInMono_NothingIsUnder11px_AndNothingMeasuresProgress()
    {
        var scene = Show();
        var sequence = Sequence(scene.Window);
        var texts = VisibleTextBlocks(sequence);

        Assert.All(texts, t => Assert.True(t.FontSize >= 11, $"\"{t.Text}\" is {t.FontSize}px"));
        foreach (var mono in new[] { "SEQUENCE", "01", "02", "03", "04" })
        {
            Assert.Contains("IBM Plex Mono", texts.First(t => t.Text == mono).FontFamily.ToString(), StringComparison.Ordinal);
        }

        Assert.Empty(sequence.GetVisualDescendants().OfType<ProgressBar>());
        Assert.DoesNotContain(VisibleTexts(sequence), t => t.Contains('%', StringComparison.Ordinal) || t.Contains(" of ", StringComparison.Ordinal));
        scene.Window.Close();
    }

    [AvaloniaFact]
    public void TheCheckbox_IsTheRoundOne_AndACheckedTitleRecedes()
    {
        var scene = Show();
        var window = scene.Window;
        var done = Row(window, "Cut balsa strips to length");
        var open = Row(window, "Glue the bottom chords");

        var check = Named<Button>(open, "StepCheck");
        Assert.Equal((18d, 18d), (check.Bounds.Width, check.Bounds.Height));
        Assert.Equal(new CornerRadius(9), check.CornerRadius);
        Assert.Contains("checked", Named<Button>(done, "StepCheck").Classes);
        Assert.DoesNotContain("checked", check.Classes);
        Assert.Contains("secondary", Named<TextBlock>(done, "StepTitle").Classes);
        Assert.DoesNotContain("secondary", Named<TextBlock>(open, "StepTitle").Classes);
        window.Close();
    }

    // ---- the check, Add step, drag ------------------------------------------------------------

    [AvaloniaFact]
    public void ClickingAStepsCheckbox_ChecksIt()
    {
        var scene = Show();
        var window = scene.Window;
        var check = Named<Button>(Row(window, "Glue the bottom chords"), "StepCheck");
        Assert.Equal("Check off Glue the bottom chords", AutomationProperties.GetName(check));

        Click(window, check);

        Assert.Equal(ItemStatus.Done, scene.Stored("Glue the bottom chords").Status);
        var after = Named<Button>(Row(window, "Glue the bottom chords"), "StepCheck");
        Assert.Contains("checked", after.Classes);
        Assert.Equal("Uncheck Glue the bottom chords", AutomationProperties.GetName(after));
        window.Close();
    }

    [AvaloniaFact]
    public void TypingInAddStep_AndPressingEnter_AddsTheStepAtTheEnd_Numbered()
    {
        var scene = Show();
        var window = scene.Window;
        Click(window, Named<TextBox>(Sequence(window), "AddStepField"));

        window.KeyTextInput("Cure 24 h");
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, keySymbol: null);
        Render(window);

        Assert.Equal("Cure 24 h", RowTitles(window)[^1]);
        Assert.Contains("05", VisibleTexts(Row(window, "Cure 24 h")));
        Assert.True(string.IsNullOrEmpty(Named<TextBox>(Sequence(window), "AddStepField").Text));
        window.Close();
    }

    /// <summary>The drag's platform half, as the Tracker's tests play it.</summary>
    private sealed class DragProbe
    {
        private TaskCompletionSource<DragDropEffects>? _loop;

        public DragProbe(Window window, SequenceSectionView view)
        {
            view.StartDrag = (_, payload, _) =>
            {
                Starts++;
                Payload = payload;
                _loop = new TaskCompletionSource<DragDropEffects>();
                return _loop.Task;
            };
            foreach (var routedEvent in new[] { DragDrop.DragEnterEvent, DragDrop.DragOverEvent, DragDrop.DropEvent })
            {
                window.AddHandler(routedEvent, (_, e) => Effect = e.DragEffects, RoutingStrategies.Bubble, handledEventsToo: true);
            }
        }

        public int Starts { get; private set; }

        public IDataTransfer? Payload { get; private set; }

        public DragDropEffects Effect { get; private set; }

        public DragDropEffects At(Window window, Point point, RawDragEventType type)
        {
            Effect = DragDropEffects.None;
            window.DragDrop(point, type, Assert.IsAssignableFrom<IDataTransfer>(Payload), DragDropEffects.Move, RawInputModifiers.None);
            Render(window);
            return Effect;
        }

        public void End(Window window, DragDropEffects effect)
        {
            Assert.NotNull(_loop);
            _loop.TrySetResult(effect);
            Render(window);
        }
    }

    private static Point CentreOf(Window window, Control control)
        => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    [AvaloniaFact]
    public void DraggingAStepOntoAnother_MovesItToThatPlace_AndRenumbers()
    {
        var scene = Show();
        var window = scene.Window;
        var probe = new DragProbe(window, Sequence(window));

        // Pressed in the row's own space, past the title, away from its buttons.
        var trusses = Row(window, "Assemble the side trusses");
        var press = trusses.TranslatePoint(new Point(trusses.Bounds.Width - 120, trusses.Bounds.Height / 2), window)!.Value;
        window.MouseDown(press, MouseButton.Left);
        window.MouseMove(new Point(press.X, press.Y + 10), RawInputModifiers.LeftMouseButton);
        Render(window);
        Assert.Equal(1, probe.Starts);
        var target = CentreOf(window, Row(window, "Glue the bottom chords"));
        Assert.Equal(DragDropEffects.Move, probe.At(window, target, RawDragEventType.DragEnter));
        Assert.Equal(DragDropEffects.Move, probe.At(window, target, RawDragEventType.Drop));
        probe.End(window, DragDropEffects.Move);
        window.MouseUp(press, MouseButton.Left);
        Render(window);

        Assert.Equal(
            ["Cut balsa strips to length", "Assemble the side trusses", "Glue the bottom chords", "Glue the gussets"],
            RowTitles(window));
        Assert.Contains("02", VisibleTexts(Row(window, "Assemble the side trusses")));
        window.Close();
    }

    // ---- spec text and the linked-task line ---------------------------------------------------------

    [AvaloniaFact]
    public void TheChevron_ExpandsAStep_ToShowItsSpecAndItsLinkedTask()
    {
        var scene = Show();
        var window = scene.Window;
        var gussets = Row(window, "Glue the gussets");
        Assert.DoesNotContain("PVA, clamp 30 min.", VisibleTexts(gussets));
        Assert.False(Named<Button>(Row(window, "Glue the bottom chords"), "StepExpand").IsEffectivelyVisible);

        Click(window, VisibleButton(gussets, "Show details of Glue the gussets"));

        var texts = VisibleTexts(Row(window, "Glue the gussets"));
        Assert.Contains("PVA, clamp 30 min.", texts);
        Assert.Contains("Glue gussets", texts);
        Assert.Contains("THU 3:00 – 4:30 PM", texts);
        var session = VisibleTextBlocks(Row(window, "Glue the gussets")).Single(t => t.Text == "THU 3:00 – 4:30 PM");
        Assert.Contains("IBM Plex Mono", session.FontFamily.ToString(), StringComparison.Ordinal);
        VisibleButton(Row(window, "Glue the gussets"), "Edit task Glue gussets");

        Click(window, VisibleButton(Row(window, "Glue the gussets"), "Hide details of Glue the gussets"));
        Assert.DoesNotContain("PVA, clamp 30 min.", VisibleTexts(Row(window, "Glue the gussets")));
        window.Close();
    }

    // ---- attached cards (Slice D) -------------------------------------------------------------------

    [AvaloniaFact]
    public void AStepsAttachedCard_IsAChipAtTheRowsEnd_BeforeTheChevron_KindInMono_TitleInNewsreader()
    {
        var scene = Show(select: false);
        var window = scene.Window;
        var template = TestShell.ProjectServiceOf(scene.Shell).GetResources(scene.Seeded.Reference.Id)
            .Single(r => r.Title == "Gusset template");
        scene.Sections.AttachCard(scene.Stored("Glue the gussets").Id, template.Id);
        scene.Detail.Refresh();
        Click(window, RailEntry(window, "Build procedure"));

        var row = Row(window, "Glue the gussets");
        var chip = Assert.Single(
            row.GetVisualDescendants().OfType<Border>(), b => b.Name == "StepAttachedChip" && b.IsEffectivelyVisible);
        var texts = VisibleTextBlocks(chip);
        Assert.Equal(["PDF", "Gusset template"], texts.Select(t => t.Text));
        Assert.Contains("IBM Plex Mono", texts[0].FontFamily.ToString(), StringComparison.Ordinal);
        Assert.Contains("Newsreader", texts[1].FontFamily.ToString(), StringComparison.Ordinal);
        Assert.All(texts, t => Assert.True(t.FontSize >= 11, $"\"{t.Text}\" is {t.FontSize}px"));

        // At the row's end, after the title and before D2's expand chevron.
        var chevron = Named<Button>(row, "StepExpand");
        var title = Assert.Single(VisibleTextBlocks(row), t => t.Name == "StepTitle");
        var chipLeft = chip.TranslatePoint(default, window)!.Value.X;
        Assert.True(chipLeft > title.TranslatePoint(new Point(title.Bounds.Width, 0), window)!.Value.X);
        Assert.True(chipLeft + chip.Bounds.Width <= chevron.TranslatePoint(default, window)!.Value.X);
        Assert.DoesNotContain(
            Row(window, "Glue the bottom chords").GetVisualDescendants().OfType<Border>(),
            b => b.Name == "StepAttachedChip" && b.IsEffectivelyVisible);
        window.Close();
    }

    // ---- the item panel ------------------------------------------------------------------------------

    [AvaloniaFact]
    public void ClickingAStepsTitle_OpensThePanel_WithTheDoneFlag_AndNoStatusOrNumber()
    {
        var scene = Show();
        var window = scene.Window;

        Click(window, VisibleButton(Row(window, "Glue the bottom chords"), "Open Glue the bottom chords"));

        var panel = Named<ItemPanelView>(Workspace(window), "ItemPanelHost");
        Assert.True(panel.IsEffectivelyVisible);
        Assert.False(Named<ItemsControl>(panel, "ItemStatusSegments").IsEffectivelyVisible);
        Assert.False(Named<TextBox>(panel, "ItemNumberField").IsEffectivelyVisible);
        var flag = Named<Button>(panel, "ItemDoneFlag");
        Assert.True(flag.IsEffectivelyVisible);
        Assert.Equal("Check off Glue the bottom chords", AutomationProperties.GetName(flag));
        Assert.Contains("Done", VisibleTexts(flag));

        Click(window, flag);

        Assert.Equal(ItemStatus.Done, scene.Stored("Glue the bottom chords").Status);
        Assert.Equal("Uncheck Glue the bottom chords", AutomationProperties.GetName(Named<Button>(panel, "ItemDoneFlag")));
        Assert.Contains("checked", Named<Button>(Row(window, "Glue the bottom chords"), "StepCheck").Classes);
        window.Close();
    }

    // ---- + Section and the rail's menu -------------------------------------------------------------------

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

    [AvaloniaFact]
    public void PlusSection_OffersSequence_WhichHidesTheNumberLabel_AndCreatesASequenceThatOpens()
    {
        var scene = Show(select: false);
        var window = scene.Window;
        Click(window, VisibleButton(Named<Border>(Workspace(window), "SectionRail"), "Add a section"));

        var texts = PopupTexts(window);
        Assert.Contains("Tracker · Named items with a status", texts);
        Assert.Contains("Sequence · Steps in order", texts);
        Assert.Contains("Number label", texts);

        Click(window, PopupButton(window, "Sequence · Steps in order"));

        Assert.DoesNotContain("Number label", PopupTexts(window));
        PopupTextBox(window, "Section name").Text = "Test procedure";
        Click(window, PopupButton(window, "Create section"));

        Assert.Empty(PopupTexts(window));
        Assert.True(Sequence(window).IsEffectivelyVisible);
        Assert.Contains("Test procedure", VisibleTexts(Sequence(window)));
        Assert.Equal(
            SectionKind.Sequence,
            scene.Sections.GetSections(scene.Seeded.PhysicsBridge.Id).Single(s => s.Title == "Test procedure").Kind);
        window.Close();
    }

    [AvaloniaFact]
    public void ASequencesMenu_OffersRenameAndDelete_WithoutEditLabels()
    {
        var scene = Show(select: false);
        var window = scene.Window;
        var entry = RailEntry(window, "Build procedure");
        var menu = Assert.IsType<ContextMenu>(entry.ContextMenu);

        entry.RaiseEvent(new ContextRequestedEventArgs());
        Render(window);

        Assert.True(menu.IsOpen);
        Assert.Equal(
            ["Rename", "Delete"],
            menu.Items.OfType<MenuItem>().Where(m => m.IsVisible).Select(m => m.Header as string ?? string.Empty));
        menu.Close();
        window.Close();
    }

    [AvaloniaFact]
    public void AStepsMenu_OffersDelete_WhichAsksOnTheCard_AndConfirmingRenumbersTheSteps()
    {
        var scene = Show();
        var window = scene.Window;
        var row = Row(window, "Glue the bottom chords");
        var menu = Assert.IsType<ContextMenu>(row.ContextMenu);
        row.RaiseEvent(new ContextRequestedEventArgs());
        Render(window);
        Assert.True(menu.IsOpen);
        Assert.Equal(
            ["Delete"],
            menu.Items.OfType<MenuItem>().Where(m => m.IsVisible).Select(m => m.Header as string ?? string.Empty));
        var delete = Assert.Single(menu.Items.OfType<MenuItem>());
        Assert.Equal("Delete step Glue the bottom chords", AutomationProperties.GetName(delete));
        delete.Command!.Execute(delete.CommandParameter);
        menu.Close();
        Render(window);

        var card = Named<Border>(Workspace(window), "ProjectConfirmationCard");
        Assert.Contains(
            "Delete 'Glue the bottom chords'? Tasks linked to it stay, unlinked. Attached cards stay on the Board.",
            VisibleTexts(card));
        Click(window, Named<Button>(card, "ProjectPromptConfirmButton"));

        Assert.Equal(["Cut balsa strips to length", "Glue the gussets", "Assemble the side trusses"], RowTitles(window));
        Assert.Equal(
            ["01", "02", "03"], Rows(window).Select(r => ((SequenceStepViewModel)r.DataContext!).NumberText));
        window.Close();
    }
}
