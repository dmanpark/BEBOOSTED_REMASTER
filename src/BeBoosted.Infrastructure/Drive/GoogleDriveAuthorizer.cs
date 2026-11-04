using BeBoosted.Application.Drive;

namespace BeBoosted.Infrastructure.Drive;

/// <summary>Runs Google's installed-app flow: PKCE, a state check, and a loopback receiver.</summary>
public sealed class GoogleDriveAuthorizer(GoogleOAuth oauth) : IDriveAuthorizer
{
    public async Task<string> AuthorizeAsync(
        string clientId, string clientSecret, Action<Uri> openBrowser, CancellationToken ct)
    {
        using var listener = LoopbackAuthorizationListener.Start();
        var (verifier, challenge) = Pkce.Create();
        var state = Pkce.RandomToken();

        try
        {
            openBrowser(oauth.BuildAuthorizationUri(clientId, listener.RedirectUri, challenge, state));

            AuthorizationRedirect redirect;
            do
            {
                redirect = await listener.WaitAsync(ct);
            }
            while (!string.Equals(redirect.State, state, StringComparison.Ordinal));

            if (redirect.Error is not null || string.IsNullOrEmpty(redirect.Code))
            {
                throw new DriveConnectException(DriveConnectFailure.Denied);
            }

            var tokens = await oauth.ExchangeCodeAsync(
                clientId, clientSecret, redirect.Code, verifier, listener.RedirectUri, ct);
            return tokens.RefreshToken;
        }
        catch (GoogleOAuthException)
        {
            throw new DriveConnectException(DriveConnectFailure.Rejected);
        }
        catch (HttpRequestException)
        {
            throw new DriveConnectException(DriveConnectFailure.Unreachable);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DriveConnectException(DriveConnectFailure.Unreachable);
        }
    }

    public Task RevokeAsync(string refreshToken, CancellationToken ct) => oauth.RevokeAsync(refreshToken, ct);
}
