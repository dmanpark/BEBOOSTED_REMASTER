using System.Text.RegularExpressions;

namespace BeBoosted.Application.Drive;

/// <summary>Extracts a Drive folder id from a pasted link or a bare id.</summary>
public static partial class DriveFolderLink
{
    [GeneratedRegex("^[A-Za-z0-9_-]{10,}$")]
    private static partial Regex BareId();

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex UrlId();

    public static string? TryParse(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (BareId().IsMatch(trimmed))
        {
            return trimmed;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("https" or "http")
            || !uri.Host.Equals("drive.google.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var folders = Array.IndexOf(segments, "folders");
        if (folders >= 0 && folders + 1 < segments.Length && UrlId().IsMatch(segments[folders + 1]))
        {
            return segments[folders + 1];
        }

        if (segments is ["open"])
        {
            foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = pair.IndexOf('=');
                if (eq > 0 && pair[..eq] == "id" && UrlId().IsMatch(pair[(eq + 1)..]))
                {
                    return pair[(eq + 1)..];
                }
            }
        }

        return null;
    }
}
