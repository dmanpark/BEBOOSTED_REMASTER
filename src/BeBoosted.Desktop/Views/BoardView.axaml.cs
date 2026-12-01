using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// The Board. Image thumbnails are made here, never in a view model: each is decoded once from
/// the stored bytes at card size and kept per resource and modified time, so a refresh, a
/// search or a chip change reuses it and an edited image decodes again. The Add flyout's
/// handlers are the File shelf's, moved with the markup they serve until A6 replaces it.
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

    public BoardView()
    {
        InitializeComponent();
    }

    private ProjectDetailViewModel? Vm => DataContext as ProjectDetailViewModel;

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

    // ---- chips ----------------------------------------------------------------------------

    /// <summary><c>All</c> has no File to open, so its chip has no menu.</summary>
    private void OnChipMenuOpening(object? sender, CancelEventArgs e)
    {
        if (sender is ContextMenu { DataContext: not BoardChipViewModel { IsFile: true } })
        {
            e.Cancel = true;
        }
    }

    // ---- Add (the File shelf's actions until A6) -------------------------------------------

    private void OnCreateFileClick(object? sender, RoutedEventArgs e)
    {
        if (Vm?.TryCreateFile() == true)
        {
            ProjectsView.CloseFlyout(sender);
        }
    }

    private void OnNewFileFlyoutOpening(object? sender, EventArgs e)
    {
        if (Vm is { } detail)
        {
            detail.RefreshDriveConnection();
            detail.ClearLinkErrors();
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
