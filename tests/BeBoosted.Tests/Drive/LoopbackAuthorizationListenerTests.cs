using System.Net;
using System.Net.Sockets;
using System.Text;
using BeBoosted.Application.Drive;
using BeBoosted.Infrastructure.Drive;
using static BeBoosted.Tests.Drive.GoogleOAuthTests;

namespace BeBoosted.Tests.Drive;

public sealed class LoopbackAuthorizationListenerTests
{
    private static async Task<string> RawGetAsync(Uri baseUri, string pathAndQuery, CancellationToken ct)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, baseUri.Port, ct);
        var stream = tcp.GetStream();
        var request = Encoding.ASCII.GetBytes($"GET {pathAndQuery} HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n");
        await stream.WriteAsync(request, ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return await reader.ReadToEndAsync(ct);
    }

    [Fact]
    public async Task Listener_ReturnsTheRootRedirect_IgnoringFavicon()
    {
        var ct = TestContext.Current.CancellationToken;
        using var listener = LoopbackAuthorizationListener.Start();
        Assert.Matches(@"^http://127\.0\.0\.1:\d+/$", listener.RedirectUri.ToString());
        var wait = listener.WaitAsync(ct);

        var favicon = await RawGetAsync(listener.RedirectUri, "/favicon.ico", ct);
        Assert.StartsWith("HTTP/1.1 200 OK", favicon);
        Assert.False(wait.IsCompleted);

        var root = await RawGetAsync(listener.RedirectUri, "/?code=abc&state=xyz", ct);
        Assert.StartsWith("HTTP/1.1 200 OK", root);
        Assert.Contains("text/html; charset=utf-8", root);
        Assert.Contains("You can close this tab and return to BeBoosted.", root);

        var redirect = await wait;
        Assert.Equal(new AuthorizationRedirect("abc", "xyz", null), redirect);
    }

    [Fact]
    public void Listener_DisposeReleasesThePort()
    {
        var listener = LoopbackAuthorizationListener.Start();
        var port = listener.RedirectUri.Port;
        listener.Dispose();

        var rebound = new TcpListener(IPAddress.Loopback, port);
        rebound.Start();
        rebound.Stop();
    }

    private static GoogleDriveAuthorizer CreateAuthorizer(out StubHandler handler)
    {
        handler = new StubHandler(_ => Json(
            """{"access_token":"at","expires_in":3600,"refresh_token":"rt-final","token_type":"Bearer"}"""));
        var oauth = new GoogleOAuth(new GoogleDriveHttp(handler), new FixedClock(DateTimeOffset.UnixEpoch));
        return new GoogleDriveAuthorizer(oauth);
    }

    private static (string State, Uri Redirect) Parse(Uri authUri)
    {
        var q = System.Web.HttpUtility.ParseQueryString(authUri.Query);
        return (q["state"]!, new Uri(q["redirect_uri"]!));
    }

    private static void Fire(Uri redirect, string query) =>
        _ = Task.Run(async () =>
        {
            using var http = new HttpClient();
            try { await http.GetAsync(redirect + "?" + query); } catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException) { }
        });

    [Fact]
    public async Task Authorize_StateMismatch_IsIgnoredUntilTheRealRedirect()
    {
        var authorizer = CreateAuthorizer(out var handler);

        var token = await authorizer.AuthorizeAsync("cid", "sec", uri =>
        {
            var (state, redirect) = Parse(uri);
            // The wrong-state request is answered before the real one is sent, so the mismatch is
            // always seen first.
            _ = Task.Run(async () =>
            {
                using var http = new HttpClient();
                await http.GetAsync(redirect + "?code=evil&state=wrong");
                await http.GetAsync(redirect + $"?code=abc&state={Uri.EscapeDataString(state)}");
            });
        }, TestContext.Current.CancellationToken);

        Assert.Equal("rt-final", token);
        Assert.Contains("code=abc", handler.LastBody);
        Assert.DoesNotContain("evil", handler.LastBody);
    }

    [Fact]
    public void Listener_DisposeTwice_DoesNotThrow()
    {
        var listener = LoopbackAuthorizationListener.Start();
        listener.Dispose();
        listener.Dispose();
    }

    [Fact]
    public async Task Authorize_HttpTimeoutDuringExchange_IsUnreachable()
    {
        var handler = new StubHandler(_ => throw new TaskCanceledException());
        var authorizer = new GoogleDriveAuthorizer(
            new GoogleOAuth(new GoogleDriveHttp(handler), new FixedClock(DateTimeOffset.UnixEpoch)));

        var ex = await Assert.ThrowsAsync<DriveConnectException>(() => authorizer.AuthorizeAsync("cid", "sec", uri =>
        {
            var (state, redirect) = Parse(uri);
            Fire(redirect, $"code=abc&state={Uri.EscapeDataString(state)}");
        }, TestContext.Current.CancellationToken));

        Assert.Equal(DriveConnectFailure.Unreachable, ex.Failure);
    }

    /// <summary>
    /// Ruling 19: Google failing to answer the code exchange (429, 5xx) is a reach problem,
    /// not a verdict on the Client ID — and the cause rides along for the log.
    /// </summary>
    [Theory]
    [InlineData(503, null, DriveConnectFailure.Unreachable)]
    [InlineData(429, null, DriveConnectFailure.Unreachable)]
    [InlineData(500, "internal_failure", DriveConnectFailure.Unreachable)]
    [InlineData(401, "invalid_client", DriveConnectFailure.Rejected)]
    [InlineData(400, "invalid_grant", DriveConnectFailure.Rejected)]
    public async Task Authorize_ExchangeFailure_MapsByStatus_AndKeepsTheCause(
        int status, string? code, DriveConnectFailure expected)
    {
        var body = code is null ? "" : "{\"error\":\"" + code + "\"}";
        var handler = new StubHandler(_ => Json(body, (HttpStatusCode)status));
        var authorizer = new GoogleDriveAuthorizer(
            new GoogleOAuth(new GoogleDriveHttp(handler), new FixedClock(DateTimeOffset.UnixEpoch)));

        var ex = await Assert.ThrowsAsync<DriveConnectException>(() => authorizer.AuthorizeAsync("cid", "sec", uri =>
        {
            var (state, redirect) = Parse(uri);
            Fire(redirect, $"code=abc&state={Uri.EscapeDataString(state)}");
        }, TestContext.Current.CancellationToken));

        Assert.Equal(expected, ex.Failure);
        var cause = Assert.IsType<GoogleOAuthException>(ex.InnerException);
        Assert.Equal((status, code), (cause.Status, cause.ErrorCode));
    }

    [Fact]
    public async Task Authorize_AccessDenied_IsDenied()
    {
        var authorizer = CreateAuthorizer(out _);

        var ex = await Assert.ThrowsAsync<DriveConnectException>(() => authorizer.AuthorizeAsync("cid", "sec", uri =>
        {
            var (state, redirect) = Parse(uri);
            Fire(redirect, $"error=access_denied&state={Uri.EscapeDataString(state)}");
        }, TestContext.Current.CancellationToken));

        Assert.Equal(DriveConnectFailure.Denied, ex.Failure);
    }

    [Fact]
    public async Task Authorize_CancelledThenRetried_SecondAttemptSucceeds()
    {
        var authorizer = CreateAuthorizer(out _);
        using var cts = new CancellationTokenSource();
        var opened = new TaskCompletionSource();

        var first = authorizer.AuthorizeAsync("cid", "sec", _ => opened.SetResult(), cts.Token);
        await opened.Task.WaitAsync(TestContext.Current.CancellationToken);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        var token = await authorizer.AuthorizeAsync("cid", "sec", uri =>
        {
            var (state, redirect) = Parse(uri);
            Fire(redirect, $"code=abc&state={Uri.EscapeDataString(state)}");
        }, TestContext.Current.CancellationToken);

        Assert.Equal("rt-final", token);
    }
}
