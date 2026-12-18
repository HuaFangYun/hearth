using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace Hearth.Core.Services;

/// <summary>Phone notifications through ntfy (ntfy.sh or your own server; the ntfy app subscribes to a secret topic).</summary>
public sealed class NotificationSettings
{
    public bool Enabled { get; set; }
    public string Server { get; set; } = "https://ntfy.sh";
    /// <summary>The secret topic name: anyone who knows it can read the notifications, so it's long and random.</summary>
    public string Topic { get; set; } = NewTopic();
    /// <summary>Access token for a protected self-hosted ntfy server (encrypted on disk).</summary>
    public string? Token { get; set; }
    /// <summary>Include message details (otherwise just a short title, so nothing private leaves Hearth).</summary>
    public bool IncludeDetails { get; set; }
    /// <summary>Where tapping a notification goes (your Hearth address as seen from the phone).</summary>
    public string? OpenUrl { get; set; }
    public bool Approvals { get; set; } = true;
    public bool Heartbeat { get; set; } = true;
    public bool Tasks { get; set; } = true;
    public bool Routines { get; set; }
    /// <summary>A bot came back to a chat with something new (follow_up).</summary>
    public bool FollowUps { get; set; } = true;
    public bool Problems { get; set; } = true;
    /// <summary>The weekly "what Hearth learned" (when that's on in Teach Hearth).</summary>
    public bool Recap { get; set; } = true;

    /// <summary>Quiet hours: no phone or desktop alerts from <see cref="QuietFrom"/> to <see cref="QuietTo"/> (24-hour
    /// "HH:mm"). They still go to the bell in the top bar.</summary>
    public bool QuietHours { get; set; }
    public string QuietFrom { get; set; } = "22:00";
    public string QuietTo { get; set; } = "07:00";
    /// <summary>During quiet hours, still alert when a bot or workflow needs your OK.</summary>
    public bool QuietAllowsApprovals { get; set; } = true;
    /// <summary>One roundup a day at <see cref="SummaryAt"/> instead of each alert. Approvals still come right away.</summary>
    public bool DailySummary { get; set; }
    public string SummaryAt { get; set; } = "18:00";

    public static string NewTopic() => "hearth-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
}

/// <summary>Something Hearth wants you to know: the same news phone notifications carry.</summary>
/// <param name="Kind">approvals, heartbeat, tasks, followups, routines, recap, problems, update or summary.</param>
/// <param name="ApprovalId">The approval it asks about, so the bell can answer it.</param>
/// <param name="Link">Where opening it goes when it isn't about a chat.</param>
public sealed record HearthAlert(string Kind, string Title, string Detail, string? ConversationId, string? ApprovalId = null,
    string? Link = null);

public sealed class PushNotifier(SettingsStore settingsStore, IHttpClientFactory http, ApprovalCenter approvals, HeartbeatRunner heartbeat,
    TaskRunner tasks, RoutineRunner routines, ActivityLog activity, BotStore bots, FollowUpRunner followUps, LearningRecap recap,
    ConversationStore? conversations = null, NotificationCenter? center = null)
{
    private bool _started;
    private DateTimeOffset _lastProblem;
    private Timer? _summaryTimer;
    private int _summarizing;

    /// <summary>
    /// Alerts going out now, whether or not phone notifications are on (the desktop app shows some by the clock).
    /// Quiet hours and the daily summary hold the rest back; every alert still goes to the bell
    /// (<see cref="NotificationCenter"/>).
    /// </summary>
    public event Action<HearthAlert>? Alerted;

    private async Task Alert(string kind, Func<NotificationSettings, bool> wanted, string title, string detail, string tag, string? conversationId,
        int priority = 3, string? approvalId = null)
    {
        // A temporary chat is never written to disk or sent anywhere: its alert says where to look, not what it says.
        if (conversationId is not null && conversations is not null)
            try { if ((await conversations.GetAsync(conversationId))?.Temporary == true) detail = "In a temporary chat. Open it to see more."; }
            catch { /* a chat that can't be read is treated like any other */ }
        var alert = new HearthAlert(kind, title, detail, conversationId, approvalId);
        try { if (center is not null) await center.AddAsync(alert); } catch { /* the bell is best effort */ }
        NotificationSettings s;
        try { s = (await settingsStore.GetAsync()).Notifications; } catch { return; }
        if (Held(s, kind, DateTime.Now)) return;
        try { Alerted?.Invoke(alert); } catch { /* a listener's problem */ }
        await SendIfAsync(wanted, title, detail, tag, conversationId, priority);
    }

    /// <summary>Whether an alert waits in the bell instead of going out now: quiet hours, or the daily summary.</summary>
    public static bool Held(NotificationSettings s, string kind, DateTime now)
    {
        var approval = kind == "approvals";
        if (s.QuietHours && InQuietHours(s, TimeOnly.FromDateTime(now)) && !(approval && s.QuietAllowsApprovals)) return true;
        return s.DailySummary && !approval;
    }

    public static bool InQuietHours(NotificationSettings s, TimeOnly now)
    {
        if (!TryTime(s.QuietFrom, out var from) || !TryTime(s.QuietTo, out var to) || from == to) return false;
        return from < to ? now >= from && now < to : now >= from || now < to;
    }

    public static bool TryTime(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text?.Trim(), ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>The latest summary time that has passed (today's, or yesterday's if today's is still ahead).</summary>
    public static DateTime LastSummaryTime(TimeOnly at, DateTime now)
    {
        var today = now.Date + at.ToTimeSpan();
        return now >= today ? today : today.AddDays(-1);
    }

    /// <summary>Counts by kind, for the daily summary ("2 routine results and 1 problem"). Titles stay out: it may go to a phone.</summary>
    public static string Describe(IEnumerable<HearthNotification> items)
    {
        var parts = items.GroupBy(n => n.Kind).OrderByDescending(g => g.Count()).Select(g => Count(g.Key, g.Count())).ToList();
        return parts.Count switch
        {
            0 => "Nothing new.",
            1 => parts[0] + ".",
            _ => string.Join(", ", parts[..^1]) + " and " + parts[^1] + ".",
        };
    }

    private static string Count(string kind, int n) => (kind, n == 1) switch
    {
        ("approvals", true) => "1 approval request", ("approvals", false) => $"{n} approval requests",
        ("heartbeat", true) => "1 check-in", ("heartbeat", false) => $"{n} check-ins",
        ("tasks", true) => "1 task update", ("tasks", false) => $"{n} task updates",
        ("followups", true) => "1 follow-up", ("followups", false) => $"{n} follow-ups",
        ("routines", true) => "1 routine result", ("routines", false) => $"{n} routine results",
        ("recap", _) => "the weekly recap",
        ("problems", true) => "1 problem", ("problems", false) => $"{n} problems",
        ("update", _) => "a Hearth update",
        (_, true) => "1 other notification", (_, false) => $"{n} other notifications",
    };

    /// <summary>Once a minute: sends the daily summary when it's due and quiet hours allow.</summary>
    private async Task SummaryTickAsync()
    {
        if (center is null || Interlocked.Exchange(ref _summarizing, 1) == 1) return;
        try
        {
            var s = (await settingsStore.GetAsync()).Notifications;
            var now = DateTime.Now;
            if (!s.DailySummary || !TryTime(s.SummaryAt, out var at)) return;
            if (s.QuietHours && InQuietHours(s, TimeOnly.FromDateTime(now))) return;
            var due = LastSummaryTime(at, now);
            var sent = await center.SummarySentAsync();
            if (sent is null)
            {
                // Just turned on: start counting from now rather than summing up the whole history.
                await center.SetSummarySentAsync(DateTimeOffset.Now);
                return;
            }
            if (sent.Value.LocalDateTime >= due) return;
            var items = await center.SinceAsync(sent.Value);
            await center.SetSummarySentAsync(DateTimeOffset.Now);
            if (items.Count == 0) return;
            var text = Describe(items) + " Open Hearth to see them.";
            try { Alerted?.Invoke(new HearthAlert("summary", "Today in Hearth", text, null)); } catch { /* a listener's problem */ }
            await SendIfAsync(n => true, "Today in Hearth", text, "newspaper", null);
        }
        catch { /* try again next minute */ }
        finally { Interlocked.Exchange(ref _summarizing, 0); }
    }

    public void EnsureStarted()
    {
        if (_started) return;
        _started = true;
        _summaryTimer = new Timer(_ => _ = SummaryTickAsync(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        approvals.Requested += p => _ = OnApprovalAsync(p);
        heartbeat.Alert += (conv, text) => _ = Alert("heartbeat", s => s.Heartbeat, "Hearth checked in", text, "heartbeat", conv, priority: 4);
        tasks.Milestone += (task, text) => _ = Alert("tasks", s => s.Tasks, $"Task: {task.Title}", text, "dart", task.ConversationId);
        followUps.Posted += (conv, text) => _ = Alert("followups", s => s.FollowUps, "A bot followed up", text, "alarm_clock", conv);
        routines.RoutineFinished += conv => _ = Alert("routines", s => s.Routines, "Routine finished", "A routine has new results.", "alarm_clock", conv);
        recap.Ready += (text, items) => _ = Alert("recap", s => s.Recap, "What Hearth learned this week", text, "brain", null);
        activity.Added += a =>
        {
            if (a.Ok || a.Kind is not (ActivityKind.Error) || DateTimeOffset.Now - _lastProblem < TimeSpan.FromMinutes(10)) return;
            _lastProblem = DateTimeOffset.Now; // at most one problem notification every 10 minutes
            _ = Alert("problems", s => s.Problems, "Hearth has a problem", a.Title, "warning", a.ConversationId);
        };
    }

    private async Task OnApprovalAsync(PendingApproval p)
    {
        if (p.ToolName == Workflows.WorkflowRunner.ApprovalTool && Workflows.WorkflowRunner.ReadApproval(p.ArgumentsJson) is { } ask)
        {
            await Alert("approvals", s => s.Approvals, $"Workflow \"{ask.Workflow}\" asks you",
                ask.Question.Length > 300 ? ask.Question[..300] + "…" : ask.Question, "lock", p.ConversationId, priority: 4, approvalId: p.Id);
            return;
        }
        var bot = p.BotId is null ? null : await bots.GetAsync(p.BotId);
        await Alert("approvals", s => s.Approvals, $"{bot?.Name ?? "Hearth"} needs your OK",
            $"Wants to run {p.ToolName.Replace('_', ' ')}{(p.Reason is null ? "" : " — " + p.Reason)}", "lock", p.ConversationId, priority: 4,
            approvalId: p.Id);
    }

    private async Task SendIfAsync(Func<NotificationSettings, bool> wanted, string title, string detail, string tag, string? conversationId,
        int priority = 3)
    {
        try
        {
            var settings = await settingsStore.GetAsync();
            var s = settings.Notifications;
            if (!s.Enabled || !wanted(s)) return;
            // A chat with Outlook content or a picture of the screen: nothing from it leaves Hearth, details or task titles.
            if (conversationId is not null && conversations is not null
                && Mail.OutlookPrivacy.KeepsLocal(settings, await conversations.GetAsync(conversationId)))
            {
                if (title.StartsWith("Task: ")) title = "Task update";
                await SendAsync(s, title, "Open Hearth to see more.", tag, conversationId, priority);
                return;
            }
            await SendAsync(s, title, s.IncludeDetails ? detail : "Open Hearth to see more.", tag, conversationId, priority);
        }
        catch { /* notifications are best effort */ }
    }

    /// <summary>Sends one notification. Returns null on success, otherwise the problem.</summary>
    public async Task<string?> SendAsync(NotificationSettings s, string title, string message, string tag = "bell", string? conversationId = null,
        int priority = 3)
    {
        if (string.IsNullOrWhiteSpace(s.Topic)) return "Set a topic first.";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{s.Server.TrimEnd('/')}/{Uri.EscapeDataString(s.Topic)}")
        {
            Content = new StringContent(message.Length > 3500 ? message[..3500] + "…" : message, Encoding.UTF8),
        };
        // Header values must be ASCII; ntfy decodes RFC 2047 encoded titles.
        req.Headers.TryAddWithoutValidation("Title", "=?UTF-8?B?" + Convert.ToBase64String(Encoding.UTF8.GetBytes(title)) + "?=");
        req.Headers.TryAddWithoutValidation("Tags", tag);
        req.Headers.TryAddWithoutValidation("Priority", priority.ToString());
        if (!string.IsNullOrWhiteSpace(s.OpenUrl))
            req.Headers.TryAddWithoutValidation("Click", conversationId is null ? s.OpenUrl.TrimEnd('/') : $"{s.OpenUrl.TrimEnd('/')}/c/{conversationId}");
        if (!string.IsNullOrWhiteSpace(s.Token)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.Token);
        try
        {
            using var res = await http.CreateClient(Llm.LlmClientFactory.HttpClientName).SendAsync(req);
            return res.IsSuccessStatusCode ? null : $"The ntfy server answered {(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}";
        }
        catch (Exception ex) { return "Couldn't reach the ntfy server: " + ex.Message; }
    }
}
