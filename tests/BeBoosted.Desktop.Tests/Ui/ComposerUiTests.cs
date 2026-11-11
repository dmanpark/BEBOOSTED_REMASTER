using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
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
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// Slice D, the composer as the window renders it: the live hint chips under the input in
/// both the collapsed strip and the expanded panel, the visible lime Send, and the first-run
/// placeholder. Clicks are real headless pointer presses, never Command.Execute. Design date:
/// Tuesday 11 August 2026, so "before Friday" reads as Fri.
/// </summary>
public sealed class ComposerUiTests
{
    private const string DecaSentence = "Finish the DECA deck before Friday, about 2 hours";

    private static readonly string[] ChipNames =
        ["Deadline Friday, remove", "Estimate 2 hours, remove", "Project DECA, remove"];

    private sealed class EnglishCulture : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public EnglishCulture() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }

    private static (MainWindow Window, ShellViewModel Shell) Show(
        int width = 1280, int height = 800, CaptureModelSource? source = null, bool expanded = false)
    {
        var store = new InMemorySettingsStore();
        if (source is { } chosen)
        {
            new CaptureModelSettings(store).Source = chosen;
        }

        var projects = new InMemoryProjectRepository();
        projects.Add(Project.Create("DECA", "#C2803F", new FakeClock(TestShell.DesignDate).Now));
        var shell = TestShell.Create(store: store, projects: projects);
        var window = new MainWindow { DataContext = shell, Width = width, Height = height };
        window.Show();
        Render(window);
        if (expanded)
        {
            shell.Chat.IsExpanded = true;
            Render(window);
        }

        return (window, shell);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Type(Window window, ShellViewModel shell, string text)
    {
        shell.Chat.InputText = text;
        Render(window);
    }

    /// <summary>A real press and release at a point inside the control (its centre by default).</summary>
    private static void Click(Window window, Control control, Point? at = null)
    {
        var local = at ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
        var point = control.TranslatePoint(local, window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Render(window);
    }

    private static TextBox Input(Window window, bool expanded)
        => window.FindControl<TextBox>(expanded ? "ChatInput" : "ComposerInput")!;

    private static List<Button> VisibleButtons(Window window, string name)
        => window.GetVisualDescendants().OfType<Button>()
            .Where(button => button.IsEffectivelyVisible && AutomationProperties.GetName(button) == name)
            .ToList();

    private static Button ChipRemove(Window window, string name) => Assert.Single(VisibleButtons(window, name));

    private static IInputElement? Focused(Window window) => window.FocusManager?.GetFocusedElement();

    private static double Top(Visual visual, Window window) => visual.TranslatePoint(default, window)!.Value.Y;

    private static double Bottom(Visual visual, Window window)
        => visual.TranslatePoint(new Point(0, visual.Bounds.Height), window)!.Value.Y;

    private static double Right(Visual visual, Window window)
        => visual.TranslatePoint(new Point(visual.Bounds.Width, 0), window)!.Value.X;

    private static object Resource(Window window, string key)
    {
        Assert.True(window.TryFindResource(key, out var value), $"no resource {key}");
        return value!;
    }

    // ---- Chips ----

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheDecaSentence_ShowsItsThreeChips_InOrder_UnderTheInput(bool expanded)
    {
        using var culture = new EnglishCulture();
        var (window, shell) = Show(expanded: expanded);

        Type(window, shell, DecaSentence);

        var input = Input(window, expanded);
        var buttons = ChipNames.Select(name => ChipRemove(window, name)).ToList();
        var inputBottom = Bottom(input, window);
        foreach (var button in buttons)
        {
            Assert.True(Top(button, window) >= inputBottom - 0.5, $"the chip sits at {Top(button, window)}, above the input's bottom {inputBottom}");
        }

        var xs = buttons.Select(button => button.TranslatePoint(default, window)!.Value.X).ToList();
        Assert.Equal(xs.OrderBy(x => x), xs);
        var labels = buttons.Select(button => button.GetVisualAncestors().OfType<Border>()
                .First(border => ReferenceEquals(border.Background, Resource(window, "BrushLimeWash")))
                .GetVisualDescendants().OfType<TextBlock>().Single(text => text.IsEffectivelyVisible).Text)
            .ToList();
        Assert.Equal(["Fri", "2 h", "DECA"], labels);
        window.Close();
    }

    [AvaloniaFact]
    public void AChip_IsALimeWashTag_WithAMonoLabel_AndA20pxMarkInsideA32pxHitArea()
    {
        using var culture = new EnglishCulture();
        var (window, shell) = Show();
        Type(window, shell, DecaSentence);

        var remove = ChipRemove(window, "Deadline Friday, remove");
        var chip = remove.GetVisualAncestors().OfType<Border>()
            .First(border => ReferenceEquals(border.Background, Resource(window, "BrushLimeWash")));
        Assert.Equal((CornerRadius)Resource(window, "RadiusSmall"), chip.CornerRadius);

        var label = chip.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text == "Fri");
        Assert.Equal(((FontFamily)Resource(window, "FontMono")).Name, label.FontFamily.Name);
        Assert.Equal((double)Resource(window, "TextSizeMeta"), label.FontSize);

        Assert.Equal(new Size(32, 32), remove.Bounds.Size);
        var mark = Assert.Single(remove.GetVisualDescendants().OfType<Border>(), border => border.Name == "HintRemoveMark");
        Assert.Equal(new Size(20, 20), mark.Bounds.Size);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClickingAChipsX_RemovesThatChip_KeepsTheText_AndFocusReturnsToTheInput(bool expanded)
    {
        using var culture = new EnglishCulture();
        var (window, shell) = Show(expanded: expanded);
        var input = Input(window, expanded);
        input.Focus();
        Type(window, shell, DecaSentence);

        Click(window, ChipRemove(window, "Estimate 2 hours, remove"));

        Assert.Empty(VisibleButtons(window, "Estimate 2 hours, remove"));
        Assert.Single(VisibleButtons(window, "Deadline Friday, remove"));
        Assert.Single(VisibleButtons(window, "Project DECA, remove"));
        Assert.Equal(DecaSentence, shell.Chat.InputText);
        Assert.Equal(DecaSentence, input.Text);
        Assert.Same(input, Focused(window));
        window.Close();
    }

    [AvaloniaFact]
    public void ThePressAreaReachesPastTheDrawnMark_ToThe32pxSquare()
    {
        using var culture = new EnglishCulture();
        var (window, shell) = Show();
        Type(window, shell, DecaSentence);
        var remove = ChipRemove(window, "Project DECA, remove");
        var mark = remove.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "HintRemoveMark");
        var markRight = Right(mark, window);

        // 3px in from the hit area's right edge: outside the 20px mark, inside the 32px square.
        var press = new Point(remove.Bounds.Width - 3, remove.Bounds.Height / 2);
        Assert.True(remove.TranslatePoint(press, window)!.Value.X > markRight, "the press must land outside the mark");
        Click(window, remove, press);

        Assert.Empty(VisibleButtons(window, "Project DECA, remove"));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(null, false)]
    [InlineData(CaptureModelSource.Heuristic, false)]
    [InlineData(CaptureModelSource.Ollama, true)]
    [InlineData(CaptureModelSource.Claude, true)]
    public void ThePreviewTag_ShowsAtTheRowsEnd_OnlyWithAModelSource(CaptureModelSource? source, bool shown)
    {
        using var culture = new EnglishCulture();
        var (window, shell) = Show(source: source, expanded: true);
        Type(window, shell, DecaSentence);

        var tags = window.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.Text == "preview" && text.IsEffectivelyVisible).ToList();

        if (!shown)
        {
            Assert.Empty(tags);
            window.Close();
            return;
        }

        var tag = Assert.Single(tags);
        Assert.Equal(((FontFamily)Resource(window, "FontMono")).Name, tag.FontFamily.Name);
        Assert.Equal((double)Resource(window, "TextSizeMeta"), tag.FontSize);
        Assert.Equal(((ISolidColorBrush)Resource(window, "BrushPencilGray")).Color, Assert.IsAssignableFrom<ISolidColorBrush>(tag.Foreground).Color);
        var lastChip = ChipRemove(window, "Project DECA, remove");
        Assert.True(tag.TranslatePoint(default, window)!.Value.X > Right(lastChip, window), "the tag sits after the chips");
        var send = Assert.Single(VisibleButtons(window, "Send message"));
        Assert.True(Math.Abs(Right(tag, window) - Right(send, window)) <= 1, "the tag ends at the row's right end, under Send");
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheChipsRow_TakesNoHeight_WithNoHints(bool expanded)
    {
        using var culture = new EnglishCulture();
        var (window, shell) = Show(source: CaptureModelSource.Ollama, expanded: expanded);
        var row = window.FindControl<Control>(expanded ? "ChatHintsRow" : "ComposerHintsRow");
        Assert.NotNull(row);

        Type(window, shell, "call the dentist");
        Assert.Empty(shell.Chat.Hints);
        Assert.False(row.IsVisible, "with no hints the row must collapse");
        if (!expanded)
        {
            Assert.Equal(44, window.FindControl<Border>("ComposerStrip")!.Bounds.Height);
        }

        Type(window, shell, DecaSentence);
        Assert.True(row.IsEffectivelyVisible);
        Assert.True(row.Bounds.Height > 0);
        window.Close();
    }

    [AvaloniaFact]
    public void ChipsGrowTheCollapsedStrip_AndTheSurfaceAboveMakesRoom_At1280x800()
    {
        using var culture = new EnglishCulture();
        var (window, shell) = Show();
        var strip = window.FindControl<Border>("ComposerStrip")!;
        var host = window.FindControl<Control>("SectionHost")!;
        Assert.Equal(44, strip.Bounds.Height);
        var hostBottomBefore = Bottom(host, window);

        Type(window, shell, DecaSentence);

        Assert.True(strip.Bounds.Height > 44, $"the strip stayed {strip.Bounds.Height}px tall");
        Assert.True(Bottom(host, window) <= Top(strip, window) + 0.5, "the strip covers the surface");
        Assert.True(Bottom(host, window) < hostBottomBefore, "the surface did not give the row room");
        Assert.True(Right(strip, window) <= window.ClientSize.Width + 0.5, "the strip scrolls sideways");
        var input = Input(window, expanded: false);
        Assert.True(input.Bounds.Height <= 42.5, "the 44px input line must not grow with the chips");
        window.Close();
    }

    // ---- Send ----

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void EachState_HasExactlyOneSend_ALimePrimaryButton_NamedSendMessage(bool expanded)
    {
        var (window, shell) = Show(expanded: expanded);

        var send = Assert.Single(VisibleButtons(window, "Send message"));
        Assert.Empty(VisibleButtons(window, "Send"));
        Assert.Contains("primary", send.Classes);
        Assert.Same(shell.Chat.SubmitCommand, send.Command);
        Assert.Contains(send.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Send" && text.IsEffectivelyVisible);
        var input = Input(window, expanded);
        Assert.True(send.TranslatePoint(default, window)!.Value.X >= Right(input, window), "Send sits right of the input");
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClickingSend_SubmitsTheMessage(bool expanded)
    {
        var (window, shell) = Show(expanded: expanded);
        Type(window, shell, "Review the economics chapter");

        Click(window, Assert.Single(VisibleButtons(window, "Send message")));

        var sent = Assert.IsType<ChatUserMessageViewModel>(shell.Chat.Items[0]);
        Assert.Equal("Review the economics chapter", sent.Text);
        Assert.Equal(string.Empty, shell.Chat.InputText);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Enter_StillSubmits(bool expanded)
    {
        var (window, shell) = Show(expanded: expanded);
        var input = Input(window, expanded);
        input.Focus();
        Type(window, shell, "Review the economics chapter");

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, keySymbol: null);
        Render(window);

        var sent = Assert.IsType<ChatUserMessageViewModel>(shell.Chat.Items[0]);
        Assert.Equal("Review the economics chapter", sent.Text);
        window.Close();
    }

    // ---- First run ----

    [AvaloniaFact]
    public void TheFirstRunPlaceholder_RendersInFull_OnACleanProfile_At1280x800()
    {
        var (window, _) = Show();
        var input = Input(window, expanded: false);

        var placeholder = Assert.Single(
            input.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Text == ChatViewModel.FirstRunPlaceholder && text.IsEffectivelyVisible);
        var natural = new TextBlock
        {
            Text = placeholder.Text,
            FontFamily = placeholder.FontFamily,
            FontSize = placeholder.FontSize,
            FontWeight = placeholder.FontWeight,
        };
        natural.Measure(Size.Infinity);

        // The placeholder sits in the text box's scroller, which sizes it to its text and
        // clips it; what the user sees is the box's own width less its padding.
        var shown = input.Bounds.Width - input.Padding.Left - input.Padding.Right;
        Assert.True(
            natural.DesiredSize.Width <= shown + 0.5,
            $"the sentence needs {natural.DesiredSize.Width}px but the input shows {shown}px");
        window.Close();
    }

    // ---- Reference captures (opt-in) ----

    [AvaloniaFact]
    public void CaptureComposerReferenceScreens()
    {
        var directory = Environment.GetEnvironmentVariable("BEBOOSTED_SCREENSHOT_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "BEBOOSTED_SCREENSHOT_DIR is not set");
        Directory.CreateDirectory(directory!);
        using var culture = new EnglishCulture();

        foreach (var (width, height) in new[] { (1440, 960), (1280, 800) })
        {
            var (window, shell) = Show(width, height, CaptureModelSource.Ollama, expanded: true);
            Type(window, shell, DecaSentence);
            Save(window, directory!, $"composer-hints-{width}x{height}.png");
            window.Close();
        }

        var (collapsed, collapsedShell) = Show(1280, 800, CaptureModelSource.Ollama);
        Type(collapsed, collapsedShell, DecaSentence);
        Save(collapsed, directory!, "composer-hints-collapsed-1280x800.png");
        collapsed.Close();

        var (firstRun, _) = Show(1280, 800);
        Save(firstRun, directory!, "composer-first-run-1280x800.png");
        firstRun.Close();
    }

    private static void Save(Window window, string directory, string name)
    {
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        frame.Save(Path.Combine(directory, name), new PngBitmapEncoderOptions());
    }
}
