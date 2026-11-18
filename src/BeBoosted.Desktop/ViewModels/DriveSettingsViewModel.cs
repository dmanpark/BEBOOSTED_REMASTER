using BeBoosted.Application.Drive;
using BeBoosted.Desktop.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Serilog;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The Settings "Google Drive" section: paste a Client ID and secret, connect through the
/// browser, disconnect. The saved secret is never read back into the entry box, and no
/// exception text is ever shown - every failure maps to a fixed sentence.
/// </summary>
public sealed partial class DriveSettingsViewModel : ViewModelBase
{
    private readonly DriveConnectionService service;
    private readonly DriveConnection connection;
    private readonly IFileRevealService opener;
    private CancellationTokenSource? attempt;
    private string? message;
    private bool isWaiting;

    public DriveSettingsViewModel(
        DriveConnectionService service, DriveConnection connection, IFileRevealService opener)
    {
        this.service = service;
        this.connection = connection;
        this.opener = opener;
        ClientIdEntry = connection.ClientId ?? string.Empty;
    }

    [ObservableProperty]
    public partial string ClientIdEntry { get; set; } = string.Empty;

    /// <summary>The entry box only; the stored secret is write-only.</summary>
    [ObservableProperty]
    public partial string ClientSecretEntry { get; set; } = string.Empty;

    public bool IsAvailable => service.IsAvailable;

    public bool IsConnected => connection.IsConnected;

    public bool IsWaiting => isWaiting;

    public string StatusLine
    {
        get
        {
            if (!IsAvailable)
            {
                return "Google Drive connection is Windows-only for now.";
            }

            if (isWaiting)
            {
                return "Waiting for your browser…";
            }

            if (connection.IsConnected)
            {
                return connection.AccountEmail is { } email ? $"Connected as {email}" : "Connected";
            }

            return message ?? (connection.SignInExpired ? "Not connected — sign-in expired." : string.Empty);
        }
    }

    private bool CanConnect() => IsAvailable && !isWaiting && !connection.IsConnected;

    private bool CanDisconnect() => !isWaiting && connection.IsConnected;

    private bool CanCancel() => isWaiting;

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectAsync()
    {
        using var source = new CancellationTokenSource();
        attempt = source;
        message = null;
        SetWaiting(true);
        try
        {
            await service.ConnectAsync(
                ClientIdEntry, ClientSecretEntry, uri => opener.OpenUrl(uri.AbsoluteUri), source.Token);
            ClientSecretEntry = string.Empty;
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            // The user pressed Cancel: back to the not-connected line, no error.
        }
        catch (DriveConnectException error)
        {
            // The cause carries Google's status and error code only, never a token or secret.
            Log.Warning(error, "Connecting Google Drive failed ({Failure})", error.Failure);
            message = SentenceFor(error.Failure);
        }
        catch (SqliteException error)
        {
            Log.Error(error, "Could not persist the Google Drive connection");
            message = "That didn't save — try again.";
        }
        catch (Exception error)
        {
            Log.Error(error, "Connecting Google Drive failed");
            message = UnexpectedLine;
        }
        finally
        {
            attempt = null;
            SetWaiting(false);
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => attempt?.Cancel();

    [RelayCommand(CanExecute = nameof(CanDisconnect))]
    private async Task DisconnectAsync()
    {
        message = null;
        try
        {
            await service.DisconnectAsync(CancellationToken.None);
        }
        catch (SqliteException error)
        {
            Log.Error(error, "Could not persist disconnecting Google Drive");
            message = "That didn't save — try again.";
        }
        catch (Exception error)
        {
            Log.Error(error, "Disconnecting Google Drive failed");
            message = UnexpectedLine;
        }
        finally
        {
            Refresh();
        }
    }

    private const string UnexpectedLine = "Something went wrong connecting — details are in the log.";

    private static string SentenceFor(DriveConnectFailure failure) => failure switch
    {
        DriveConnectFailure.TimedOut => "Connection timed out — try again.",
        DriveConnectFailure.Denied => "Google didn't grant access — try again.",
        DriveConnectFailure.Rejected => "Google rejected the Client ID or secret — check them and try again.",
        DriveConnectFailure.Unreachable => "Couldn't reach Google — check your connection and try again.",
        DriveConnectFailure.MissingClient => "Paste the Client ID and Client secret first.",
        _ => UnexpectedLine,
    };

    private void SetWaiting(bool value)
    {
        isWaiting = value;
        OnPropertyChanged(nameof(IsWaiting));
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(StatusLine));
        ConnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
    }
}
