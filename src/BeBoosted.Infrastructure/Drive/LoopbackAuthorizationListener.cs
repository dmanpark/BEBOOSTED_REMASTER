using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using System.Web;

namespace BeBoosted.Infrastructure.Drive;

public sealed record AuthorizationRedirect(string? Code, string? State, string? Error);

/// <summary>
/// A one-shot receiver for Google's redirect, bound to 127.0.0.1 on a free port. Every request is
/// answered with a small "you can close this tab" page; only a request for "/" yields a redirect.
/// </summary>
public sealed class LoopbackAuthorizationListener : IDisposable
{
    private const string Page = "You can close this tab and return to BeBoosted.";
    private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(5);

    private readonly TcpListener _listener;
    private int _disposed;
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<AuthorizationRedirect> _redirects = Channel.CreateUnbounded<AuthorizationRedirect>();

    private LoopbackAuthorizationListener(TcpListener listener)
    {
        _listener = listener;
        RedirectUri = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        _ = AcceptLoopAsync(_stop.Token);
    }

    public Uri RedirectUri { get; }

    public static LoopbackAuthorizationListener Start()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return new LoopbackAuthorizationListener(listener);
    }

    /// <summary>The next "/" request's query. Redirects that arrive between calls are queued, not lost.</summary>
    public async Task<AuthorizationRedirect> WaitAsync(CancellationToken ct) =>
        await _redirects.Reader.ReadAsync(ct);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _stop.Cancel();
        _listener.Stop();
        _redirects.Writer.TryComplete();
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        // Each connection is served on its own task: browsers open idle speculative connections
        // that must not hold up the real redirect.
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct);
            }
            catch (Exception ex) when (ex is ObjectDisposedException or SocketException or OperationCanceledException or InvalidOperationException)
            {
                return;
            }

            _ = ServeAsync(client, ct);
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken ct)
    {
        using var owned = client;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ConnectionTimeout);
            var stream = client.GetStream();
            var line = await ReadRequestLineAsync(stream, timeout.Token);
            var redirect = Parse(line);

            var body = Encoding.UTF8.GetBytes(Page);
            var head = Encoding.ASCII.GetBytes(
                "HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\n" +
                $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(head, timeout.Token);
            await stream.WriteAsync(body, timeout.Token);
            await stream.FlushAsync(timeout.Token);

            if (redirect is not null)
            {
                _redirects.Writer.TryWrite(redirect);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // a dropped or idle connection is not a redirect
        }
    }

    private static async Task<string> ReadRequestLineAsync(NetworkStream stream, CancellationToken ct)
    {
        // Read the whole request head, not just its first line: closing a socket with unread
        // bytes resets the connection and can discard the response the browser is waiting for.
        var bytes = new List<byte>();
        var one = new byte[1];
        while (bytes.Count < 16384)
        {
            if (await stream.ReadAsync(one, ct) == 0)
            {
                break;
            }

            bytes.Add(one[0]);
            var n = bytes.Count;
            if (n >= 4 && bytes[n - 1] == '\n' && bytes[n - 2] == '\r' && bytes[n - 3] == '\n' && bytes[n - 4] == '\r')
            {
                break;
            }
        }

        var head = Encoding.ASCII.GetString([.. bytes]);
        var end = head.IndexOf('\n');
        return (end < 0 ? head : head[..end]).TrimEnd('\r');
    }

    /// <summary>The redirect when the request line targets "/", otherwise null.</summary>
    private static AuthorizationRedirect? Parse(string requestLine)
    {
        var parts = requestLine.Split(' ');
        if (parts.Length < 2 || parts[0] != "GET")
        {
            return null;
        }

        var target = parts[1];
        var q = target.IndexOf('?');
        var path = q < 0 ? target : target[..q];
        if (path != "/")
        {
            return null;
        }

        var query = HttpUtility.ParseQueryString(q < 0 ? "" : target[(q + 1)..]);
        return new AuthorizationRedirect(query["code"], query["state"], query["error"]);
    }
}
