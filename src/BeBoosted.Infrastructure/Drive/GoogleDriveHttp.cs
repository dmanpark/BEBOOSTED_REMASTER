namespace BeBoosted.Infrastructure.Drive;

/// <summary>The one HttpClient the Google sign-in and Drive calls share. Tests pass a stub handler.</summary>
public sealed class GoogleDriveHttp(HttpMessageHandler? handler = null)
{
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    public HttpClient Client { get; } = new(handler ?? new HttpClientHandler()) { Timeout = RequestTimeout };
}
