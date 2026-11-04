using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Drive;
using BeBoosted.Domain.Projects;
using Microsoft.Extensions.Logging;

namespace BeBoosted.Infrastructure.Drive;

/// <summary>
/// Google Drive REST v3, read-only. Every failure leaves as a <see cref="DriveClientException"/>
/// (caller cancellation excepted), and nothing logged carries a token, secret, or header.
/// </summary>
public sealed class GoogleDriveClient(
    GoogleDriveHttp http,
    GoogleOAuth oauth,
    DriveConnection connection,
    ISecretProtector protector,
    IClock clock,
    ILogger<GoogleDriveClient> logger) : IDriveClient
{
    private const string BaseUrl = "https://www.googleapis.com/drive/v3/";
    private const string EntryFields = "id,name,mimeType,modifiedTime,webViewLink,shortcutDetails(targetId,targetMimeType)";
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim _tokenGate = new(1, 1);
    private GoogleAccessToken? _token;
    private string? _tokenCipher;

    /// <summary>
    /// One item, which is NoAccess when it is in the trash (Ruling 17): a trashed folder's
    /// contents are trashed with it, so its listing is empty with 200 OK, and this read is
    /// the only place the trash shows.
    /// </summary>
    public async Task<DriveEntry> GetItemAsync(string id, CancellationToken ct)
    {
        var url = $"{BaseUrl}files/{Uri.EscapeDataString(id)}?fields={Uri.EscapeDataString(EntryFields + ",trashed")}&supportsAllDrives=true";
        using var doc = await GetJsonAsync(url, ct);
        var entry = ParseEntry(doc.RootElement);
        if (doc.RootElement.TryGetProperty("trashed", out var trashed) && trashed.ValueKind == JsonValueKind.True)
        {
            throw Wrap(DriveSyncProblem.NoAccess, "The Drive item is in the trash.");
        }

        return entry;
    }

    public async Task<IReadOnlyList<DriveEntry>> ListChildrenAsync(string folderId, CancellationToken ct)
    {
        var entries = new List<DriveEntry>();
        string? pageToken = null;
        var seenPages = new HashSet<string>();
        do
        {
            var url = BaseUrl + "files"
                + "?q=" + Uri.EscapeDataString($"'{folderId.Replace("\\", "\\\\").Replace("'", "\\'")}' in parents and trashed=false")
                + "&fields=" + Uri.EscapeDataString($"nextPageToken,files({EntryFields})")
                + "&pageSize=1000&supportsAllDrives=true&includeItemsFromAllDrives=true"
                + "&orderBy=" + Uri.EscapeDataString("folder,name_natural")
                + (pageToken is null ? "" : "&pageToken=" + Uri.EscapeDataString(pageToken));
            using var doc = await GetJsonAsync(url, ct);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw Unreadable("The Drive listing was not an object.");
            }

            if (root.TryGetProperty("files", out var files))
            {
                if (files.ValueKind != JsonValueKind.Array)
                {
                    throw Unreadable("The Drive listing's files were not an array.");
                }

                entries.AddRange(files.EnumerateArray().Select(ParseEntry));
            }

            pageToken = root.TryGetProperty("nextPageToken", out var next) && next.ValueKind == JsonValueKind.String
                ? next.GetString()
                : null;

            if (!string.IsNullOrEmpty(pageToken) && !seenPages.Add(pageToken))
            {
                throw Unreadable("The Drive listing repeated a page token.");
            }
        }
        while (!string.IsNullOrEmpty(pageToken));

        return entries;
    }

    public Task<string> ExportTextAsync(string fileId, string exportMimeType, CancellationToken ct) =>
        SendAsync(
            $"{BaseUrl}files/{Uri.EscapeDataString(fileId)}/export?mimeType={Uri.EscapeDataString(exportMimeType)}",
            ct);

    public async Task<string> GetAccountEmailAsync(CancellationToken ct)
    {
        using var doc = await GetJsonAsync($"{BaseUrl}about?fields={Uri.EscapeDataString("user(emailAddress)")}", ct);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty("user", out var user)
            && user.ValueKind == JsonValueKind.Object
            && user.TryGetProperty("emailAddress", out var email)
            && email.ValueKind == JsonValueKind.String
            && email.GetString() is { Length: > 0 } address)
        {
            return address;
        }

        throw Unreadable("The Drive account reply had no email address.");
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        var body = await SendAsync(url, ct);
        try
        {
            return JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw Wrap(DriveSyncProblem.UnreadableReply, "Google Drive sent a reply that could not be read.", ex);
        }
    }

    /// <summary>One authorized GET, with a single refresh-and-retry on 401. Returns the body of a 2xx.</summary>
    private async Task<string> SendAsync(string url, CancellationToken ct)
    {
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                var token = await GetAccessTokenAsync(forceRefresh: attempt > 0, ct);
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var response = await http.Client.SendAsync(request, ct);
                var body = await response.Content.ReadAsStringAsync(ct);
                if (response.IsSuccessStatusCode)
                {
                    return body;
                }

                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    if (attempt == 0)
                    {
                        continue;
                    }

                    throw Wrap(DriveSyncProblem.SignInExpired, "Google Drive rejected the sign-in.");
                }

                throw MapStatus(response.StatusCode, body);
            }
        }
        catch (DriveClientException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            throw Wrap(DriveSyncProblem.Unreachable, "Google Drive could not be reached.", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw Wrap(DriveSyncProblem.Unreachable, "Google Drive did not answer in time.", ex);
        }
    }

    private DriveClientException MapStatus(HttpStatusCode status, string body)
    {
        var code = (int)status;
        var reasons = Reasons(body);
        if (reasons.Count > 0)
        {
            logger.LogWarning("Google Drive replied {Status} with reasons {Reasons}", code, string.Join(",", reasons));
        }

        return status switch
        {
            HttpStatusCode.Forbidden when IsRateLimit(body) =>
                Wrap(DriveSyncProblem.Unreachable, "Google Drive is rate limiting requests."),
            HttpStatusCode.Forbidden or HttpStatusCode.NotFound =>
                Wrap(DriveSyncProblem.NoAccess, $"Google Drive denied access ({code})."),
            _ when code == 429 || code >= 500 =>
                Wrap(DriveSyncProblem.Unreachable, $"Google Drive is unavailable ({code})."),
            _ => Wrap(DriveSyncProblem.UnreadableReply, $"Google Drive sent an unexpected reply ({code})."),
        };
    }

    private static bool IsRateLimit(string body) =>
        Reasons(body).Any(r => r is "rateLimitExceeded" or "userRateLimitExceeded");

    private static List<string> Reasons(string body)
    {
        var result = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.Object
                && error.TryGetProperty("errors", out var errors)
                && errors.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in errors.EnumerateArray())
                {
                    if (e.ValueKind == JsonValueKind.Object
                        && e.TryGetProperty("reason", out var reason)
                        && reason.ValueKind == JsonValueKind.String
                        && reason.GetString() is { } text)
                    {
                        result.Add(text);
                    }
                }
            }
        }
        catch (JsonException)
        {
        }

        return result;
    }

    private async Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken ct)
    {
        await _tokenGate.WaitAsync(ct);
        try
        {
            var cipher = connection.ProtectedRefreshToken;
            if (cipher is null)
            {
                _token = null;
                _tokenCipher = null;
                throw Wrap(DriveSyncProblem.NotConnected, "Google Drive is not connected.");
            }

            if (_tokenCipher != cipher)
            {
                _token = null;
            }

            if (!forceRefresh && _token is { } cached && clock.Now < cached.ExpiresAt - ExpiryMargin)
            {
                return cached.Token;
            }

            _token = null;
            var clientId = connection.ClientId;
            var secret = connection.ProtectedClientSecret is { } protectedSecret ? protector.TryUnprotect(protectedSecret) : null;
            var refresh = protector.TryUnprotect(cipher);
            if (clientId is null || secret is null || refresh is null)
            {
                throw Wrap(DriveSyncProblem.NotConnected, "Google Drive is not connected.");
            }

            try
            {
                _token = await oauth.RefreshAsync(clientId, secret, refresh, ct);
                _tokenCipher = cipher;
                return _token.Token;
            }
            catch (GoogleOAuthException ex)
                when (ex.ErrorCode is "invalid_grant" or "invalid_client" or "unauthorized_client")
            {
                // Only the connection this refresh was made for may be cleared; a newer Connect or a
                // deliberate Disconnect during the await must survive a stale rejection.
                if (connection.ProtectedRefreshToken == cipher)
                {
                    connection.Clear(signInExpired: true);
                }

                _token = null;
                _tokenCipher = null;
                throw Wrap(DriveSyncProblem.SignInExpired, "Google sign-in has expired.", ex);
            }
            catch (GoogleOAuthException ex)
            {
                throw Wrap(
                    ex.Status == 429 || ex.Status >= 500 ? DriveSyncProblem.Unreachable : DriveSyncProblem.UnreadableReply,
                    "Google would not issue an access token.",
                    ex);
            }
        }
        finally
        {
            _tokenGate.Release();
        }
    }

    private DriveEntry ParseEntry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            throw Unreadable("A Drive entry was not an object.");
        }

        var id = Text(item, "id") ?? throw Unreadable("A Drive entry had no id.");
        // Drive allows an empty name, which the planner titles "Untitled"; only a missing one is unreadable.
        var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
            ? n.GetString()!
            : throw Unreadable("A Drive entry had no name.");
        var mime = Text(item, "mimeType") ?? throw Unreadable("A Drive entry had no mimeType.");
        DateTimeOffset? modified = Text(item, "modifiedTime") is { } stamp
            && DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
                ? parsed
                : null;
        string? targetId = null;
        string? targetMime = null;
        if (item.TryGetProperty("shortcutDetails", out var shortcut) && shortcut.ValueKind == JsonValueKind.Object)
        {
            targetId = Text(shortcut, "targetId");
            targetMime = Text(shortcut, "targetMimeType");
        }

        return new DriveEntry(
            id, name, mime, modified,
            Text(item, "webViewLink") ?? $"https://drive.google.com/open?id={id}",
            targetId, targetMime);
    }

    private static string? Text(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s
            ? s
            : null;

    private DriveClientException Unreadable(string message) => Wrap(DriveSyncProblem.UnreadableReply, message);

    private DriveClientException Wrap(DriveSyncProblem problem, string message, Exception? inner = null)
    {
        logger.LogWarning(inner, "Google Drive call failed ({Problem}): {Message}", problem, message);
        return new DriveClientException(problem, message, inner);
    }
}
