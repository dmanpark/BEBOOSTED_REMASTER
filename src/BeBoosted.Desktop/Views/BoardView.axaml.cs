using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Application.Projects;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// The Board. Image thumbnails are made here, never in a view model: each is decoded once from
/// the stored bytes at card size and kept per resource and modified time, so a refresh, a
/// search or a chip change reuses it and an edited image decodes again. The pickers, the
/// flyouts a menu item opens and the closing of the Add flyout are the view's; everything they
/// decide is the view model's.
/// </summary>
public partial class BoardView : UserControl
{
    /// <summary>
    /// The width thumbnails decode to: a card is 192px at its narrowest and rarely past 300px,
    /// so this covers it at twice the scale without holding full-size photos in memory.
    /// </summary>
    private const int ThumbnailWidth = 480;

    /// <summary>More than any one project's images; past it the cache starts again.</summary>
    private const int ThumbnailCacheLimit = 256;

    private static readonly Dictionary<(ResourceId Id, DateTimeOffset ModifiedAt), Bitmap?> Thumbnails = [];

    /// <summary>The Board whose naming request this view listens for.</summary>
    private BoardViewModel? _board;

    public BoardView()
    {
        InitializeComponent();

        // Tunnelling, so a Ctrl+ or Shift+press is taken before the card's button sees it and
        // never becomes a click that opens the card.
        AddHandler(PointerPressedEvent, OnSelectingPress, RoutingStrategies.Tunnel);
    }

    private ProjectDetailViewModel? Vm => DataContext as ProjectDetailViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_board is not null)
        {
            _board.PropertyChanged -= OnBoardPropertyChanged;
        }

        _board = Vm?.Board;
        if (_board is not null)
        {
            _board.PropertyChanged += OnBoardPropertyChanged;
        }
    }

    // ---- selecting cards ------------------------------------------------------------------

    /// <summary>
    /// Ctrl+click toggles a card in the selection, Shift+click extends a range to it, and the card
    /// takes focus. A plain click still opens the card. Escape is the window's: the shell's one
    /// Escape chain clears the selection once nothing above the Board is open.
    /// </summary>
    private void OnSelectingPress(object? sender, PointerPressedEventArgs e)
    {
        var modifiers = e.KeyModifiers;
        var toggle = modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Meta);
        var extend = modifiers.HasFlag(KeyModifiers.Shift);
        if ((!toggle && !extend)
            || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || Vm?.Board is not { } board
            || (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<Button>()
                .FirstOrDefault(b => b.Classes.Contains("boardCard")) is not { DataContext: BoardCardViewModel card } button)
        {
            return;
        }

        if (extend)
        {
            board.ExtendSelection(card);
        }
        else
        {
            board.ToggleSelection(card);
        }

        button.Focus(NavigationMethod.Pointer);
        e.Handled = true;
    }

    /// <summary>The selection bar's Move to… is read as its menu opens.</summary>
    private void OnSelectionMoveOpening(object? sender, EventArgs e) => Vm?.Board.PrepareSelectionMenu();

    /// <summary>New File… in a move menu asks for the File's name in the flyout by the selection bar.</summary>
    private void OnBoardPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BoardViewModel.IsNamingMoveFile) && _board is { IsNamingMoveFile: true })
        {
            var end = this.FindControl<Panel>("BoardToolbarEnd");
            if (end is not null)
            {
                // Posted, so it opens once the menu has finished closing rather than under it.
                Dispatcher.UIThread.Post(() => FlyoutBase.ShowAttachedFlyout(end));
            }
        }
    }

    private void OnMoveToNewFileClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.Board.TryMoveToNewFile() == true)
        {
            ProjectsView.CloseFlyout(sender);
        }
    }

    private void OnMoveNewFileClosed(object? sender, EventArgs e) => Vm?.Board.CancelMoveToNewFile();

    // ---- cards ----------------------------------------------------------------------------

    private void OnThumbnailDataContextChanged(object? sender, EventArgs e)
    {
        if (sender is Image image)
        {
            image.Source = image.DataContext is BoardCardViewModel { IsImage: true } card ? ThumbnailFor(card) : null;
        }
    }

    /// <summary>The card's thumbnail, or null when its bytes are missing or will not decode.</summary>
    private static Bitmap? ThumbnailFor(BoardCardViewModel card)
    {
        var key = (card.Id, card.ModifiedAt);
        if (Thumbnails.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (Thumbnails.Count >= ThumbnailCacheLimit)
        {
            Thumbnails.Clear();
        }

        var thumbnail = Decode(card.ImagePath);
        Thumbnails[key] = thumbnail;
        return thumbnail;
    }

    private static Bitmap? Decode(string? path)
    {
        if (path is null || !File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(path);
            return Bitmap.DecodeToWidth(stream, ThumbnailWidth, BitmapInterpolationMode.MediumQuality);
        }
        catch (Exception)
        {
            // A card without a thumbnail is still a card; the decoder's failures are many.
            return null;
        }
    }

    // ---- card and chip menus --------------------------------------------------------------

    /// <summary>
    /// A context menu is not in its owner's tree until it opens, so while it is opening it has
    /// no data of its own and its Opening handler could not tell a card or a chip apart (nor
    /// All from a File). The owner hands the menu its data as the menu is asked for, before
    /// it opens.
    /// </summary>
    private void OnMenuOwnerContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is Control { ContextMenu: { } menu } owner)
        {
            menu.DataContext = owner.DataContext;
        }
    }

    /// <summary>Move to…'s targets are read as the menu opens, not on every Board reload.</summary>
    private void OnCardMenuOpening(object? sender, CancelEventArgs e)
    {
        if (sender is ContextMenu { DataContext: BoardCardViewModel card })
        {
            card.PrepareMenu();
        }
    }

    /// <summary>
    /// <c>All</c> has no File to open, rename, move or delete, so its chip has no menu. A File's
    /// chip reads Move File to…'s projects, and whether its File is syncing, as the menu opens.
    /// </summary>
    private void OnChipMenuOpening(object? sender, CancelEventArgs e)
    {
        if (sender is ContextMenu { DataContext: BoardChipViewModel { IsFile: true } chip })
        {
            chip.PrepareMenu();
        }
        else if (sender is ContextMenu)
        {
            e.Cancel = true;
        }
    }

    private void OnCardRenameClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: BoardCardViewModel card })
        {
            card.BeginRename();
            ShowAttachedFlyoutOf(card, "boardCard");
        }
    }

    private void OnChipRenameClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: BoardChipViewModel chip })
        {
            chip.BeginRename();
            ShowAttachedFlyoutOf(chip, "boardChip");
        }
    }

    /// <summary>
    /// Opens the rename flyout attached to the card or chip showing this view model. Posted, so
    /// it opens once the menu has finished closing rather than under it.
    /// </summary>
    private void ShowAttachedFlyoutOf(object viewModel, string buttonClass)
    {
        var target = this.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(b => b.Classes.Contains(buttonClass) && ReferenceEquals(b.DataContext, viewModel));
        if (target is not null)
        {
            Dispatcher.UIThread.Post(() => FlyoutBase.ShowAttachedFlyout(target));
        }
    }

    private void OnCardRenameSaveClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: BoardCardViewModel card } && card.TryCommitRename())
        {
            ProjectsView.CloseFlyout(sender);
        }
    }

    private void OnChipRenameSaveClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: BoardChipViewModel chip } && chip.TryCommitRename())
        {
            ProjectsView.CloseFlyout(sender);
        }
    }

    // ---- Add ------------------------------------------------------------------------------

    /// <summary>The flyout opens on its actions, the question answered by the last File used.</summary>
    private void OnAddFlyoutOpening(object? sender, EventArgs e) => Vm?.Board.BeginAdd();

    private void OnAddLinkClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.Board.TryAddLink() == true)
        {
            ProjectsView.CloseFlyout(sender);
        }
    }

    private void OnAddNoteClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.Board.TryAddNote() == true)
        {
            ProjectsView.CloseFlyout(sender);
        }
    }

    // The filters come from the lists the import enforces, as on the File surface.
    private async void OnAddDocumentClick(object? sender, RoutedEventArgs e)
        => await PickAndImportAsync(
            sender,
            ResourceKind.Document,
            "Add documents",
            new FilePickerFileType("Documents") { Patterns = [.. SupportedImports.PatternsFor(ResourceKind.Document)] });

    private async void OnAddImageClick(object? sender, RoutedEventArgs e)
        => await PickAndImportAsync(
            sender,
            ResourceKind.Image,
            "Add images",
            new FilePickerFileType("Images") { Patterns = [.. SupportedImports.PatternsFor(ResourceKind.Image)] });

    /// <summary>
    /// The picker is modal and closes the flyout under it; cancelling it does nothing. What the
    /// import refused is the view model's to report.
    /// </summary>
    private async Task PickAndImportAsync(object? sender, ResourceKind kind, string title, FilePickerFileType filter)
    {
        if (Vm?.Board is not { } board
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storageProvider)
        {
            return;
        }

        ProjectsView.CloseFlyout(sender);
        var picked = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = true,
            FileTypeFilter = [filter],
        });

        var paths = picked
            .Select(file => file.TryGetLocalPath())
            .OfType<string>()
            .ToList();
        board.Import(kind, paths);
    }

    // ---- New File… (the File shelf's actions) ---------------------------------------------

    private void OnCreateFileClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.TryCreateFile() == true)
        {
            ProjectsView.CloseFlyout(sender);
        }
    }

    private async void OnLinkDriveFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } detail && await detail.TryLinkDriveFolderAsync())
        {
            ProjectsView.CloseFlyout(sender);
        }
    }

    /// <summary>
    /// The import picker's pattern, for one folder: the view picks, the view model links by path.
    /// Cancelling the picker does nothing. The modal picker closes the flyout, so a refused
    /// choice, or one with no local path, is reported to the notice bar by the view model.
    /// </summary>
    private async void OnLinkLocalFolderClick(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } detail
            || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storageProvider)
        {
            return;
        }

        var picked = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Link a folder on this computer",
            AllowMultiple = false,
        });

        if (picked.Count == 0)
        {
            return;
        }

        if (detail.TryLinkLocalFolder(picked[0].TryGetLocalPath()))
        {
            ProjectsView.CloseFlyout(sender);
        }
    }
}
