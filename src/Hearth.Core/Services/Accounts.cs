using System.Security.Cryptography;
using System.Text;

namespace Hearth.Core.Services;

/// <summary>Someone with their own Hearth: their own bots, chats, memories, documents and connections.</summary>
public sealed class Account
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "";
    /// <summary>PBKDF2-SHA256 of the password (base64), with <see cref="Salt"/>.</summary>
    public string PasswordHash { get; set; } = "";
    public string Salt { get; set; } = "";
    /// <summary>The first account: it keeps the original data folder and manages the others.</summary>
    public bool IsOwner { get; set; }
    /// <summary>
    /// The owner lets this person use this computer as the owner does: run code and commands, other agents
    /// (with the owner's logins), computer control, other computers over SSH and local folders. Off unless allowed.
    /// </summary>
    public bool ComputerAccess { get; set; }
    /// <summary>The owner always can; others only when allowed.</summary>
    public bool CanUseComputer => IsOwner || ComputerAccess;
    /// <summary>The single sign-on identity linked to this account ("issuer|subject"), or null for a password-only account.</summary>
    public string? ExternalId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    /// <summary>The Microsoft work account (Entra ID) this person signs in with, such as name@company.com.</summary>
    public string? MicrosoftUser { get; set; }
    /// <summary>That Microsoft account's object ID, saved at its first sign-in, so an address given to someone else
    /// later can't take this account over.</summary>
    public string? MicrosoftObjectId { get; set; }
}

public sealed class AccountsConfig
{
    /// <summary>Separate accounts are on: each person signs in with their name and password.</summary>
    public bool Enabled { get; set; }
    public List<Account> Accounts { get; set; } = [];
    /// <summary>Signs sign-in cookies (random, made once).</summary>
    public string CookieKey { get; set; } = "";
}

/// <summary>Who is using this page: the signed-in account (null when accounts are off).</summary>
public interface ICurrentUser
{
    Account? Account { get; }
}

/// <summary>
/// Accounts (accounts.json in the main data folder). Optional: while off, Hearth is one person's, as before. When on,
/// the owner keeps the original data folder and everyone else gets their own under accounts/&lt;id&gt;.
/// </summary>
public sealed class AccountStore(string rootDataDirectory)
{
    private const int Iterations = 120_000;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private AccountsConfig? _cache;

    public string RootDataDirectory => rootDataDirectory;
    private string FilePath => Path.Combine(rootDataDirectory, "accounts.json");

    public event Action? Changed;

    public AccountsConfig Get()
    {
        if (_cache is not null) return _cache;
        _lock.Wait();
        try { return _cache ??= Load(); }
        finally { _lock.Release(); }
    }

    private AccountsConfig Load()
    {
        var c = File.Exists(FilePath) ? System.Text.Json.JsonSerializer.Deserialize<AccountsConfig>(File.ReadAllText(FilePath), Json.Options) ?? new() : new();
        if (c.CookieKey.Length == 0) c.CookieKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        return c;
    }

    public bool Enabled => Get() is { Enabled: true, Accounts.Count: > 0 };
    public Account? Owner => Get().Accounts.FirstOrDefault(a => a.IsOwner);
    public Account? Find(string id) => Get().Accounts.FirstOrDefault(a => a.Id == id);

    /// <summary>Where an account's data lives: the owner keeps the original folder.</summary>
    public string DataDirectoryFor(Account a) => a.IsOwner ? rootDataDirectory : Path.Combine(rootDataDirectory, "accounts", a.Id);

    private async Task UpdateAsync(Action<AccountsConfig> change)
    {
        await _lock.WaitAsync();
        try
        {
            var c = _cache ??= Load();
            change(c);
            await Json.WriteAtomicAsync(FilePath, c);
        }
        finally { _lock.Release(); }
        Changed?.Invoke();
    }

    /// <param name="microsoftUser">A Microsoft sign-in for the account: then a password is optional.</param>
    public static string? Problem(string name, string password, IEnumerable<Account> existing, string? exceptId = null, string? microsoftUser = null)
    {
        if (name.Trim().Length is < 1 or > 40) return "Give a name (up to 40 characters).";
        if (existing.Any(a => a.Id != exceptId && a.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))) return $"There's already an account called {name.Trim()}.";
        if (MicrosoftProblem(microsoftUser, existing, exceptId) is { } m) return m;
        if (password.Length == 0 && !string.IsNullOrWhiteSpace(microsoftUser)) return null;
        if (password.Length < 8) return "Use a password of at least 8 characters.";
        return null;
    }

    /// <summary>Why a Microsoft sign-in address can't be used for an account (null when it can, or when it's empty).</summary>
    public static string? MicrosoftProblem(string? address, IEnumerable<Account> existing, string? exceptId = null)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        var a = address.Trim();
        if (a.Length > 200 || a.Any(char.IsWhiteSpace) || a.IndexOf('@') is < 1 || a.EndsWith('@'))
            return "Enter a Microsoft sign-in address, such as name@company.com.";
        if (existing.Any(x => x.Id != exceptId && string.Equals(x.MicrosoftUser, a, StringComparison.OrdinalIgnoreCase)))
            return $"{a} is already linked to another account.";
        return null;
    }

    private static string? Clean(string? address) => string.IsNullOrWhiteSpace(address) ? null : address.Trim();

    /// <summary>Turns accounts on with the owner's name and password (the current data becomes theirs). With a Microsoft
    /// sign-in for the owner, the password is optional.</summary>
    public async Task<string?> EnableAsync(string ownerName, string ownerPassword, string? ownerMicrosoftUser = null)
    {
        var c = Get();
        if (c.Accounts.Count == 0)
        {
            if (Problem(ownerName, ownerPassword, [], microsoftUser: ownerMicrosoftUser) is { } p) return p;
            var owner = new Account { Name = ownerName.Trim(), IsOwner = true, MicrosoftUser = Clean(ownerMicrosoftUser) };
            if (ownerPassword.Length > 0) SetPassword(owner, ownerPassword);
            await UpdateAsync(x => { x.Accounts.Add(owner); x.Enabled = true; });
        }
        else await UpdateAsync(x => x.Enabled = true);
        return null;
    }

    /// <summary>Back to one person: everyone else's data stays in its folder for when accounts are turned on again.</summary>
    public Task DisableAsync() => UpdateAsync(x => x.Enabled = false);

    /// <param name="microsoftUser">The Microsoft account they sign in with: then a password is optional.</param>
    public async Task<(Account? account, string? problem)> AddAsync(string name, string password, string? microsoftUser = null)
    {
        if (Problem(name, password, Get().Accounts, microsoftUser: microsoftUser) is { } p) return (null, p);
        var a = new Account { Name = name.Trim(), MicrosoftUser = Clean(microsoftUser) };
        if (password.Length > 0) SetPassword(a, password);
        await UpdateAsync(x => x.Accounts.Add(a));
        return (a, null);
    }

    /// <summary>Links an account to a Microsoft sign-in address, or unlinks it (empty). A new address has to sign in
    /// once before it's tied to that Microsoft account.</summary>
    public async Task<string?> SetMicrosoftUserAsync(string id, string? address)
    {
        if (MicrosoftProblem(address, Get().Accounts, id) is { } p) return p;
        await UpdateAsync(x =>
        {
            if (x.Accounts.FirstOrDefault(a => a.Id == id) is not { } a) return;
            var clean = Clean(address);
            if (string.Equals(a.MicrosoftUser, clean, StringComparison.OrdinalIgnoreCase)) return;
            a.MicrosoftUser = clean;
            a.MicrosoftObjectId = null;
        });
        return null;
    }

    /// <summary>
    /// The account a Microsoft sign-in belongs to: the one that Microsoft account signed in to before, else the one
    /// linked to one of its addresses that no other Microsoft account has claimed yet. Null when there's none.
    /// </summary>
    public Account? FindMicrosoft(string objectId, IEnumerable<string> addresses)
    {
        var accounts = Get().Accounts;
        if (accounts.FirstOrDefault(a => a.MicrosoftUser is not null && a.MicrosoftObjectId == objectId) is { } bound) return bound;
        var list = addresses.ToList();
        return accounts.FirstOrDefault(a => a.MicrosoftUser is not null && a.MicrosoftObjectId is null
            && list.Any(x => x.Equals(a.MicrosoftUser, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Ties an account to the Microsoft account that just signed in with its address.</summary>
    public Task BindMicrosoftAsync(string id, string objectId) =>
        UpdateAsync(x => { if (x.Accounts.FirstOrDefault(a => a.Id == id) is { MicrosoftObjectId: null } a) a.MicrosoftObjectId = objectId; });

    public async Task<string?> ChangePasswordAsync(string id, string password)
    {
        if (password.Length < 8) return "Use a password of at least 8 characters.";
        await UpdateAsync(x => { if (x.Accounts.FirstOrDefault(a => a.Id == id) is { } a) SetPassword(a, password); });
        return null;
    }

    public async Task<string?> RenameAsync(string id, string name)
    {
        if (Problem(name, "longenough", Get().Accounts, id) is { } p) return p;
        await UpdateAsync(x => { if (x.Accounts.FirstOrDefault(a => a.Id == id) is { } a) a.Name = name.Trim(); });
        return null;
    }

    /// <summary>Lets someone use this computer, or stops them (applies straight away, also to work already running).</summary>
    public Task SetComputerAccessAsync(string id, bool allowed) =>
        UpdateAsync(x => { if (x.Accounts.FirstOrDefault(a => a.Id == id) is { IsOwner: false } a) a.ComputerAccess = allowed; });

    /// <summary>Whether this account may use this computer right now (false once it's removed).</summary>
    public bool MayUseComputer(string id) => Find(id) is { CanUseComputer: true };

    /// <summary>Removes an account (never the owner). Its data folder is left on disk.</summary>
    public Task RemoveAsync(string id) => UpdateAsync(x => x.Accounts.RemoveAll(a => a.Id == id && !a.IsOwner));

    private static void SetPassword(Account a, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        a.Salt = Convert.ToBase64String(salt);
        a.PasswordHash = Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32));
    }

    /// <summary>
    /// Single sign-on: the account linked to <paramref name="externalId"/> ("issuer|subject"). An unlinked account with the same
    /// name is linked on first sign-in; otherwise one is made when <paramref name="autoCreate"/> is on. While accounts are off,
    /// only <paramref name="ownerUser"/> may sign in, and doing so turns accounts on with them as the owner of the current data.
    /// Accounts made here get a random password nobody knows (an administrator can set one later).
    /// </summary>
    public async Task<(Account? account, string? problem)> SignInExternalAsync(string externalId, string userName, string? ownerUser, bool autoCreate)
    {
        var name = userName.Trim();
        if (name.Length == 0) return (null, "The identity provider didn't send a user name.");
        if (name.Length > 40) name = name[..40];
        var isOwnerUser = ownerUser is { Length: > 0 } && name.Equals(ownerUser.Trim(), StringComparison.OrdinalIgnoreCase);

        if (!Enabled)
        {
            if (!isOwnerUser) return (null, "Hearth isn't set up for single sign-on yet: its owner has to sign in first.");
            if (await EnableAsync(name, RandomPassword()) is { } p) return (null, p);
            await UpdateAsync(x => { if (x.Accounts.FirstOrDefault(a => a.IsOwner) is { } o) o.ExternalId ??= externalId; });
        }

        if (Get().Accounts.FirstOrDefault(a => a.ExternalId == externalId) is { } linked) return (linked, null);
        if (Get().Accounts.FirstOrDefault(a => a.ExternalId is null && a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } byName)
        {
            await UpdateAsync(x => { if (x.Accounts.FirstOrDefault(a => a.Id == byName.Id) is { } a) a.ExternalId = externalId; });
            return (Find(byName.Id), null);
        }

        if (!autoCreate) return (null, $"There's no Hearth account for {name}. Ask the owner to add one.");
        var unique = name;
        for (var n = 2; Get().Accounts.Any(a => a.Name.Equals(unique, StringComparison.OrdinalIgnoreCase)); n++) unique = $"{name[..Math.Min(name.Length, 36)]} {n}";
        var (created, problem) = await AddAsync(unique, RandomPassword());
        if (created is null) return (null, problem);
        await UpdateAsync(x => { if (x.Accounts.FirstOrDefault(a => a.Id == created.Id) is { } a) a.ExternalId = externalId; });
        return (Find(created.Id), null);
    }

    private static string RandomPassword() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>The account with this name and password, or null.</summary>
    public Account? Verify(string name, string password)
    {
        var a = Get().Accounts.FirstOrDefault(x => x.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        // Hash anyway when there's no such name, so the time taken doesn't reveal which names exist.
        var salt = a is not { Salt.Length: > 0 } ? new byte[16] : Convert.FromBase64String(a.Salt);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        // An account without a password (Microsoft sign-in only) never matches.
        return a is { PasswordHash.Length: > 0 } && CryptographicOperations.FixedTimeEquals(hash, Convert.FromBase64String(a.PasswordHash)) ? a : null;
    }

    /// <summary>Sign-in cookie: the account id and a signature that also covers the password, so changing it signs
    /// that person out everywhere.</summary>
    public string CookieFor(Account a) => $"{a.Id}.{Sign(a)}";

    public Account? FromCookie(string? cookie)
    {
        if (cookie is null || cookie.Split('.') is not [var id, var sig]) return null;
        var a = Find(id);
        return a is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign(a)), Encoding.UTF8.GetBytes(sig)) ? a : null;
    }

    private string Sign(Account a) =>
        Convert.ToHexString(HMACSHA256.HashData(Convert.FromBase64String(Get().CookieKey), Encoding.UTF8.GetBytes($"{a.Id}|{a.PasswordHash}")));
}
