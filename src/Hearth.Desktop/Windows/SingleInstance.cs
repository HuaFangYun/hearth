using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace Hearth.Desktop.Windows;

/// <summary>
/// One Hearth per data folder. It keeps running with its window closed, so opening it again brings that window back
/// instead of starting a second copy on the same files. "Hearth.exe --quit" closes the running one (for updates and scripts).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class SingleInstance : IDisposable
{
    private readonly EventWaitHandle _show, _quit;
    private readonly List<RegisteredWaitHandle> _waits = [];

    private SingleInstance(EventWaitHandle show, EventWaitHandle quit) => (_show, _quit) = (show, quit);

    private static string Name(string dataFolder, string what)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataFolder)).ToUpperInvariant();
        return $"Hearth-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder)))[..16]}-{what}";
    }

    /// <summary>This run's claim on the data folder, or null when Hearth is already running on it.</summary>
    public static SingleInstance? Claim(string dataFolder)
    {
        // Windows drops the named events with the process that made them, so a crash never leaves the folder claimed.
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, Name(dataFolder, "show"), out var first);
        if (first) return new SingleInstance(show, new EventWaitHandle(false, EventResetMode.AutoReset, Name(dataFolder, "quit")));
        show.Dispose();
        return null;
    }

    /// <summary>Asks the running Hearth to show its window.</summary>
    public static void ShowRunning(string dataFolder)
    {
        if (!EventWaitHandle.TryOpenExisting(Name(dataFolder, "show"), out var show)) return;
        using (show)
        {
            Native.AllowSetForegroundWindow(-1); // the user just opened this copy, so the window may come to the front
            show.Set();
        }
    }

    /// <summary>Asks the running Hearth to quit and waits until it has. False when it's still running after <paramref name="wait"/>.</summary>
    public static bool QuitRunning(string dataFolder, TimeSpan wait)
    {
        if (!EventWaitHandle.TryOpenExisting(Name(dataFolder, "quit"), out var quit)) return true;
        quit.Set();
        quit.Dispose(); // the name lasts while anyone holds it: only the running copy may
        for (var until = DateTime.UtcNow + wait; DateTime.UtcNow < until; Thread.Sleep(200))
        {
            if (!EventWaitHandle.TryOpenExisting(Name(dataFolder, "quit"), out var still)) return true;
            still.Dispose();
        }
        return false;
    }

    public void Listen(Action show, Action quit)
    {
        _waits.Add(ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, Timeout.Infinite, executeOnlyOnce: false));
        _waits.Add(ThreadPool.RegisterWaitForSingleObject(_quit, (_, _) => quit(), null, Timeout.Infinite, executeOnlyOnce: false));
    }

    public void Dispose()
    {
        foreach (var w in _waits) w.Unregister(null);
        _show.Dispose();
        _quit.Dispose();
    }
}
