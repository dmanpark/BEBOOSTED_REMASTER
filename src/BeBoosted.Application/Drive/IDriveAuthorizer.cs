namespace BeBoosted.Application.Drive;

/// <summary>Signs in to Google and revokes the grant. The Google implementation lives in Infrastructure.</summary>
public interface IDriveAuthorizer
{
    /// <summary>Opens the consent page through <paramref name="openBrowser"/> and returns the refresh token.</summary>
    Task<string> AuthorizeAsync(string clientId, string clientSecret, Action<Uri> openBrowser, CancellationToken ct);

    Task RevokeAsync(string refreshToken, CancellationToken ct);
}

public enum DriveConnectFailure
{
    MissingClient,
    TimedOut,
    Denied,
    Rejected,
    Unreachable,
}

public sealed class DriveConnectException(DriveConnectFailure failure)
    : Exception($"Google Drive sign-in failed: {failure}.")
{
    public DriveConnectFailure Failure { get; } = failure;
}
