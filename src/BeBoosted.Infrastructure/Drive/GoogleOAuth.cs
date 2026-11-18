using System.Text.Json;
using BeBoosted.Application.Abstractions;

namespace BeBoosted.Infrastructure.Drive;

public sealed record GoogleTokens(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt);

public sealed record GoogleAccessToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>Google refused a token request. <see cref="ErrorCode"/> is the JSON "error" field, when present.</summary>
public sealed class GoogleOAuthException(string? errorCode, int status)
    : Exception($"Google OAuth request failed ({status}): {errorCode ?? "no error code"}.")
{
    public string? ErrorCode { get; } = errorCode;

    public int Status { get; } = status;
}

/// <summary>Google's installed-app OAuth endpoints. Requests only read-only Drive access.</summary>
public sealed class GoogleOAuth(GoogleDriveHttp http, IClock clock)
{
    public const string Scope = "https://www.googleapis.com/auth/drive.readonly";

    private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string RevokeEndpoint = "https://oauth2.googleapis.com/revoke";

    public Uri BuildAuthorizationUri(string clientId, Uri redirectUri, string challenge, string state)
    {
        var pairs = new (string Key, string Value)[]
        {
            ("client_id", clientId),
            ("redirect_uri", redirectUri.ToString()),
            ("response_type", "code"),
            ("scope", Scope),
            ("code_challenge", challenge),
            ("code_challenge_method", "S256"),
            ("access_type", "offline"),
            ("prompt", "consent"),
            ("state", state),
        };
        var query = string.Join('&', pairs.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        return new Uri($"{AuthEndpoint}?{query}");
    }

    public async Task<GoogleTokens> ExchangeCodeAsync(
        string clientId, string clientSecret, string code, string verifier, Uri redirectUri, CancellationToken ct)
    {
        using var doc = await PostAsync(TokenEndpoint, new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["grant_type"] = "authorization_code",
            ["redirect_uri"] = redirectUri.ToString(),
        }, ct);
        var root = doc.RootElement;
        return new GoogleTokens(
            Required(root, "access_token"),
            Required(root, "refresh_token"),
            ExpiryOf(root));
    }

    public async Task<GoogleAccessToken> RefreshAsync(
        string clientId, string clientSecret, string refreshToken, CancellationToken ct)
    {
        using var doc = await PostAsync(TokenEndpoint, new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["client_secret"] = clientSecret,
            ["refresh_token"] = refreshToken,
            ["grant_type"] = "refresh_token",
        }, ct);
        return new GoogleAccessToken(Required(doc.RootElement, "access_token"), ExpiryOf(doc.RootElement));
    }

    public async Task RevokeAsync(string token, CancellationToken ct)
    {
        using var doc = await PostAsync(RevokeEndpoint, new Dictionary<string, string> { ["token"] = token }, ct);
    }

    private async Task<JsonDocument> PostAsync(string endpoint, Dictionary<string, string> form, CancellationToken ct)
    {
        using var response = await http.Client.PostAsync(endpoint, new FormUrlEncodedContent(form), ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        var status = (int)response.StatusCode;
        if (!response.IsSuccessStatusCode)
        {
            throw new GoogleOAuthException(ErrorCodeOf(body), status);
        }

        try
        {
            return JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
        }
        catch (JsonException)
        {
            throw new GoogleOAuthException(null, status);
        }
    }

    private static string? ErrorCodeOf(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("error", out var e)
                   && e.ValueKind == JsonValueKind.String
                ? e.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Required(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty(name, out var v)
        && v.ValueKind == JsonValueKind.String
        && v.GetString() is { Length: > 0 } s
            ? s
            : throw new GoogleOAuthException(null, 200);

    private DateTimeOffset ExpiryOf(JsonElement root) =>
        clock.Now.AddSeconds(
            root.TryGetProperty("expires_in", out var e) && e.ValueKind == JsonValueKind.Number ? e.GetInt64() : 0);
}
