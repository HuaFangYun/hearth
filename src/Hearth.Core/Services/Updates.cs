using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Hearth.Core.Services;

/// <summary>Settings → About: looking for new versions of the desktop app.</summary>
public sealed class UpdateSettings
{
    /// <summary>Look once a day (a request to GitHub, or to <see cref="Source"/>).</summary>
    public bool CheckAutomatically { get; set; } = true;

    /// <summary>
    /// Where to look: empty for Hearth's GitHub releases. Companies can point this at their own copy: a URL that answers
    /// like GitHub's "latest release" API (tag_name, name, body, html_url, assets with name, browser_download_url, size).
    /// </summary>
    public string? Source { get; set; }

    public DateTimeOffset? LastChecked { get; set; }
}

public sealed record ReleaseAsset(string Name, string Url, long Size);

public sealed record ReleaseInfo(string Version, string Title, string Notes, string? PageUrl, DateTimeOffset? Published, IReadOnlyList<ReleaseAsset> Assets);

/// <summary>How the last update went, written by the copy of Hearth that installed it.</summary>
public sealed record UpdateResult(bool Ok, string Version, string Message, DateTimeOffset When);

/// <summary>
/// Finds new versions of Hearth and, in the Windows desktop app downloaded from the releases page, installs them: it
/// downloads the new version, checks it against the release's SHA256SUMS.txt, unpacks it in the data folder, then quits
/// and lets the new copy put itself in place (<c>Hearth.exe --apply-update</c>) and start. The version before is kept
/// in the data folder, so a failed update puts it back.
/// </summary>
public sealed class UpdateService(SettingsStore settingsStore, IHttpClientFactory http, IAppPaths paths, NotificationCenter? center = null)
{
    public const string GitHubSource = "https://api.github.com/repos/finepointcgi/hearth/releases/latest";
    private const string ResultFile = "result.json";

    private readonly SemaphoreSlim _busy = new(1, 1);
    private bool _started;

    public event Action? Changed;

    /// <summary>This copy's version (from the release tag; from Directory.Build.props when built from source).</summary>
    public static string CurrentVersion { get; } = ReadVersion();

    /// <summary>Built by the release workflow (rather than from source), so it can replace itself with a newer release.</summary>
    public static bool IsRelease { get; } = Assembly.GetEntryAssembly()?.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Any(a => a.Key == "HearthRelease" && a.Value == "true") == true;

    /// <summary>How the last update went, when Hearth has just been updated (shown once).</summary>
    public UpdateResult? LastResult { get; private set; }
    public bool ResultShown { get; set; }

    public ReleaseInfo? Latest { get; private set; }
    public string? Problem { get; private set; }
    public bool Checking { get; private set; }
    /// <summary>What's happening while an update is downloaded and prepared.</summary>
    public string? Progress { get; private set; }

    /// <summary>A newer release than this copy, when this copy is a release build.</summary>
    public bool UpdateReady => IsRelease && Latest is not null && Compare(Latest.Version, CurrentVersion) > 0;

    /// <summary>Why this copy can't install updates itself (null: it can).</summary>
    public string? CantInstall => !IsRelease
        ? "This copy of Hearth was built from source. Update it with git pull, then build it again."
        : !OperatingSystem.IsWindows()
        ? "Hearth installs updates itself on Windows. Download the new version from the release page."
        : !CanWrite(AppContext.BaseDirectory)
        ? $"Hearth can't change its own folder ({AppContext.BaseDirectory.TrimEnd('\\')}). Download the new version from the release page."
        : null;

    private string Folder => Path.Combine(paths.DataDirectory, "updates");

    /// <summary>Looks for updates now and then: a while after starting, then about once a day.</summary>
    public void EnsureStarted()
    {
        if (_started) return;
        _started = true;
        LastResult = TakeResult();
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromMinutes(2));
            using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
            do
            {
                try
                {
                    var s = (await settingsStore.GetAsync()).Updates;
                    if (s.CheckAutomatically && (s.LastChecked is null || DateTimeOffset.Now - s.LastChecked > TimeSpan.FromHours(20)))
                        await CheckAsync();
                }
                catch { /* try again in an hour */ }
            } while (await timer.WaitForNextTickAsync());
        });
    }

    /// <summary>Asks the update source for the latest release.</summary>
    public async Task CheckAsync(CancellationToken ct = default)
    {
        if (!await _busy.WaitAsync(0, ct)) return;
        Checking = true;
        Problem = null;
        Changed?.Invoke();
        try
        {
            var settings = await settingsStore.GetAsync();
            var source = string.IsNullOrWhiteSpace(settings.Updates.Source) ? GitHubSource : settings.Updates.Source.Trim();
            using var req = new HttpRequestMessage(HttpMethod.Get, Checked(source));
            req.Headers.TryAddWithoutValidation("User-Agent", "Hearth-updater");
            req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            using var res = await Client().SendAsync(req, ct);
            if (!res.IsSuccessStatusCode)
                throw new InvalidOperationException(res.StatusCode == System.Net.HttpStatusCode.NotFound
                    ? "No release has been published there yet." : $"The update source answered {(int)res.StatusCode}.");
            Latest = Parse(JsonNode.Parse(await res.Content.ReadAsStringAsync(ct)) as JsonObject
                ?? throw new InvalidOperationException("The update source didn't send a release."));
            settings = await settingsStore.GetAsync();
            settings.Updates.LastChecked = DateTimeOffset.Now;
            await settingsStore.SaveAsync(settings);
            if (UpdateReady && center is not null)
                await center.AddOnceAsync(new HearthAlert("update", $"Hearth {Latest.Version} is ready",
                    "See what's new and install it in Settings → About and updates.", null, Link: "settings?tab=about"));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Problem = ex is HttpRequestException or TaskCanceledException ? "Couldn't reach the update source: " + ex.Message : ex.Message;
        }
        finally
        {
            Checking = false;
            _busy.Release();
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Downloads the latest release for this computer, checks and unpacks it, and starts the copy that puts it in place
    /// once this one has quit. The caller then quits Hearth. Returns the problem, or null.
    /// </summary>
    public async Task<string?> PrepareInstallAsync(CancellationToken ct = default)
    {
        if (CantInstall is { } why) return why;
        if (!UpdateReady || Latest is not { } release) return "There's no newer version to install.";
        if (!await _busy.WaitAsync(0, ct)) return "Hearth is already working on an update.";
        try
        {
            var rid = RuntimeInformation.RuntimeIdentifier;
            var package = release.Assets.FirstOrDefault(a => a.Name.Equals($"Hearth-{release.Version}-{rid}.zip", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"This release has no download for this computer ({rid}).");
            var sums = release.Assets.FirstOrDefault(a => a.Name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("This release has no SHA256SUMS.txt, so the download can't be checked.");

            Say("Getting the checksums…");
            var expected = ParseSums(await Client().GetStringAsync(Checked(sums.Url), ct))
                .GetValueOrDefault(package.Name) ?? throw new InvalidOperationException($"SHA256SUMS.txt doesn't list {package.Name}.");

            Directory.CreateDirectory(Folder);
            var zip = Path.Combine(Folder, package.Name);
            await DownloadAsync(package, zip, ct);

            Say("Checking the download…");
            string actual;
            await using (var file = File.OpenRead(zip)) actual = Convert.ToHexString(await SHA256.HashDataAsync(file, ct));
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(zip);
                throw new InvalidOperationException("The download doesn't match the release's checksum, so it wasn't installed. Try again later.");
            }

            Say("Unpacking…");
            var staging = Path.Combine(Folder, release.Version);
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            ZipFile.ExtractToDirectory(zip, staging); // refuses entries that would land outside the folder
            var app = Path.Combine(staging, "Hearth");
            var exe = Path.Combine(app, "Hearth.exe");
            if (!File.Exists(exe)) throw new InvalidOperationException("The download doesn't contain Hearth.exe.");
            File.Delete(zip);

            Say("Restarting…");
            File.Delete(Path.Combine(Folder, ResultFile));
            var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = app };
            foreach (var arg in new[] { "--apply-update", "--to", AppContext.BaseDirectory.TrimEnd('\\', '/'), "--wait-for",
                         Environment.ProcessId.ToString(), "--version", release.Version, "--updates", Folder })
                psi.ArgumentList.Add(arg);
            System.Diagnostics.Process.Start(psi);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Progress = null;
            return ex is HttpRequestException ? "Couldn't download the update: " + ex.Message : ex.Message;
        }
        finally
        {
            _busy.Release();
            Changed?.Invoke();
        }
    }

    /// <summary>How the last update went, once, after Hearth starts again. Cleans up what it no longer needs.</summary>
    public UpdateResult? TakeResult()
    {
        var file = Path.Combine(Folder, ResultFile);
        try
        {
            if (!File.Exists(file)) return null;
            var result = JsonSerializer.Deserialize<UpdateResult>(File.ReadAllText(file));
            File.Delete(file);
            foreach (var dir in Directory.Exists(Folder) ? Directory.GetDirectories(Folder) : [])
                if (Path.GetFileName(dir) != "previous") try { Directory.Delete(dir, true); } catch { }
            return result;
        }
        catch { return null; }
    }

    /// <summary>Records how an update went (called by the copy that installed it).</summary>
    public static void WriteResult(string updatesFolder, UpdateResult result)
    {
        try { File.WriteAllText(Path.Combine(updatesFolder, ResultFile), JsonSerializer.Serialize(result)); } catch { }
    }

    private async Task DownloadAsync(ReleaseAsset asset, string path, CancellationToken ct)
    {
        using var res = await Client().GetAsync(Checked(asset.Url), HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        var total = res.Content.Headers.ContentLength ?? asset.Size;
        await using var from = await res.Content.ReadAsStreamAsync(ct);
        await using var to = File.Create(path);
        var buffer = new byte[81920];
        long done = 0, shown = -1;
        int n;
        while ((n = await from.ReadAsync(buffer, ct)) > 0)
        {
            await to.WriteAsync(buffer.AsMemory(0, n), ct);
            done += n;
            var mb = done / 5_000_000;
            if (mb == shown) continue;
            shown = mb;
            Say(total > 0 ? $"Downloading… {done / 1_000_000} of {total / 1_000_000} MB" : $"Downloading… {done / 1_000_000} MB");
        }
    }

    private void Say(string what)
    {
        Progress = what;
        Changed?.Invoke();
    }

    private HttpClient Client() => http.CreateClient(Llm.LlmClientFactory.HttpClientName);

    /// <summary>Only https (or plain http on this computer, for testing a source of your own).</summary>
    private static Uri Checked(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)))
            throw new InvalidOperationException($"Updates need an https address: {url}");
        return uri;
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, $".hearth-write-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    internal static ReleaseInfo Parse(JsonObject o)
    {
        var tag = o["tag_name"]?.GetValue<string>() ?? throw new InvalidOperationException("The release has no version.");
        var assets = (o["assets"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(a => new ReleaseAsset(a["name"]?.GetValue<string>() ?? "", a["browser_download_url"]?.GetValue<string>() ?? "", a["size"]?.GetValue<long>() ?? 0))
            .Where(a => a.Name.Length > 0 && a.Url.Length > 0).ToList();
        DateTimeOffset? published = DateTimeOffset.TryParse(o["published_at"]?.GetValue<string>(), out var p) ? p : null;
        return new ReleaseInfo(tag.TrimStart('v', 'V'), o["name"]?.GetValue<string>() ?? tag, o["body"]?.GetValue<string>() ?? "",
            o["html_url"]?.GetValue<string>(), published, assets);
    }

    /// <summary>"hash  file" lines, as sha256sum writes them.</summary>
    internal static Dictionary<string, string> ParseSums(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split((char[])[' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length == 2 && p[0].Length == 64)
            .GroupBy(p => p[1].TrimStart('*').Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First()[0], StringComparer.OrdinalIgnoreCase);

    /// <summary>Compares versions like 1.2.3 (a pre-release such as 1.2.3-beta comes before 1.2.3).</summary>
    public static int Compare(string a, string b)
    {
        static (Version v, bool pre) P(string s)
        {
            s = s.Trim().TrimStart('v', 'V');
            var i = s.IndexOfAny(['-', '+']);
            var pre = i >= 0 && s[i] == '-';
            if (i >= 0) s = s[..i];
            var parts = s.Split('.').Select(x => int.TryParse(x, out var n) ? n : 0).Concat([0, 0, 0]).Take(4).ToArray();
            return (new Version(parts[0], parts[1], parts[2], parts[3]), pre);
        }
        var (va, pa) = P(a);
        var (vb, pb) = P(b);
        var c = va.CompareTo(vb);
        return c != 0 ? c : pa == pb ? 0 : pa ? -1 : 1;
    }

    private static string ReadVersion()
    {
        var v = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        return v.Split('+')[0];
    }
}
