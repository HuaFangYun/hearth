using System.Security.Cryptography;
using System.Text;

namespace Hearth.Core.Services;

public sealed class SavedLogin
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    /// <summary>What bots call it, e.g. "github" or "work email".</summary>
    public string Name { get; set; } = "";
    /// <summary>Site or app it's for, e.g. github.com — shown to bots.</summary>
    public string Site { get; set; } = "";
    public string Username { get; set; } = "";
    /// <summary>AES-GCM: nonce(12) | tag(16) | ciphertext, base64.</summary>
    public string PasswordSealed { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    /// <summary>The bots that may use it (<see cref="Models.Bot.PlainId"/>: Hearth itself). Empty: every bot.</summary>
    public List<string> AllowedBotIds { get; set; } = [];

    /// <summary>Whether <paramref name="botId"/> may use it (null: a chat with Hearth itself).</summary>
    public bool AllowedFor(string? botId) => AllowedBotIds.Count == 0 || AllowedBotIds.Contains(botId ?? Models.Bot.PlainId);

    /// <summary>How bots see it in the tool's list.</summary>
    public string Describe() => $"\"{Name}\"{(Site.Length > 0 ? $" ({Site})" : "")}{(AllowedBotIds.Count > 0 ? " [only some bots]" : "")}";
}

/// <summary>
/// Logins bots can fill in (browser or desktop) without the password ever going through the model or the chat.
/// Passwords are encrypted with a random key kept in the app data folder (owner-only permissions where the OS
/// supports it). That protects them from casual reading and from chat/log files, not from someone who can read
/// your user account's files.
/// </summary>
public sealed class LoginVault(IAppPaths paths)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private List<SavedLogin>? _cache;
    private string FilePath => Path.Combine(paths.DataDirectory, "logins.json");

    public event Action? Changed;

    public async Task<List<SavedLogin>> ListAsync()
    {
        await _lock.WaitAsync();
        try { return (await LoadAsync()).OrderBy(l => l.Name).ToList(); }
        finally { _lock.Release(); }
    }

    public async Task<SavedLogin?> FindAsync(string nameOrSite) => Find(await ListAsync(), nameOrSite);

    /// <summary>
    /// The saved login a bot asked for, when it may use it (<paramref name="botId"/> null: Hearth itself). Throws with
    /// a message for the bot when there's none, or it's kept for other bots.
    /// </summary>
    public async Task<SavedLogin> FindForAsync(string nameOrSite, string? botId, string? botName)
    {
        var all = await ListAsync();
        return Find(all.Where(l => l.AllowedFor(botId)).ToList(), nameOrSite)
            ?? throw new InvalidOperationException(Find(all, nameOrSite) is { } kept
                ? $"The saved login \"{kept.Name}\" is set aside for other bots, so {botName ?? "Hearth"} can't use it. The user can change that on the Computer page."
                : "No saved login with that name. Ask the user to add it on the Computer page.");
    }

    /// <summary>Why this bot can't use that login, or null when it can.</summary>
    public async Task<string?> RefusalForAsync(string nameOrSite, string? botId, string? botName)
    {
        try { await FindForAsync(nameOrSite, botId, botName); return null; }
        catch (InvalidOperationException ex) { return ex.Message; }
    }

    private static SavedLogin? Find(List<SavedLogin> all, string nameOrSite)
    {
        var q = nameOrSite.Trim();
        return all.FirstOrDefault(l => l.Name.Equals(q, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(l => l.Site.Equals(q, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(l => l.Site.Length > 0 && q.Contains(l.Site, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Saves a login. Pass password = null to keep the existing one.</summary>
    public async Task SaveAsync(SavedLogin login, string? password)
    {
        await _lock.WaitAsync();
        try
        {
            var list = await LoadAsync();
            if (password is not null) login.PasswordSealed = Seal(password);
            login.UpdatedAt = DateTimeOffset.Now;
            var i = list.FindIndex(l => l.Id == login.Id);
            if (i >= 0) list[i] = login; else list.Add(login);
            await Json.WriteAtomicAsync(FilePath, list);
        }
        finally { _lock.Release(); }
        Changed?.Invoke();
    }

    public async Task DeleteAsync(string id)
    {
        await _lock.WaitAsync();
        try
        {
            var list = await LoadAsync();
            list.RemoveAll(l => l.Id == id);
            await Json.WriteAtomicAsync(FilePath, list);
        }
        finally { _lock.Release(); }
        Changed?.Invoke();
    }

    /// <summary>Decrypts a password for a fill tool. Never return this to the model.</summary>
    public string RevealPassword(SavedLogin login) => login.PasswordSealed.Length == 0 ? "" : Open(login.PasswordSealed);

    private async Task<List<SavedLogin>> LoadAsync() => _cache ??= await Json.ReadAsync<List<SavedLogin>>(FilePath) ?? [];

    private readonly SecretBox _box = new(paths);
    private string Seal(string plain) => _box.Seal(plain);
    private string Open(string sealedText) => _box.Open(sealedText);
}
