using System.Text.Json;

namespace Hearth.Core.Services;

/// <summary>One entry in the bell: an alert Hearth raised, kept whether or not it reached the phone or the tray.</summary>
public sealed class HearthNotification
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public DateTimeOffset Time { get; set; } = DateTimeOffset.Now;
    /// <summary>approvals, heartbeat, tasks, followups, routines, recap, problems or update.</summary>
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string? ConversationId { get; set; }
    /// <summary>The approval it asks about, so the bell can answer it while it's still waiting.</summary>
    public string? ApprovalId { get; set; }
    /// <summary>Where opening it goes when it isn't about a chat (for example settings?tab=about).</summary>
    public string? Link { get; set; }
    public bool Read { get; set; }

    /// <summary>The app address it opens: its link, else its chat, else the Inbox.</summary>
    public string Href => Link ?? (ConversationId is { } c ? $"c/{c}" : "inbox");
}

/// <summary>
/// The notification history behind the bell in the top bar: every alert, read or not, newest first. Kept in
/// notifications.json in the data folder (the last 300), so it survives restarts and shows on every device.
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
    }

    private string FilePath => Path.Combine(paths.DataDirectory, "notifications.json");

    /// <summary>Something was added, read or cleared.</summary>
    public event Action? Changed;

    /// <summary>How many haven't been read (kept current, so the bell can show it without loading the file).</summary>
    public int Unread { get; private set; }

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
            return true;
        });
        return n;
    }

    /// <summary>Adds it unless one of the same kind and title is already there (an update found again after a restart).</summary>
    public async Task AddOnceAsync(HearthAlert alert)
    {
        if ((await ListAsync()).Any(n => n.Kind == alert.Kind && n.Title == alert.Title)) return;
        await AddAsync(alert);
    }

    public Task MarkReadAsync(string id) => ChangeAsync(s => SetRead(s.Items.Where(n => n.Id == id)));

    /// <summary>Opening a chat reads what was about it.</summary>
    public Task MarkChatReadAsync(string conversationId) =>
        Unread == 0 ? Task.CompletedTask : ChangeAsync(s => SetRead(s.Items.Where(n => n.ConversationId == conversationId)));

    public Task MarkAllReadAsync() => ChangeAsync(s => SetRead(s.Items));

    public Task ClearAsync() => ChangeAsync(s =>
    {
        if (s.Items.Count == 0) return false;
        s.Items.Clear();
        return true;
    });

    /// <summary>Notifications that came in after a time (for the daily summary).</summary>
    public async Task<List<HearthNotification>> SinceAsync(DateTimeOffset since) =>
        (await ListAsync()).Where(n => n.Time > since).ToList();

    public async Task<DateTimeOffset?> SummarySentAsync()
    {
        await _lock.WaitAsync();
        try { return (await LoadAsync()).SummarySent; }
        finally { _lock.Release(); }
    }

    public Task SetSummarySentAsync(DateTimeOffset when) => ChangeAsync(s => { s.SummarySent = when; return true; }, notify: false);

    private static bool SetRead(IEnumerable<HearthNotification> items)
    {
        var changed = false;
        foreach (var n in items.Where(n => !n.Read)) { n.Read = true; changed = true; }
        return changed;
    }

    private async Task ChangeAsync(Func<Saved, bool> change, bool notify = true)
    {
        var changed = false;
        await _lock.WaitAsync();
        try
        {
            var s = await LoadAsync();
            if (change(s))
            {
                changed = true;
                Unread = s.Items.Count(n => !n.Read);
                try { await Json.WriteAtomicAsync(FilePath, s); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* kept in memory; written next time */ }
            }
        }
        finally { _lock.Release(); }
        if (changed && notify)
            try { Changed?.Invoke(); } catch { /* a listener's problem */ }
    }

    /// <summary>Loads once (call inside the lock). A damaged file starts the list over rather than breaking the bell.</summary>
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
        Unread = _saved.Items.Count(n => !n.Read);
        return _saved;
    }

    /// <summary>Reads the file so <see cref="Unread"/> is right before anyone opens the bell.</summary>
    public async Task WarmAsync()
    {
        await _lock.WaitAsync();
        try { await LoadAsync(); }
        finally { _lock.Release(); }
    }
}
