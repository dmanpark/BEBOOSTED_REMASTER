using System.Net;
using System.Text;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Drive;
using BeBoosted.Domain.Projects;
using BeBoosted.Infrastructure.Drive;
using BeBoosted.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace BeBoosted.Tests.Drive;

public sealed class GoogleDriveClientTests
{
    private sealed class ReversibleProtector : ISecretProtector
    {
        public bool IsAvailable => true;
        public string Protect(string plaintext) => "enc:" + plaintext;
        public string? TryUnprotect(string ciphertext) =>
            ciphertext.StartsWith("enc:", StringComparison.Ordinal) ? ciphertext[4..] : null;
    }

    private sealed class MutableClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now { get; set; } = now;
        public DateOnly Today => DateOnly.FromDateTime(Now.DateTime);
    }

    private sealed class Recorder(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string> Auth { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            Auth.Add(request.Headers.Authorization?.ToString() ?? "");
            return Task.FromResult(respond(request));
        }

        public int TokenPosts => Requests.Count(r => r.RequestUri!.Host == "oauth2.googleapis.com");

        public IEnumerable<HttpRequestMessage> DriveCalls =>
            Requests.Where(r => r.RequestUri!.Host == "www.googleapis.com");
    }

    private static readonly DateTimeOffset Now = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static bool IsToken(HttpRequestMessage r) => r.RequestUri!.Host == "oauth2.googleapis.com";

    private static string TokenJson(string token = "at-1") =>
        "{\"access_token\":\"" + token + "\",\"expires_in\":3600}";

    private static (GoogleDriveClient Client, Recorder Handler, DriveConnection Connection, MutableClock Clock) Create(
        Func<HttpRequestMessage, HttpResponseMessage> respond, bool connected = true)
    {
        var handler = new Recorder(respond);
        var http = new GoogleDriveHttp(handler);
        var clock = new MutableClock(Now);
        var protector = new ReversibleProtector();
        var connection = new DriveConnection(new InMemorySettingsStore());
        if (connected)
        {
            connection.ClientId = "cid";
            connection.ProtectedClientSecret = protector.Protect("sec");
            connection.ProtectedRefreshToken = protector.Protect("rt");
        }

        var client = new GoogleDriveClient(
            http, new GoogleOAuth(http, clock), connection, protector, clock, NullLogger<GoogleDriveClient>.Instance);
        return (client, handler, connection, clock);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListChildren_FollowsPagesAndSendsTheSharedDriveFlags()
    {
        var (client, handler, _, _) = Create(r =>
        {
            if (IsToken(r)) return Json(TokenJson());
            var q = System.Web.HttpUtility.ParseQueryString(r.RequestUri!.Query);
            return q["pageToken"] is null
                ? Json("""{"nextPageToken":"p2","files":[{"id":"a","name":"A","mimeType":"application/vnd.google-apps.document","modifiedTime":"2026-11-01T10:00:00.000Z","webViewLink":"https://x/a"}]}""")
                : Json("""{"files":[{"id":"b","name":"B","mimeType":"application/vnd.google-apps.shortcut","webViewLink":"https://x/b","shortcutDetails":{"targetId":"t","targetMimeType":"application/vnd.google-apps.folder"}}]}""");
        });

        var entries = await client.ListChildrenAsync("folder1", Ct);

        Assert.Equal(["a", "b"], entries.Select(e => e.Id));
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero), entries[0].ModifiedTime);
        Assert.Null(entries[1].ModifiedTime);
        Assert.Equal("t", entries[1].ShortcutTargetId);
        Assert.Equal("application/vnd.google-apps.folder", entries[1].ShortcutTargetMimeType);
        var calls = handler.DriveCalls.ToList();
        Assert.Equal(2, calls.Count);
        Assert.All(handler.Auth.Where(a => a != ""), a => Assert.Equal("Bearer at-1", a));
        var first = System.Web.HttpUtility.ParseQueryString(calls[0].RequestUri!.Query);
        Assert.Equal("/drive/v3/files", calls[0].RequestUri!.AbsolutePath);
        Assert.Equal("'folder1' in parents and trashed=false", first["q"]);
        Assert.Equal(
            "nextPageToken,files(id,name,mimeType,modifiedTime,webViewLink,shortcutDetails(targetId,targetMimeType))",
            first["fields"]);
        Assert.Equal("1000", first["pageSize"]);
        Assert.Equal("true", first["supportsAllDrives"]);
        Assert.Equal("true", first["includeItemsFromAllDrives"]);
        Assert.Equal("folder,name_natural", first["orderBy"]);
        Assert.Equal("p2", System.Web.HttpUtility.ParseQueryString(calls[1].RequestUri!.Query)["pageToken"]);
    }

    [Fact]
    public async Task ListChildren_MissingWebViewLink_FallsBackToOpenUrl()
    {
        var (client, _, _, _) = Create(r => IsToken(r)
            ? Json(TokenJson())
            : Json("""{"files":[{"id":"abc","name":"A","mimeType":"text/plain"}]}"""));

        var entries = await client.ListChildrenAsync("f", Ct);

        Assert.Equal("https://drive.google.com/open?id=abc", entries[0].WebViewLink);
    }

    [Fact]
    public async Task GetItem_ReadsTheEntryFromTheFilesEndpoint()
    {
        var (client, handler, _, _) = Create(r => IsToken(r)
            ? Json(TokenJson())
            : Json("""{"id":"x","name":"X","mimeType":"text/plain","webViewLink":"https://x/x"}"""));

        var entry = await client.GetItemAsync("x", Ct);

        Assert.Equal("X", entry.Name);
        var call = handler.DriveCalls.Single();
        Assert.Equal("/drive/v3/files/x", call.RequestUri!.AbsolutePath);
        var q = System.Web.HttpUtility.ParseQueryString(call.RequestUri.Query);
        Assert.Equal("true", q["supportsAllDrives"]);
        Assert.Equal(
            "id,name,mimeType,modifiedTime,webViewLink,shortcutDetails(targetId,targetMimeType),trashed", q["fields"]);
    }

    /// <summary>
    /// Ruling 17: a trashed folder's children are trashed too, so its listing is empty with
    /// 200 OK. The item read is the only place the trash shows, and it reads as no access.
    /// </summary>
    [Fact]
    public async Task GetItem_Trashed_IsNoAccess()
    {
        var (client, handler, _, _) = Create(r => IsToken(r)
            ? Json(TokenJson())
            : Json("""{"id":"x","name":"X","mimeType":"application/vnd.google-apps.folder","trashed":true}"""));

        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.GetItemAsync("x", Ct));

        Assert.Equal(DriveSyncProblem.NoAccess, ex.Problem);
        var q = System.Web.HttpUtility.ParseQueryString(handler.DriveCalls.Single().RequestUri!.Query);
        Assert.Contains("trashed", q["fields"]!.Split(','));
    }

    [Fact]
    public async Task GetItem_NotTrashed_IsReturned()
    {
        var (client, _, _, _) = Create(r => IsToken(r)
            ? Json(TokenJson())
            : Json("""{"id":"x","name":"X","mimeType":"application/vnd.google-apps.folder","trashed":false}"""));

        Assert.Equal(DriveTypes.Folder, (await client.GetItemAsync("x", Ct)).MimeType);
    }

    /// <summary>Drive allows an empty name; the planner titles it "Untitled". Only a missing name is unreadable.</summary>
    [Fact]
    public async Task EmptyName_IsAccepted()
    {
        var (client, _, _, _) = Create(r => IsToken(r)
            ? Json(TokenJson())
            : Json("""{"files":[{"id":"a","name":"","mimeType":"text/plain","webViewLink":"https://x/a"}]}"""));

        var entry = Assert.Single(await client.ListChildrenAsync("f", Ct));

        Assert.Equal(("a", ""), (entry.Id, entry.Name));
    }

    [Fact]
    public async Task Export_SendsTheMimeTypeAndReturnsTheBody()
    {
        var (client, handler, _, _) = Create(r => IsToken(r)
            ? Json(TokenJson())
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("hello body") });

        var text = await client.ExportTextAsync("f1", "text/plain", Ct);

        Assert.Equal("hello body", text);
        var call = handler.DriveCalls.Single();
        Assert.Equal("/drive/v3/files/f1/export", call.RequestUri!.AbsolutePath);
        Assert.Equal("text/plain", System.Web.HttpUtility.ParseQueryString(call.RequestUri.Query)["mimeType"]);
    }

    [Fact]
    public async Task GetAccountEmail_ReadsAbout_AndFailuresAreWrapped()
    {
        var (client, handler, _, _) = Create(r => IsToken(r)
            ? Json(TokenJson())
            : Json("""{"user":{"emailAddress":"me@example.com"}}"""));
        Assert.Equal("me@example.com", await client.GetAccountEmailAsync(Ct));
        var call = handler.DriveCalls.Single();
        Assert.Equal("/drive/v3/about", call.RequestUri!.AbsolutePath);
        Assert.Equal("user(emailAddress)", System.Web.HttpUtility.ParseQueryString(call.RequestUri.Query)["fields"]);

        var (missing, _, _, _) = Create(r => IsToken(r) ? Json(TokenJson()) : Json("""{"user":{}}"""));
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => missing.GetAccountEmailAsync(Ct));
        Assert.Equal(DriveSyncProblem.UnreadableReply, ex.Problem);

        var (net, _, _, _) = Create(r => IsToken(r) ? Json(TokenJson()) : throw new HttpRequestException("down"));
        ex = await Assert.ThrowsAsync<DriveClientException>(() => net.GetAccountEmailAsync(Ct));
        Assert.Equal(DriveSyncProblem.Unreachable, ex.Problem);
    }

    [Fact]
    public async Task AccessToken_IsCachedUntilNearExpiry()
    {
        var (client, handler, _, clock) = Create(r => IsToken(r) ? Json(TokenJson()) : Json("""{"files":[]}"""));

        await client.ListChildrenAsync("f", Ct);
        await client.ListChildrenAsync("f", Ct);
        Assert.Equal(1, handler.TokenPosts);

        clock.Now = Now.AddSeconds(3600 - 59);
        await client.ListChildrenAsync("f", Ct);
        Assert.Equal(2, handler.TokenPosts);
    }

    [Fact]
    public async Task AccessToken_IsDiscardedWhenTheConnectionChanges()
    {
        var (client, handler, connection, _) = Create(r => IsToken(r) ? Json(TokenJson()) : Json("""{"files":[]}"""));
        await client.ListChildrenAsync("f", Ct);

        connection.ProtectedRefreshToken = new ReversibleProtector().Protect("rt-other");
        await client.ListChildrenAsync("f", Ct);
        Assert.Equal(2, handler.TokenPosts);

        connection.Clear(signInExpired: false);
        var before = handler.Requests.Count;
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.ListChildrenAsync("f", Ct));
        Assert.Equal(DriveSyncProblem.NotConnected, ex.Problem);
        Assert.Equal(before, handler.Requests.Count);
    }

    [Fact]
    public async Task Status401_RefreshesOnceThenSucceeds()
    {
        var driveCalls = 0;
        var tokens = 0;
        var (client, handler, _, _) = Create(r =>
        {
            if (IsToken(r)) return Json(TokenJson($"at-{++tokens}"));
            return ++driveCalls == 1 ? Json("{}", HttpStatusCode.Unauthorized) : Json("""{"files":[]}""");
        });

        await client.ListChildrenAsync("f", Ct);

        Assert.Equal(2, handler.TokenPosts);
        Assert.Equal("Bearer at-2", handler.Auth.Last());
    }

    [Fact]
    public async Task Status401Twice_IsSignInExpired()
    {
        var (client, _, _, _) = Create(r => IsToken(r) ? Json(TokenJson()) : Json("{}", HttpStatusCode.Unauthorized));
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.ListChildrenAsync("f", Ct));
        Assert.Equal(DriveSyncProblem.SignInExpired, ex.Problem);
    }

    [Theory]
    [InlineData(404, DriveSyncProblem.NoAccess)]
    [InlineData(403, DriveSyncProblem.NoAccess)]
    [InlineData(429, DriveSyncProblem.Unreachable)]
    [InlineData(503, DriveSyncProblem.Unreachable)]
    public async Task Status_MapsToProblem(int status, DriveSyncProblem expected)
    {
        var (client, _, _, _) = Create(r => IsToken(r) ? Json(TokenJson()) : Json("{}", (HttpStatusCode)status));
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.GetItemAsync("x", Ct));
        Assert.Equal(expected, ex.Problem);
    }

    [Theory]
    [InlineData("rateLimitExceeded")]
    [InlineData("userRateLimitExceeded")]
    public async Task RateLimit403_IsUnreachable(string reason)
    {
        var body = "{\"error\":{\"code\":403,\"errors\":[{\"reason\":\"" + reason + "\"}]}}";
        var (client, _, _, _) = Create(r => IsToken(r) ? Json(TokenJson()) : Json(body, HttpStatusCode.Forbidden));
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.GetItemAsync("x", Ct));
        Assert.Equal(DriveSyncProblem.Unreachable, ex.Problem);
    }

    [Fact]
    public async Task Timeout_IsUnreachable_NotACrash()
    {
        var (client, _, _, _) = Create(r =>
            IsToken(r) ? Json(TokenJson()) : throw new TaskCanceledException("timeout"));
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.ListChildrenAsync("f", Ct));
        Assert.Equal(DriveSyncProblem.Unreachable, ex.Problem);
    }

    [Fact]
    public async Task CallerCancellation_StillPropagates()
    {
        using var cts = new CancellationTokenSource();
        var (client, _, _, _) = Create(r =>
        {
            if (IsToken(r)) return Json(TokenJson());
            cts.Cancel();
            throw new TaskCanceledException();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.ListChildrenAsync("f", cts.Token));
    }

    [Fact]
    public async Task GarbledJson_IsUnreadableReply()
    {
        var (client, _, _, _) = Create(r => IsToken(r) ? Json(TokenJson()) : Json("<html>not json"));
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.ListChildrenAsync("f", Ct));
        Assert.Equal(DriveSyncProblem.UnreadableReply, ex.Problem);
    }

    [Fact]
    public async Task MissingFields_AreUnreadableReply()
    {
        var (client, _, _, _) = Create(r =>
            IsToken(r) ? Json(TokenJson()) : Json("""{"id":"x","mimeType":"text/plain"}"""));
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.GetItemAsync("x", Ct));
        Assert.Equal(DriveSyncProblem.UnreadableReply, ex.Problem);
    }

    [Fact]
    public async Task InvalidGrant_ClearsTheConnectionAndIsSignInExpired()
    {
        var (client, _, connection, _) = Create(_ =>
            Json("""{"error":"invalid_grant"}""", HttpStatusCode.BadRequest));

        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.ListChildrenAsync("f", Ct));

        Assert.Equal(DriveSyncProblem.SignInExpired, ex.Problem);
        Assert.True(connection.SignInExpired);
        Assert.False(connection.IsConnected);
    }

    [Fact]
    public async Task Status400_IsUnreadableReply()
    {
        var (client, _, _, _) = Create(r => IsToken(r) ? Json(TokenJson()) : Json("{}", HttpStatusCode.BadRequest));
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.GetItemAsync("x", Ct));
        Assert.Equal(DriveSyncProblem.UnreadableReply, ex.Problem);
    }

    [Theory]
    [InlineData("invalid_client")]
    [InlineData("unauthorized_client")]
    public async Task RefreshInvalidClient_ClearsAndIsSignInExpired(string code)
    {
        var (client, _, connection, _) = Create(_ =>
            Json("{\"error\":\"" + code + "\"}", HttpStatusCode.Unauthorized));
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.ListChildrenAsync("f", Ct));
        Assert.Equal(DriveSyncProblem.SignInExpired, ex.Problem);
        Assert.True(connection.SignInExpired);
        Assert.False(connection.IsConnected);
    }

    [Fact]
    public async Task RefreshServerError_IsUnreachable_AndKeepsTheConnection()
    {
        var (client, _, connection, _) = Create(_ => Json("{}", HttpStatusCode.ServiceUnavailable));
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.ListChildrenAsync("f", Ct));
        Assert.Equal(DriveSyncProblem.Unreachable, ex.Problem);
        Assert.True(connection.IsConnected);
        Assert.False(connection.SignInExpired);
    }

    [Fact]
    public async Task StaleInvalidGrant_DoesNotClearANewToken()
    {
        DriveConnection? conn = null;
        var (client, _, connection, _) = Create(r =>
        {
            conn!.ProtectedRefreshToken = new ReversibleProtector().Protect("rt-new");
            return Json("""{"error":"invalid_grant"}""", HttpStatusCode.BadRequest);
        });
        conn = connection;

        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.ListChildrenAsync("f", Ct));

        Assert.Equal(DriveSyncProblem.SignInExpired, ex.Problem);
        Assert.True(connection.IsConnected);
        Assert.False(connection.SignInExpired);
    }

    [Fact]
    public async Task RepeatedPageToken_IsUnreadableReply()
    {
        var (client, _, _, _) = Create(r => IsToken(r)
            ? Json(TokenJson())
            : Json("""{"nextPageToken":"same","files":[]}"""));
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.ListChildrenAsync("f", Ct));
        Assert.Equal(DriveSyncProblem.UnreadableReply, ex.Problem);
    }

    [Fact]
    public async Task FolderIdWithQuoteAndBackslash_IsEscapedInQ()
    {
        var (client, handler, _, _) = Create(r => IsToken(r) ? Json(TokenJson()) : Json("""{"files":[]}"""));
        await client.ListChildrenAsync(@"it's\x", Ct);
        var q = System.Web.HttpUtility.ParseQueryString(handler.DriveCalls.Single().RequestUri!.Query)["q"];
        Assert.Equal(@"'it\'s\\x' in parents and trashed=false", q);
    }

    [Fact]
    public async Task NoToken_IsNotConnected_WithoutAnyRequest()
    {
        var (client, handler, _, _) = Create(_ => Json("{}"), connected: false);
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.ListChildrenAsync("f", Ct));
        Assert.Equal(DriveSyncProblem.NotConnected, ex.Problem);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task UndecryptableToken_IsNotConnected_WithoutAnyRequest()
    {
        var (client, handler, connection, _) = Create(_ => Json("{}"));
        connection.ProtectedRefreshToken = "garbage";
        var ex = await Assert.ThrowsAsync<DriveClientException>(() => client.ListChildrenAsync("f", Ct));
        Assert.Equal(DriveSyncProblem.NotConnected, ex.Problem);
        Assert.Empty(handler.Requests);
    }
}
