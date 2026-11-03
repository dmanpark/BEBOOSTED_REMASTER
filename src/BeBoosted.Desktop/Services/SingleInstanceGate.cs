using System.Security.Cryptography;
using System.Text;

namespace BeBoosted.Desktop.Services;

/// <summary>
/// One running copy per data root. Two copies on the same profile would each keep their
/// own in-memory view of one database and silently overwrite each other's writes, and a
/// desktop shortcut makes a second launch an easy accident. The claim is a named mutex
/// keyed on the data root rather than on the app, so a <c>BEBOOSTED_DATA_DIR</c> run
/// against a throwaway profile is still admitted while the installed app is open.
/// </summary>
public sealed class SingleInstanceGate : IDisposable
{
    private readonly Mutex _mutex;

    private SingleInstanceGate(Mutex mutex) => _mutex = mutex;

    /// <summary>
    /// The session-local mutex name for a data root. The path is hashed, not embedded:
    /// mutex names may not contain backslashes, and the name is visible to other
    /// processes in the session.
    /// </summary>
    public static string MutexNameFor(string dataDirectory)
    {
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory))
            .ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return @"Local\BeBoosted.Instance." + Convert.ToHexString(hash, 0, 16);
    }

    /// <summary>
    /// Claims the data root, or returns null when another copy already holds it. The
    /// caller keeps the returned gate alive for the life of the process and disposes it
    /// on the thread that acquired it (a mutex is owned by a thread, not a process).
    /// </summary>
    public static SingleInstanceGate? TryAcquire(string dataDirectory)
    {
        var mutex = new Mutex(initiallyOwned: true, MutexNameFor(dataDirectory), out var createdNew);
        if (createdNew)
        {
            return new SingleInstanceGate(mutex);
        }

        // Opening an existing mutex never takes ownership, so there is nothing to release.
        mutex.Dispose();
        return null;
    }

    public void Dispose()
    {
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Released from a thread that does not own it. Closing the handle below still
            // frees the claim once the process exits, so shutdown must not fail over it.
        }

        _mutex.Dispose();
    }
}
