using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Hearth.Core.Models;
using Hearth.Core.Services.Workflows;

namespace Hearth.Core.Services;

/// <summary>
/// A support report for IT (Settings → About and updates → Diagnostics): versions, the system, settings that change how
/// Hearth behaves, model servers and recent problems. It leaves out chats, notes, files, memories, passwords and keys,
/// and problem messages go through <see cref="Scrub"/>. The person sees the whole report before saving it.
/// </summary>
public sealed partial class Diagnostics(SettingsStore settingsStore, IAppPaths paths, ActivityLog activity, HealthMonitor health,
    SelfCheck selfCheck, BotStore bots, SkillStore skills, WorkflowStore workflows, ConversationStore conversations)
{
    /// <summary>The report as plain text. <paramref name="host"/> says how Hearth runs ("Windows app", "web server"…).</summary>
    public async Task<string> BuildAsync(string host)
    {
        var s = await settingsStore.GetAsync();
        var r = new StringBuilder();
        void Line(string label, object? value) => r.Append(label).Append(": ").AppendLine(Convert.ToString(value, CultureInfo.InvariantCulture));
        void Head(string title) => r.AppendLine().Append("## ").AppendLine(title);
        static string YesNo(bool b) => b ? "on" : "off";

        r.AppendLine("# Hearth diagnostics");
        Line("Made", DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture));
        r.AppendLine("Left out: chats, notes, files, memories, passwords and keys. Problem messages have email addresses, paths,");
        r.AppendLine("phone numbers, links and quoted names hidden.");

        Head("App");
        Line("Version", UpdateService.CurrentVersion);
        Line("Running as", host);
        Line(".NET", RuntimeInformation.FrameworkDescription);
        Line("System", $"{RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        Line("Processors", Environment.ProcessorCount);
        using (var me = Process.GetCurrentProcess())
        {
            Line("Memory in use", $"{me.WorkingSet64 / 1048576} MB");
            Line("Running since", me.StartTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        }
        Line("Time zone", TimeZoneInfo.Local.Id);
        Line("Language and region", CultureInfo.CurrentCulture.Name is { Length: > 0 } c ? c : "invariant");

        Head("Data folder");
        Line("Where", HidePersonalPath(paths.DataDirectory));
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(paths.DataDirectory));
            if (root is { Length: > 0 }) Line("Free space", $"{new DriveInfo(root).AvailableFreeSpace / 1073741824.0:0.0} GB");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        var (files, bytes) = Measure(paths.DataDirectory);
        Line("Size", $"{bytes / 1048576.0:0.0} MB in {files} files");
        var botList = await bots.ListAsync();
        Line("Chats", (await conversations.ListAsync()).Count);
        Line("Bots", botList.Count);
        Line("Routines", $"{botList.Sum(b => b.Routines.Count)} ({botList.Sum(b => b.Routines.Count(x => x.Enabled))} on)");
        Line("Workflows", (await workflows.ListAsync()).Count);
        Line("Skills", (await skills.ListAsync()).Count);
        Line("Tool servers (MCP)", s.McpServers.Count);

        Head("Model servers");
        for (var i = 0; i < s.Providers.Count; i++)
        {
            var p = s.Providers[i];
            var tags = new List<string>();
            if (p.Id == s.ActiveProvider.Id) tags.Add("default");
            if (s.FallbackProviderIds.Contains(p.Id)) tags.Add("backup");
            if (!string.IsNullOrEmpty(p.ApiKey) || p.ExtraApiKeys.Count > 0) tags.Add("has a key");
            r.AppendLine($"{i + 1}. {p.Kind} at {SafeUrl(p.BaseUrl)}, model {p.DefaultModel ?? "(not set)"}" +
                (tags.Count > 0 ? $" ({string.Join(", ", tags)})" : ""));
        }
        Line("Default server reachable", health.ModelServerUp switch { true => "yes", false => "no", null => "not checked yet" } +
            (health.LastCheck is { } at ? $" (checked {at:yyyy-MM-dd HH:mm})" : ""));
        if (health.LastError is { } error) Line("Last error", Scrub(error));
        Line("Context length", s.ContextLength);
        Line("Model routing", YesNo(s.ModelRouting.Enabled));

        Head("Settings that change behavior");
        Line("Tools on by default", YesNo(s.Tools.EnabledByDefault));
        Line("Ask after reading web pages or email", YesNo(s.Tools.GuardUntrustedContent));
        Line("Run tools without asking (all)", YesNo(s.Tools.AutoApproveAll));
        Line("Python", YesNo(s.Tools.PythonEnabled));
        Line("Code sandbox", YesNo(s.Tools.Sandbox.Enabled));
        Line("Tools turned off", s.Tools.DisabledTools.Count);
        Line("Always allowed", $"{s.AlwaysAllow.Values.Sum(v => v.Count)} tools for {s.AlwaysAllow.Count(kv => kv.Value.Count > 0)} bots");
        var areas = s.Permissions.Where(kv => kv.Value != PermissionLevel.Default).OrderBy(kv => kv.Key).ToList();
        Line("Permissions changed", areas.Count == 0 ? "none" : string.Join(", ", areas.Select(kv => $"{kv.Key} = {kv.Value}")));
        Line("Browser and desktop control", $"browser {YesNo(s.Computer.Enabled)}, desktop {YesNo(s.Computer.DesktopControl)}, commands {YesNo(s.Computer.AllowCommands)}");
        Line("Memory", $"{YesNo(s.MemoryEnabled)}, learns on its own {YesNo(s.MemoryAutoLearn)}");
        Line("Bots take initiative", YesNo(s.TakeInitiative));
        Line("API", YesNo(s.Api.Enabled));
        Line("Outgoing webhooks", s.Webhooks.Count);
        Line("Reach away from home (tunnel)", YesNo(s.RemoteAccess.CloudflareTunnel));
        Line("Phone notifications", s.Notifications.Enabled ? $"on, server {SafeUrl(s.Notifications.Server)}" : "off");
        Line("Quiet hours", s.Notifications.QuietHours ? $"{s.Notifications.QuietFrom}–{s.Notifications.QuietTo}" : "off");
        Line("Google", s.Google.GmailEnabled || s.Google.CalendarEnabled || s.Google.DocsEnabled || s.Google.ContactsEnabled ? "some parts on" : "Sheets only or off");
        Line("Marking banner", s.Marking.Effective() is { } m ? (m.SetByIt ? "on, set by IT" : "on") : "off");
        Line("Daily backup", s.Backup.Daily ? $"on, last {s.Backup.LastBackup?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "never"}" : "off");
        Line("Check for updates", YesNo(s.Updates.CheckAutomatically));
        Line("Theme", $"{s.Theme.Mode}, {s.Theme.Palette}; text {s.Reading.Size}%, {s.Reading.Font}, spacing {s.Reading.Spacing}");

        Head("Self-check");
        var last = (await selfCheck.HistoryAsync()).LastOrDefault();
        if (last is null) r.AppendLine("Not run yet.");
        else
        {
            Line("Last run", $"{last.At:yyyy-MM-dd HH:mm}: {last.Passed} of {last.Total} passed, {last.AverageSeconds:0.0} s per question, model {last.Model}");
            if (last.Failures.Count > 0) Line("Failed", string.Join(", ", last.Failures.Select(f => Scrub(f))));
        }

        Head("Problems in the last 7 days");
        var problems = (await activity.SinceAsync(DateTimeOffset.Now.AddDays(-7)))
            .Where(a => a.Kind == ActivityKind.Error || !a.Ok && a.Kind != ActivityKind.Approval)
            .OrderByDescending(a => a.Time).Take(40).ToList();
        if (problems.Count == 0) r.AppendLine("None.");
        foreach (var a in problems)
            r.AppendLine($"- {a.Time:yyyy-MM-dd HH:mm} {a.Kind}: {Scrub(a.Title, title: true)}" + (a.Detail is { Length: > 0 } d ? $" ({Scrub(d)})" : ""));
        return r.ToString();
    }

    /// <summary>A file name for the report, like hearth-diagnostics-2026-12-18-1545.txt.</summary>
    public static string FileName() => $"hearth-diagnostics-{DateTime.Now:yyyy-MM-dd-HHmm}.txt";

    /// <summary>
    /// Takes out what could be private in a problem message: quoted names, text after "name:" style labels, email
    /// addresses, links (keeping the host), file paths, phone numbers and anything that looks like a key. Kept short.
    /// </summary>
    /// <param name="title">An activity title: the part after a "Label: " start is dropped too (usually a name).</param>
    public static string Scrub(string text, bool title = false)
    {
        var t = text.ReplaceLineEndings(" ").Trim();
        t = Url().Replace(t, m => SafeUrl(m.Value, keepPath: false));
        t = Email().Replace(t, "[email]");
        t = Quoted().Replace(t, "\"…\"");
        t = WindowsPath().Replace(t, "[path]");
        t = UnixPath().Replace(t, "[path]");
        t = LongNumber().Replace(t, "[number]");
        t = KeyLike().Replace(t, "[hidden]");
        // "Meeting notes: Budget review" → "Meeting notes: …" (the part after a label is usually a name or title).
        if (title && LabelThenName().Match(t) is { Success: true } label) t = label.Groups[1].Value + ": …";
        return t.Length > 220 ? t[..220] + "…" : t;
    }

    /// <summary>scheme://host:port, and a short path when <paramref name="keepPath"/> (like /v1), without a user name,
    /// password, query or fragment.</summary>
    public static string SafeUrl(string url, bool keepPath = true)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https" or "ws" or "wss")) return "[link]";
        var path = keepPath && u.AbsolutePath.Length > 1 && u.AbsolutePath.Length <= 24 && !u.AbsolutePath.Contains('@') ? u.AbsolutePath : "";
        return $"{u.Scheme}://{u.Authority}{path}";
    }

    /// <summary>The data folder with the user's own folder written as ~ (so their account name isn't in the report).</summary>
    private static string HidePersonalPath(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { full = path; }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 0 && full.StartsWith(home, StringComparison.OrdinalIgnoreCase)
            && (full.Length == home.Length || full[home.Length] is '\\' or '/'))
            return "~" + full[home.Length..];
        // Someone else's folder (or an odd path): still leave the account name out.
        return UserFolder().Replace(full, "$1[user]");
    }

    private static (int files, long bytes) Measure(string dir)
    {
        int files = 0;
        long bytes = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                files++;
                bytes += f.Length;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return (files, bytes);
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")] private static partial Regex Email();
    [GeneratedRegex(@"\b(?:https?|wss?)://[^\s""'<>)]+")] private static partial Regex Url();
    [GeneratedRegex(@"""[^""]{1,200}""|“[^”]{1,200}”|‘[^’]{1,200}’")] private static partial Regex Quoted();
    [GeneratedRegex(@"\b[A-Za-z]:[\\/][^\s""'<>|]*")] private static partial Regex WindowsPath();
    [GeneratedRegex(@"(?<![\w:/.])(?:/(?:home|Users|root|mnt|var|tmp|data|srv|opt)\b|~)/[^\s""'<>]*")] private static partial Regex UnixPath();
    [GeneratedRegex(@"(?<![\w.:/])(?:\+?1[ \-.]?)?\(?\d{3}\)?[ \-.]\d{3}[ \-.]\d{4}\b|\b\d{9,}\b")] private static partial Regex LongNumber();
    [GeneratedRegex(@"\b(?=[A-Za-z0-9_\-]*\d)(?=[A-Za-z0-9_\-]*[A-Za-z])[A-Za-z0-9_\-]{24,}\b")] private static partial Regex KeyLike();
    [GeneratedRegex(@"^([A-Z][A-Za-z ]{2,40}): \S")] private static partial Regex LabelThenName();
    [GeneratedRegex(@"([\\/](?:Users|home)[\\/])[^\\/]+", RegexOptions.IgnoreCase)] private static partial Regex UserFolder();
}
