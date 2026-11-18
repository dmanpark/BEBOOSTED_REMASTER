using System.Net;
using System.Text;
using BeBoosted.Application.Abstractions;
using BeBoosted.Infrastructure.Drive;

namespace BeBoosted.Tests.Drive;

public sealed class GoogleOAuthTests
{
    internal sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public string? LastBody { get; private set; }
        public Uri? LastUri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return respond(request);
        }
    }

    internal sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset Now => now;
        public DateOnly Today => DateOnly.FromDateTime(now.DateTime);
    }

    internal static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static readonly DateTimeOffset Now = new(2026, 11, 3, 12, 0, 0, TimeSpan.Zero);

    private static (GoogleOAuth OAuth, StubHandler Handler) Create(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new StubHandler(respond);
        return (new GoogleOAuth(new GoogleDriveHttp(handler), new FixedClock(Now)), handler);
    }

    [Fact]
    public void Pkce_ChallengeMatchesRfc7636Example()
    {
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            Pkce.ChallengeFor("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
        var (verifier, challenge) = Pkce.Create();
        Assert.Equal(64, verifier.Length);
        Assert.Equal(Pkce.ChallengeFor(verifier), challenge);
    }

    [Fact]
    public void AuthorizationUri_CarriesEveryRequiredParameter()
    {
        var (oauth, _) = Create(_ => Json("{}"));

        var uri = oauth.BuildAuthorizationUri("id 1&x", new Uri("http://127.0.0.1:5000/"), "chal", "st+ate");

        Assert.StartsWith("https://accounts.google.com/o/oauth2/v2/auth?", uri.ToString());
        var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
        Assert.Equal("id 1&x", q["client_id"]);
        Assert.Equal("http://127.0.0.1:5000/", q["redirect_uri"]);
        Assert.Equal("code", q["response_type"]);
        Assert.Equal("https://www.googleapis.com/auth/drive.readonly", q["scope"]);
        Assert.Equal("chal", q["code_challenge"]);
        Assert.Equal("S256", q["code_challenge_method"]);
        Assert.Equal("offline", q["access_type"]);
        Assert.Equal("consent", q["prompt"]);
        Assert.Equal("st+ate", q["state"]);
    }

    [Fact]
    public async Task Exchange_PostsCodeVerifierAndRedirect_AndReadsTokens()
    {
        var (oauth, handler) = Create(_ => Json(
            """{"access_token":"at","expires_in":3600,"refresh_token":"rt","token_type":"Bearer","scope":"x"}"""));

        var tokens = await oauth.ExchangeCodeAsync("cid", "sec", "the-code", "ver",
            new Uri("http://127.0.0.1:5000/"), TestContext.Current.CancellationToken);

        Assert.Equal("https://oauth2.googleapis.com/token", handler.LastUri!.ToString());
        var form = System.Web.HttpUtility.ParseQueryString(handler.LastBody!);
        Assert.Equal("cid", form["client_id"]);
        Assert.Equal("sec", form["client_secret"]);
        Assert.Equal("the-code", form["code"]);
        Assert.Equal("ver", form["code_verifier"]);
        Assert.Equal("authorization_code", form["grant_type"]);
        Assert.Equal("http://127.0.0.1:5000/", form["redirect_uri"]);
        Assert.Equal("at", tokens.AccessToken);
        Assert.Equal("rt", tokens.RefreshToken);
        Assert.Equal(Now.AddSeconds(3600), tokens.ExpiresAt);
    }

    [Fact]
    public async Task Refresh_InvalidGrant_ThrowsWithThatCode()
    {
        var (oauth, _) = Create(_ => Json("""{"error":"invalid_grant","error_description":"bad"}""", HttpStatusCode.BadRequest));

        var ex = await Assert.ThrowsAsync<GoogleOAuthException>(() =>
            oauth.RefreshAsync("cid", "sec", "rt", TestContext.Current.CancellationToken));

        Assert.Equal("invalid_grant", ex.ErrorCode);
        Assert.Equal(400, ex.Status);
    }
}
