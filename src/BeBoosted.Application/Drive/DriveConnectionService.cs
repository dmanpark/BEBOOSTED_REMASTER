using BeBoosted.Application.Abstractions;

namespace BeBoosted.Application.Drive;

/// <summary>Connects and disconnects the Google Drive account, keeping every secret protected at rest.</summary>
public sealed class DriveConnectionService
{
    public static readonly TimeSpan AuthorizationTimeout = TimeSpan.FromMinutes(5);

    private readonly DriveConnection connection;
    private readonly ISecretProtector protector;
    private readonly IDriveAuthorizer authorizer;
    private readonly IDriveClient client;
    private readonly TimeSpan authorizationTimeout;

    public DriveConnectionService(
        DriveConnection connection, ISecretProtector protector, IDriveAuthorizer authorizer, IDriveClient client)
        : this(connection, protector, authorizer, client, AuthorizationTimeout)
    {
    }

    internal DriveConnectionService(
        DriveConnection connection,
        ISecretProtector protector,
        IDriveAuthorizer authorizer,
        IDriveClient client,
        TimeSpan authorizationTimeout)
    {
        this.connection = connection;
        this.protector = protector;
        this.authorizer = authorizer;
        this.client = client;
        this.authorizationTimeout = authorizationTimeout;
    }

    public bool IsAvailable => protector.IsAvailable;

    public async Task ConnectAsync(string clientId, string clientSecret, Action<Uri> openBrowser, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new DriveConnectException(DriveConnectFailure.MissingClient);
        }

        if (!protector.IsAvailable)
        {
            throw new InvalidOperationException("No secret protector is available on this platform.");
        }

        clientId = clientId.Trim();
        clientSecret = clientSecret.Trim();
        connection.ClientId = clientId;
        connection.ProtectedClientSecret = protector.Protect(clientSecret);

        string refreshToken;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(authorizationTimeout);
            try
            {
                refreshToken = await authorizer.AuthorizeAsync(clientId, clientSecret, openBrowser, timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && timeout.IsCancellationRequested)
            {
                throw new DriveConnectException(DriveConnectFailure.TimedOut);
            }
        }

        connection.ProtectedRefreshToken = protector.Protect(refreshToken);

        try
        {
            connection.AccountEmail = await client.GetAccountEmailAsync(ct);
        }
        catch (DriveClientException)
        {
            connection.AccountEmail = null;
        }
    }

    public async Task DisconnectAsync(CancellationToken ct)
    {
        if (connection.ProtectedRefreshToken is { } cipher && protector.TryUnprotect(cipher) is { } token)
        {
            try
            {
                await authorizer.RevokeAsync(token, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // best effort: the local sign-out below is what matters
            }
        }

        connection.Clear(signInExpired: false);
    }
}
