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

/// <summary>
/// A sign-in that failed in a way Settings can name. <paramref name="inner"/> carries the
/// cause for the log — status and error code only, never a token or secret.
/// </summary>
public sealed class DriveConnectException(DriveConnectFailure failure, Exception? inner = null)
    : Exception($"Google Drive sign-in failed: {failure}.", inner)
{
    public DriveConnectFailure Failure { get; } = failure;
}
