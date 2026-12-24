using System.Text.Json;

namespace Hearth.Core.Services;

/// <summary>One alert Hearth raised, kept whether or not it reached the phone or the tray.</summary>
public sealed class HearthNotification
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public DateTimeOffset Time { get; set; } = DateTimeOffset.Now;
    /// <summary>approvals, heartbeat, tasks, followups, routines, recap, problems or update.</summary>
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string? ConversationId { get; set; }
    /// <summary>The approval it asked about.</summary>
    public string? ApprovalId { get; set; }
    /// <summary>Where it points when it isn't about a chat (for example settings?tab=about).</summary>
    public string? Link { get; set; }
}

/// <summary>
/// The alert history: every alert Hearth raised, newest first, including ones quiet hours or the daily summary held
/// back. The daily summary counts what came in since it last went out. Kept in notifications.json in the data folder
/// (the last 300), so it survives restarts.
/// </summary>
public sealed class NotificationCenter(IAppPaths paths)
{
    private const int Keep = 300;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Saved? _saved;

    private sealed class Saved
    {
        public List<HearthNotification> Items { get; set; } = [];
        /// <summary>When the last daily summary went out (it covers what came in since).</summary>
        public DateTimeOffset? SummarySent { get; set; }
        /// <summary>When the user last looked at the list (in the dock at the top of the screen).</summary>
        public DateTimeOffset? Seen { get; set; }
    }

    /// <summary>One was added, or the list was looked at.</summary>
    public event Action? Changed;

    private string FilePath => Path.Combine(paths.DataDirectory, "notifications.json");

    public async Task<IReadOnlyList<HearthNotification>> ListAsync()
    {
        await _lock.WaitAsync();
        try { return (await LoadAsync()).Items.OrderByDescending(n => n.Time).ToList(); }
        finally { _lock.Release(); }
    }

    public async Task<HearthNotification> AddAsync(HearthAlert alert)
    {
        var n = new HearthNotification
        {
            Kind = alert.Kind, Title = alert.Title, Detail = alert.Detail, ConversationId = alert.ConversationId,
            ApprovalId = alert.ApprovalId, Link = alert.Link,
        };
        await ChangeAsync(s =>
        {
            s.Items.Add(n);
            if (s.Items.Count > Keep) s.Items.RemoveRange(0, s.Items.Count - Keep);
        });
        RaiseChanged();
        return n;
    }

    /// <summary>Adds it unless one of the same kind and title is already there (an update found again after a restart).</summary>
    public async Task AddOnceAsync(HearthAlert alert)
    {
        if ((await ListAsync()).Any(n => n.Kind == alert.Kind && n.Title == alert.Title)) return;
        await AddAsync(alert);
    }

    /// <summary>Notifications that came in after a time (for the daily summary).</summary>
    public async Task<List<HearthNotification>> SinceAsync(DateTimeOffset since) =>
        (await ListAsync()).Where(n => n.Time > since).ToList();

    public async Task<DateTimeOffset?> SummarySentAsync()
    {
        await _lock.WaitAsync();
        try { return (await LoadAsync()).SummarySent; }
        finally { _lock.Release(); }
    }

    public Task SetSummarySentAsync(DateTimeOffset when) => ChangeAsync(s => s.SummarySent = when);

    /// <summary>When the user last looked at the list; null if never.</summary>
    public async Task<DateTimeOffset?> SeenAsync()
    {
        await _lock.WaitAsync();
        try { return (await LoadAsync()).Seen; }
        finally { _lock.Release(); }
    }

    public async Task SetSeenAsync(DateTimeOffset when)
    {
        await ChangeAsync(s => s.Seen = when);
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); } catch { /* a closed window */ }
    }

    private async Task ChangeAsync(Action<Saved> change)
    {
        await _lock.WaitAsync();
        try
        {
            var s = await LoadAsync();
            change(s);
            try { await Json.WriteAtomicAsync(FilePath, s); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* kept in memory; written next time */ }
        }
        finally { _lock.Release(); }
    }

    /// <summary>Loads once (call inside the lock). A damaged file starts the list over rather than breaking alerts.</summary>
    private async Task<Saved> LoadAsync()
    {
        if (_saved is not null) return _saved;
        try
        {
            if (File.Exists(FilePath))
            {
                await using var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                _saved = await JsonSerializer.DeserializeAsync<Saved>(fs, Json.Options);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException) { _saved = null; }
        _saved ??= new Saved();
        return _saved;
    }
}
