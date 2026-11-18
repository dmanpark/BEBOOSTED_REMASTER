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
        catch (GoogleOAuthException ex)
        {
            // Google not answering the exchange (rate limit, server error) says nothing about
            // the Client ID or secret; every other refusal does (Ruling 19).
            throw new DriveConnectException(
                ex.Status == 429 || ex.Status >= 500 ? DriveConnectFailure.Unreachable : DriveConnectFailure.Rejected,
                ex);
        }
        catch (HttpRequestException ex)
        {
            throw new DriveConnectException(DriveConnectFailure.Unreachable, ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new DriveConnectException(DriveConnectFailure.Unreachable, ex);
        }
    }

    public Task RevokeAsync(string refreshToken, CancellationToken ct) => oauth.RevokeAsync(refreshToken, ct);
}
