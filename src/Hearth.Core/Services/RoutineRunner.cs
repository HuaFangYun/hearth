using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Hearth.Core.Llm;
using Hearth.Core.Models;
using Hearth.Core.Services.Workflows;
using Microsoft.Extensions.DependencyInjection;

namespace Hearth.Core.Services;

/// <summary>
/// Runs bots' routines: on a clock schedule, or when an event arrives — a webhook, a file in a watched folder,
/// a new feed item, or a changed web page. Works while the app is open (desktop/mobile) or the server is up (web).
/// Results land in the bot's own chat, marked unread. Workflows use the same triggers: theirs run here as routines of a
/// stand-in bot (<see cref="WorkflowBotPrefix"/>), and firing one starts the workflow instead.
/// </summary>
public sealed class RoutineRunner(
    BotStore bots,
    ConversationStore conversations,
    ChatService chat,
    SettingsStore settingsStore,
    ILlmClientFactory factory,
    TriggerStateStore triggerState,
    IHttpClientFactory http,
    PlatformInfo platform,
    Google.SheetsClient sheets,
    ActivityLog activity,
    ModelPicker models,
    Google.WorkspaceClient workspace,
    LearningRecap recap,
    WorkflowStore workflows,
    IServiceProvider services,
    Mail.OutlookMailIndex? outlookMail = null) : IDisposable
{
    /// <summary>Starts the id of the stand-in bot a workflow's trigger runs under.</summary>
    public const string WorkflowBotPrefix = "workflow:";
    private const int MaxPayloadChars = 20000;
    private Timer? _timer;
    private int _busy;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();
    private readonly Dictionary<string, (string fingerprint, FileSystemWatcher watcher)> _watchers = [];
    private readonly ConcurrentDictionary<string, DateTime> _recentFiles = new();
    /// <summary>Routines whose scheduled or polled run is going on the side (it may wait for the user's OK).</summary>
    private readonly ConcurrentDictionary<string, byte> _waiting = new();

    /// <summary>The whole reply of a routine that has nothing new to report (with "Stay quiet when nothing's new").</summary>
    public const string NothingNewToken = "NOTHING_NEW";
    /// <summary>What a quiet run returns, for the bot editor's Test run.</summary>
    public const string NothingNewResult = "Nothing new, so nothing was posted.";

    /// <summary>A routine finished with something to show (the chat it's in). Quiet runs don't raise it.</summary>
    public event Action<string>? RoutineFinished;

    public void EnsureStarted()
    {
        if (_timer is not null) return;
        _timer = new Timer(_ => _ = TickAsync(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30));
        bots.Changed += () => _ = SyncWatchersAsync();
        workflows.Changed += () => _ = SyncWatchersAsync();
        _ = SyncWatchersAsync();
    }

    private async Task TickAsync()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var now = DateTimeOffset.Now;
            foreach (var (bot, r) in await AllTriggersAsync())
            {
                if (_waiting.ContainsKey(r.Id)) continue; // still waiting for the user's OK from an earlier run
                if (r.ApprovalWait is not null)
                {
                    // A run that may wait hours for an answer goes on the side, so other routines keep their times.
                    var due = r.IsDue(now);
                    if (!due && !(r.Polls && r.IsPollDue(now, (await triggerState.GetAsync(r.Id)).LastPolled))) continue;
                    if (!_waiting.TryAdd(r.Id, 0)) continue;
                    var (b, routine) = (bot, r);
                    _ = Task.Run(async () =>
                    {
                        try { if (due) await RunAsync(b, routine, null, CancellationToken.None); else await PollAsync(b, routine); }
                        catch { /* errors are written into the chat or trigger state */ }
                        finally { _waiting.TryRemove(routine.Id, out _); }
                    });
                    continue;
                }
                if (r.IsDue(now)) await RunAsync(bot, r, null, CancellationToken.None);
                else if (r.Polls)
                {
                    var state = await triggerState.GetAsync(r.Id);
                    if (r.IsPollDue(now, state.LastPolled)) await PollAsync(bot, r, state);
                }
            }
        }
        catch { /* never crash the timer; errors are written into the chat or trigger state */ }
        finally { Interlocked.Exchange(ref _busy, 0); }
    }

    /// <summary>
    /// Runs a routine now. <paramref name="eventPayload"/> describes the triggering event, if any; <paramref name="outlook"/>
    /// says it came from Outlook on this PC, so the chat is kept to local models.
    /// </summary>
    public async Task<string> RunAsync(Bot bot, Routine routine, string? eventPayload, CancellationToken ct, bool outlook = false)
    {
        if (bot.Id.StartsWith(WorkflowBotPrefix)) return await StartWorkflowAsync(bot, routine, eventPayload, outlook);
        // One run per routine at a time; events that arrive meanwhile wait their turn instead of being dropped.
        var gate = _gates.GetOrAdd(routine.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var lastRun = routine.LastRun;
            await bots.MarkRoutineRunAsync(bot.Id, routine.Id, DateTimeOffset.Now);
            var model = await PickModelAsync(bot);
            var conv = await conversations.GetOrCreateDirectAsync(bot);
            if (model is null)
            {
                conv.Messages.Add(new ChatMessage { Role = ChatRole.Assistant, BotId = bot.Id,
                    Notice = $"Routine \"{routine.Name}\" skipped: no model available. Set a model on this bot." });
                await conversations.SaveAsync(conv);
                return "No model available.";
            }
            var prompt = new ChatMessage
            {
                Role = ChatRole.User,
                Content = await recap.ExpandAsync(routine.Prompt, lastRun),
                RoutineName = routine.Name,
                EventPayload = eventPayload is null ? null : Truncate(eventPayload, MaxPayloadChars),
            };
            var wasUnread = conv.Unread;
            conv.Messages.Add(prompt);
            conv.Unread = true;
            if (outlook) conv.HasOutlookContent = true;
            var reply = await chat.RunAgentAsync(conv, bot, new SendOptions(model, false, false, true),
                () => Task.CompletedTask, ct, autoTitle: false, unattended: true,
                untrustedInput: eventPayload is null ? null : $"the event that triggered \"{routine.Name}\"",
                extraInstruction: Instruction(routine, quiet: routine.QuietWhenNothingNew), approvalWait: routine.ApprovalWait);

            if (routine.QuietWhenNothingNew && reply is { Error: null } && IsNothingNew(reply.Content))
            {
                // Nothing to say: take the exchange back out, so the chat only holds real results.
                var from = conv.Messages.IndexOf(prompt);
                var to = conv.Messages.IndexOf(reply);
                if (from >= 0 && to >= from) conv.Messages.RemoveRange(from, to - from + 1);
                conv.Unread = wasUnread;
                await conversations.SaveAsync(conv); // refreshes the chat list, so no unread mark lingers from the run
                return NothingNewResult;
            }
            conv.Unread = true;
            await conversations.SaveAsync(conv);
            await activity.AddAsync(new Activity(DateTimeOffset.Now, ActivityKind.Routine,
                $"{bot.Name}: {routine.Name}", reply?.Error ?? Clip(reply?.Content ?? "", 280), bot.Id, conv.Id, reply?.Error is null));
            if (reply is null || reply.Error is not null)
            {
                RoutineFinished?.Invoke(conv.Id);
                return reply?.Error ?? "Done.";
            }
            // With a next bot, its answer is the one you hear about; this result stays in this bot's chat.
            if (await HandOffAsync(bot, routine, conv, reply, ct) is { } handedOn) return handedOn;
            RoutineFinished?.Invoke(conv.Id);
            return "Done.";
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Every trigger to watch: each bot's routines, and each workflow's (under a stand-in bot).</summary>
    private async Task<List<(Bot bot, Routine routine)>> AllTriggersAsync()
    {
        var all = new List<(Bot, Routine)>();
        foreach (var b in await bots.ListAsync())
            foreach (var r in b.Routines) all.Add((b, r));
        foreach (var w in await workflows.ListAsync())
            if (w.Trigger is { } t) all.Add((StandIn(w), t));
        return all;
    }

    /// <summary>A trigger by its id (webhooks, folder events): a bot's routine or a workflow's.</summary>
    private async Task<(Bot bot, Routine routine)?> FindTriggerAsync(string routineId)
    {
        if (await bots.FindRoutineAsync(routineId) is { } found) return found;
        return await workflows.FindByTriggerAsync(routineId) is { Trigger: { } t } w ? (StandIn(w), t) : null;
    }

    /// <summary>The bot a workflow's trigger runs under: it only carries the name for messages.</summary>
    public static Bot StandIn(Workflow w) => new() { Id = WorkflowBotPrefix + w.Id, Name = $"Workflow \"{w.Name}\"", Emoji = "⚡" };

    /// <summary>A workflow's trigger fired: start a run (in the background) with what happened.</summary>
    private async Task<string> StartWorkflowAsync(Bot standIn, Routine trigger, string? eventPayload, bool outlook)
    {
        var workflow = await workflows.GetAsync(standIn.Id[WorkflowBotPrefix.Length..]);
        if (workflow is null) return "That workflow no longer exists.";
        var runner = services.GetRequiredService<WorkflowRunner>();
        await workflows.MarkTriggeredAsync(workflow.Id, DateTimeOffset.Now);
        try
        {
            await runner.StartAsync(workflow, WorkflowRunner.TriggerLabel(trigger.Trigger), eventPayload, outlook);
            return "Started. See its run under Workflows.";
        }
        catch (InvalidOperationException ex)
        {
            await activity.AddAsync(new Activity(DateTimeOffset.Now, ActivityKind.Error, $"Workflow \"{workflow.Name}\" couldn't start",
                ex.Message, standIn.Id, null, false));
            return ex.Message;
        }
    }

    /// <summary>What a routine's run is told on top of its prompt: when to stay quiet, and that steps can wait for an OK.</summary>
    private static string? Instruction(Routine routine, bool quiet)
    {
        var parts = new List<string>();
        if (quiet)
            parts.Add($"If there's nothing new or worth telling the user this time, your whole reply must be exactly {NothingNewToken}: " +
                "nothing is posted then. Otherwise report as usual.");
        if (routine.ApprovalWait is { } wait)
            parts.Add($"Steps that need the user's OK will ask them and wait up to {wait.TotalHours:0} hour(s) for an answer.");
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    /// <summary>Models sometimes decorate the marker; anything short that contains it counts as "nothing new".</summary>
    public static bool IsNothingNew(string text)
    {
        var t = Llm.TextToolCalls.WithoutMarkup(text).Trim().Trim('*', '`', '.', ' ', '"');
        return t.Equals(NothingNewToken, StringComparison.OrdinalIgnoreCase)
            || (t.Contains(NothingNewToken, StringComparison.OrdinalIgnoreCase) && t.Length < NothingNewToken.Length + 40);
    }

    /// <summary>
    /// Passes a routine's result to its next bot, which carries on in its own chat and is the one you hear about. Returns
    /// what happened for the bot editor, or null when the routine has no next bot. One step only: the next bot's answer
    /// isn't handed on again, so routines can't loop.
    /// </summary>
    private async Task<string?> HandOffAsync(Bot bot, Routine routine, Conversation source, ChatMessage reply, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(routine.HandOffBotId) || routine.HandOffBotId == bot.Id) return null;
        var result = Llm.TextToolCalls.WithoutMarkup(reply.Content).Trim();
        var target = await bots.GetAsync(routine.HandOffBotId);
        var settings = await settingsStore.GetAsync();
        var problem = target is null ? "the bot it hands to no longer exists"
            : result.Length == 0 ? "there was no result to pass on"
            : source.HasOutlookContent && !Mail.OutlookPrivacy.Allows(settings, settings.ProviderFor(target))
                ? $"this chat has Outlook content, which stays on local models, and {target.Name} runs on {settings.ProviderFor(target).Name}"
                : null;
        var model = problem is null ? await PickModelAsync(target!) : null;
        if (problem is null && model is null) problem = $"{target!.Name} has no model available";
        if (problem is not null)
        {
            // On the result itself, so chat apps still get the result as the last reply.
            reply.Notice = $"Not handed on: {problem}.";
            await conversations.SaveAsync(source);
            await activity.AddAsync(new Activity(DateTimeOffset.Now, ActivityKind.Error,
                $"{bot.Name}: \"{routine.Name}\" wasn't handed on", problem, bot.Id, source.Id, false));
            RoutineFinished?.Invoke(source.Id);
            return $"Done, but not handed on: {problem}.";
        }

        var conv = await conversations.GetOrCreateDirectAsync(target!);
        conv.Messages.Add(new ChatMessage
        {
            Role = ChatRole.User, FromBotId = bot.Id, RoutineName = routine.Name,
            Content = string.IsNullOrWhiteSpace(routine.HandOffPrompt)
                ? $"Here's the result of my routine \"{routine.Name}\". Take it from here."
                : routine.HandOffPrompt.Trim(),
            EventPayload = Truncate(result, MaxPayloadChars),
        });
        conv.Unread = true;
        if (source.HasOutlookContent) conv.HasOutlookContent = true;
        await activity.AddAsync(new Activity(DateTimeOffset.Now, ActivityKind.Message, $"{bot.Name} → {target!.Name}",
            $"Handed on \"{routine.Name}\"", target.Id, conv.Id));
        // What the first bot wrote may carry text from the web or an email, so actions that change things need an OK.
        var next = await chat.RunAgentAsync(conv, target, new SendOptions(model!, false, false, true),
            () => Task.CompletedTask, ct, autoTitle: false, unattended: true,
            untrustedInput: $"what {bot.Name} passed on from \"{routine.Name}\"",
            extraInstruction: Instruction(routine, quiet: false), approvalWait: routine.ApprovalWait);
        conv.Unread = true;
        await conversations.SaveAsync(conv);
        RoutineFinished?.Invoke(conv.Id);
        await activity.AddAsync(new Activity(DateTimeOffset.Now, ActivityKind.Routine, $"{target.Name}: {routine.Name} (from {bot.Name})",
            next?.Error ?? Clip(next?.Content ?? "", 280), target.Id, conv.Id, next?.Error is null));
        return next?.Error is { } error ? $"Done, but {target.Name} couldn't finish: {error}" : $"Done. Passed to {target.Name}.";
    }

    // ------------------------------------------------------------------ webhooks

    public enum WebhookResult { Accepted, NotFound, Forbidden, Disabled }

    /// <summary>Called by the host's HTTP endpoint. Returns immediately; the routine runs in the background.</summary>
    public async Task<WebhookResult> HandleWebhookAsync(string routineId, string? token, string body, string? contentType, string? source)
    {
        var found = await FindTriggerAsync(routineId);
        if (found is not { } f || f.routine.Trigger != TriggerKind.Webhook) return WebhookResult.NotFound;
        if (!SecretsEqual(token, f.routine.WebhookSecret))
        {
            await activity.AddAsync(new Activity(DateTimeOffset.Now, ActivityKind.Error,
                $"Webhook for \"{f.routine.Name}\" rejected (wrong token)", source, f.bot.Id, null, false));
            return WebhookResult.Forbidden;
        }
        if (!f.routine.Enabled) return WebhookResult.Disabled;

        var payload = new StringBuilder()
            .AppendLine($"Webhook received at {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}" + (source is null ? "" : $" from {source}"))
            .AppendLine($"Content-Type: {contentType ?? "unknown"}")
            .AppendLine()
            .Append(body.Length == 0 ? "(empty body)" : body)
            .ToString();
        _ = Task.Run(() => RunAsync(f.bot, f.routine, payload, CancellationToken.None));
        return WebhookResult.Accepted;
    }

    private static bool SecretsEqual(string? a, string b) =>
        a is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    // ------------------------------------------------------------------ polling (feeds, pages)

    /// <summary>Checks a feed or page now. The first check only records a baseline, so you don't get flooded.</summary>
    public async Task<string> PollAsync(Bot bot, Routine r, TriggerState? state = null, bool force = false)
    {
        state ??= await triggerState.GetAsync(r.Id);
        state.LastPolled = DateTimeOffset.Now;
        try
        {
            if (r.Trigger is TriggerKind.Sheet or TriggerKind.Email or TriggerKind.Calendar or TriggerKind.OutlookCalendar
                or TriggerKind.OutlookMail)
            {
                var result = r.Trigger switch
                {
                    TriggerKind.Sheet => await HandleSheetAsync(bot, r, state, force),
                    TriggerKind.Email => await HandleEmailAsync(bot, r, state, force),
                    TriggerKind.OutlookCalendar => await HandleOutlookCalendarAsync(bot, r, state, force),
                    TriggerKind.OutlookMail => await HandleOutlookMailAsync(bot, r, state, force),
                    _ => await HandleCalendarAsync(bot, r, state, force),
                };
                state.LastError = null;
                return result;
            }
            var client = http.CreateClient(LlmClientFactory.HttpClientName);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var req = new HttpRequestMessage(HttpMethod.Get, r.Url);
            req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (compatible; Hearth/1.0)");
            using var res = await client.SendAsync(req, cts.Token);
            res.EnsureSuccessStatusCode();
            var body = await res.Content.ReadAsStringAsync(cts.Token);
            state.LastError = null;

            return r.Trigger == TriggerKind.Feed
                ? await HandleFeedAsync(bot, r, state, body, force)
                : await HandlePageAsync(bot, r, state, body, force);
        }
        catch (Exception ex)
        {
            if (state.LastError != ex.Message)
                await activity.AddAsync(new Activity(DateTimeOffset.Now, ActivityKind.Error,
                    $"{bot.Name}: \"{r.Name}\" trigger failed", ex.Message, bot.Id, null, false));
            state.LastError = ex.Message;
            return $"Check failed: {ex.Message}";
        }
        finally
        {
            await triggerState.SaveAsync(r.Id, state);
        }
    }

    private async Task<string> HandleFeedAsync(Bot bot, Routine r, TriggerState state, string xml, bool force)
    {
        var items = FeedParser.Parse(xml);
        var baseline = state.SeenIds.Count == 0 && !force;
        var fresh = items.Where(i => !state.SeenIds.Contains(i.Id)).ToList();
        state.SeenIds = items.Select(i => i.Id).Concat(state.SeenIds).Distinct().Take(500).ToList();
        if (baseline) return $"Watching {items.Count} existing items; you'll hear about new ones.";
        if (force && fresh.Count == 0) fresh = items.Take(1).ToList();
        if (fresh.Count == 0) return "No new items.";

        var payload = new StringBuilder($"{fresh.Count} new item(s) in feed {r.Url}:\n\n");
        foreach (var i in fresh.Take(10))
            payload.AppendLine($"## {i.Title}\n{i.Link}\n{(i.Published is { } p ? $"Published {p:yyyy-MM-dd HH:mm}\n" : "")}{i.Summary}\n");
        await RunAsync(bot, r, payload.ToString(), CancellationToken.None);
        return $"{fresh.Count} new item(s).";
    }

    /// <summary>New messages matching the Gmail query since last check (the first check just records what's there).</summary>
    private async Task<string> HandleEmailAsync(Bot bot, Routine r, TriggerState state, bool force)
    {
        var query = string.IsNullOrWhiteSpace(r.Url) ? "in:inbox is:unread" : r.Url;
        var mails = await workspace.SearchMailAsync(query, 20, CancellationToken.None);
        var baseline = state.SeenIds.Count == 0 && !force;
        var fresh = mails.Where(m => !state.SeenIds.Contains(m.Id)).ToList();
        state.SeenIds = mails.Select(m => m.Id).Concat(state.SeenIds).Distinct().Take(1000).ToList();
        if (baseline) return $"Watching \"{query}\" ({mails.Count} existing messages); you'll hear about new ones.";
        if (force && fresh.Count == 0) fresh = mails.Take(1).ToList();
        if (fresh.Count == 0) return "No new email.";

        var payload = new StringBuilder($"{fresh.Count} new email(s) matching \"{query}\":\n\n");
        foreach (var m in fresh.Take(5))
        {
            var full = await workspace.ReadMailAsync(m.Id, CancellationToken.None);
            payload.AppendLine($"--- id {m.Id} ---\nFrom: {m.From}\nSubject: {m.Subject}\nDate: {m.Date:f}\n\n{Truncate(full.Body, 4000)}\n");
        }
        foreach (var m in fresh.Skip(5)) payload.AppendLine($"(also) {m.From} — {m.Subject} (id {m.Id})");
        await RunAsync(bot, r, payload.ToString(), CancellationToken.None);
        return $"{fresh.Count} new email(s).";
    }

    /// <summary>Events starting within LeadMinutes that haven't been announced yet.</summary>
    private async Task<string> HandleCalendarAsync(Bot bot, Routine r, TriggerState state, bool force)
    {
        var now = DateTimeOffset.Now;
        var lead = Math.Clamp(r.LeadMinutes, 1, 24 * 60);
        var events = (await workspace.EventsAsync(now, now.AddMinutes(force ? 7 * 24 * 60 : lead), null, 20, CancellationToken.None))
            .Where(e => !e.AllDay).ToList();
        var fresh = events.Where(e => !state.SeenIds.Contains($"{e.Id}@{e.Start:o}")).ToList();
        if (force && fresh.Count == 0) fresh = events.Take(1).ToList();
        if (fresh.Count == 0) return "Nothing starting soon.";
        state.SeenIds = fresh.Select(e => $"{e.Id}@{e.Start:o}").Concat(state.SeenIds).Distinct().Take(1000).ToList();

        foreach (var e in force ? fresh.Take(1) : fresh)
        {
            var minutes = Math.Max(0, (int)((e.Start ?? now) - now).TotalMinutes);
            var payload = $"Upcoming event in {minutes} minutes:\n{Google.WorkspaceClient.Describe(e)}\n" +
                          (e.Description is { Length: > 0 } d ? $"\nNotes:\n{Truncate(d, 3000)}\n" : "") +
                          (e.Link is not null ? $"\n{e.Link}" : "");
            await RunAsync(bot, r, payload, CancellationToken.None);
        }
        return $"{fresh.Count} upcoming event(s).";
    }

    /// <summary>
    /// Events in Outlook (classic) on this computer starting within LeadMinutes that haven't been announced yet, from
    /// Hearth's local calendar copy (read again first when Outlook is open).
    /// </summary>
    private async Task<string> HandleOutlookCalendarAsync(Bot bot, Routine r, TriggerState state, bool force)
    {
        if (outlookMail is null || outlookMail.Problem() is { })
            throw new InvalidOperationException(outlookMail?.Problem() ?? "Outlook on this PC isn't available here.");
        var settings = await settingsStore.GetAsync();
        if (!settings.OutlookMail.Enabled || !settings.OutlookMail.Calendar)
            throw new InvalidOperationException("Turn on Outlook on this PC, with its calendar, under Settings → Microsoft 365 and Outlook.");
        await OutlookAllowedAsync(settings, bot);
        await outlookMail.RefreshCalendarAsync(TimeSpan.FromSeconds(20), CancellationToken.None);

        var now = DateTimeOffset.Now;
        var lead = Math.Clamp(r.LeadMinutes, 1, 24 * 60);
        var events = (await outlookMail.EventsAsync(now.AddMinutes(-5), now.AddMinutes(force ? 7 * 24 * 60 : lead)))
            .Where(e => !e.AllDay && !e.Cancelled && e.Response != 4 && e.Start >= now.AddMinutes(-5)).ToList();
        string Seen(Mail.EventRecord e) => $"outlook:{e.Id}@{e.Start:o}";
        var fresh = events.Where(e => !state.SeenIds.Contains(Seen(e))).ToList();
        if (force && fresh.Count == 0) fresh = events.Take(1).ToList();
        if (fresh.Count == 0) return "Nothing starting soon.";
        state.SeenIds = fresh.Select(Seen).Concat(state.SeenIds).Distinct().Take(1000).ToList();

        foreach (var e in force ? fresh.Take(1) : fresh)
        {
            var minutes = Math.Max(0, (int)(e.Start - now).TotalMinutes);
            await RunAsync(bot, r, $"Upcoming Outlook event in {minutes} minutes (id e{e.Id}):\n{Mail.CalendarText.Full(e, 3000)}", CancellationToken.None, outlook: true);
        }
        return $"{fresh.Count} upcoming event(s).";
    }

    /// <summary>How far back the "new Outlook mail" trigger looks, so mail that's only now indexed (a longer "How far
    /// back", a newly indexed folder) doesn't count as new.</summary>
    public const int OutlookMailNewDays = 3;

    /// <summary>
    /// New mail in Outlook (classic) on this computer that matches the routine's search, from Hearth's local copy (which
    /// picks up new mail first when Outlook is open). The first check only notes what's already there.
    /// </summary>
    private async Task<string> HandleOutlookMailAsync(Bot bot, Routine r, TriggerState state, bool force)
    {
        if (outlookMail is null || outlookMail.Problem() is { })
            throw new InvalidOperationException(outlookMail?.Problem() ?? "Outlook on this PC isn't available here.");
        var settings = await settingsStore.GetAsync();
        if (!settings.OutlookMail.Enabled)
            throw new InvalidOperationException("Turn on Outlook on this PC under Settings → Microsoft 365 and Outlook.");
        await OutlookAllowedAsync(settings, bot);
        await outlookMail.RefreshAsync(TimeSpan.FromSeconds(30), CancellationToken.None);

        var search = string.IsNullOrWhiteSpace(r.Url) ? "in:inbox" : r.Url.Trim();
        var q = Mail.MailQuery.Parse(search);
        var since = DateTimeOffset.Now.AddDays(-OutlookMailNewDays);
        if (q.After is null || q.After < since) q.After = since;
        q.Newest = true;
        q.AllWords = true;
        q.Max = 50;
        var mails = (await outlookMail.SearchAsync(q)).Select(h => h.Mail).ToList();

        // Keyed by sender, time and subject rather than the row id, which can change when Outlook moves a message.
        static string Seen(Mail.MailRecord m) =>
            "outlook-mail:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{m.FromAddress}|{m.When.ToUnixTimeSeconds()}|{m.Subject}")))[..24];
        const string Watching = "outlook-mail:watching";
        var watching = state.SeenIds.Contains(Watching);
        var fresh = mails.Where(m => !state.SeenIds.Contains(Seen(m))).ToList();
        state.SeenIds = new[] { Watching }.Concat(mails.Select(Seen)).Concat(state.SeenIds).Distinct().Take(1000).ToList();
        if (!watching && !force) return $"Watching \"{search}\" ({mails.Count} recent messages); you'll hear about new ones.";
        // A test run shows the newest match; before the first check everything would look new.
        if (force && (fresh.Count == 0 || !watching)) fresh = mails.Take(1).ToList();
        if (fresh.Count == 0) return "No new email.";

        fresh = fresh.OrderBy(m => m.When).ToList();
        var payload = new StringBuilder($"{fresh.Count} new email(s) in Outlook on this PC matching \"{search}\":\n\n");
        foreach (var m in fresh.Take(5))
            payload.AppendLine($"--- id {m.Id} (mailbox_read) ---\n{Truncate(Tools.MailboxReadTool.Full(m), 4000)}\n");
        foreach (var m in fresh.Skip(5)) payload.AppendLine($"(also) {m.From} — {m.Subject} (id {m.Id})");
        await RunAsync(bot, r, payload.ToString(), CancellationToken.None, outlook: true);
        return $"{fresh.Count} new email(s).";
    }

    /// <summary>Outlook content goes only to a bot on a local model while that's required (checked before anything is read).</summary>
    /// <summary>The same for a workflow: none of its steps may send Outlook content to a cloud model or an agent.</summary>
    private async Task OutlookAllowedAsync(AppSettings settings, Bot bot)
    {
        if (!bot.Id.StartsWith(WorkflowBotPrefix))
        {
            OutlookAllowed(settings, bot);
            return;
        }
        if (await workflows.GetAsync(bot.Id[WorkflowBotPrefix.Length..]) is { } w
            && WorkflowRunner.OutlookProblem(w, settings, await bots.ListAsync()) is { } problem)
            throw new InvalidOperationException(problem);
    }

    private static void OutlookAllowed(AppSettings settings, Bot bot)
    {
        if (!Mail.OutlookPrivacy.Allows(settings, settings.ProviderFor(bot)))
            throw new InvalidOperationException($"{bot.Name} runs on {settings.ProviderFor(bot).Name}, a cloud model, and Outlook on this PC " +
                "is limited to local models. Give this bot a model on this computer or your network.");
    }

    /// <summary>Compares the watched range with last time; new or edited rows go to the bot (with the header row).</summary>
    private async Task<string> HandleSheetAsync(Bot bot, Routine r, TriggerState state, bool force)
    {
        var id = await sheets.ResolveAsync(r.Url, CancellationToken.None);
        var range = string.IsNullOrWhiteSpace(r.SheetRange)
            ? Tools.SheetsToolProvider.Quote((await sheets.InfoAsync(id, CancellationToken.None)).tabs.FirstOrDefault()?.Title ?? "Sheet1")
            : r.SheetRange;
        var values = await sheets.ReadAsync(id, range, CancellationToken.None);
        var (_, row0) = Google.SheetsClient.StartOf(values.Range);
        var lines = values.Rows.Select(row => string.Join("\t", row).TrimEnd('\t')).ToList();
        var text = string.Join("\n", lines);
        var before = state.PageText;
        var hash = TextDiff.Hash(text);
        var changed = state.PageHash is not null && state.PageHash != hash;
        state.PageHash = hash;
        state.PageText = Truncate(text, 200000);
        if (before is null && !force) return $"Watching {values.Rows.Count} rows; you'll hear about new or edited ones.";
        if (!changed && !force) return "No change.";

        var oldSet = (before ?? "").Split('\n').ToHashSet();
        var changedRows = lines.Select((l, i) => (l, i)).Where(x => x.l.Length > 0 && !oldSet.Contains(x.l)).ToList();
        var removed = (before ?? "").Split('\n').Count(l => l.Length > 0 && !lines.Contains(l));
        if (force && changedRows.Count == 0) changedRows = lines.Select((l, i) => (l, i)).Skip(1).TakeLast(3).ToList();

        var payload = new StringBuilder($"Google Sheet {values.Range} changed: {changedRows.Count} new or edited row(s)" +
                                        (removed > 0 ? $", {removed} removed" : "") + ".\n\n");
        if (values.Rows.Count > 0) payload.AppendLine($"Header (row {row0}): {string.Join(" | ", values.Rows[0])}");
        foreach (var (line, i) in changedRows.Take(50))
            payload.AppendLine($"Row {row0 + i}: {line.Replace("\t", " | ")}");
        if (changedRows.Count > 50) payload.AppendLine($"…and {changedRows.Count - 50} more.");
        await RunAsync(bot, r, payload.ToString(), CancellationToken.None);
        return $"{changedRows.Count} new or edited row(s).";
    }

    private async Task<string> HandlePageAsync(Bot bot, Routine r, TriggerState state, string html, bool force)
    {
        var (title, text) = TextExtractor.FromHtml(html);
        var hash = TextDiff.Hash(text);
        var before = state.PageText;
        var changed = state.PageHash is not null && state.PageHash != hash;
        state.PageHash = hash;
        state.PageText = Truncate(text, 60000);
        if (before is null && !force) return "Saved the current version; you'll hear when it changes.";
        if (!changed && !force) return "No change.";

        var (added, removed) = TextDiff.Lines(before ?? "", text);
        var payload = new StringBuilder($"The page \"{title}\" ({r.Url}) changed.\n\n");
        if (added.Count > 0) payload.AppendLine("New or changed lines:").AppendLine(string.Join("\n", added.Take(80).Select(l => "+ " + l)));
        if (removed.Count > 0) payload.AppendLine().AppendLine("Removed lines:").AppendLine(string.Join("\n", removed.Take(40).Select(l => "- " + l)));
        if (added.Count == 0 && removed.Count == 0) payload.AppendLine(Truncate(text, 6000));
        await RunAsync(bot, r, payload.ToString(), CancellationToken.None);
        return "Change found.";
    }

    // ------------------------------------------------------------------ folder watching

    private async Task SyncWatchersAsync()
    {
        if (!platform.CanUseComputer) return; // folder access: desktop only, and only for accounts allowed to use this computer
        var wanted = new Dictionary<string, (Bot bot, Routine routine)>();
        foreach (var (b, r) in await AllTriggersAsync())
            if (r.Enabled && r.Trigger == TriggerKind.Folder && Directory.Exists(r.FolderPath))
                wanted[r.Id] = (b, r);

        lock (_watchers)
        {
            foreach (var id in _watchers.Keys.Where(k => !wanted.ContainsKey(k) ||
                         _watchers[k].fingerprint != Fingerprint(wanted[k].routine)).ToList())
            {
                _watchers[id].watcher.Dispose();
                _watchers.Remove(id);
            }
            foreach (var (id, (bot, routine)) in wanted.Where(w => !_watchers.ContainsKey(w.Key)))
            {
                try
                {
                    var w = new FileSystemWatcher(routine.FolderPath,
                        string.IsNullOrWhiteSpace(routine.FilePattern) ? "*" : routine.FilePattern.Trim())
                    {
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                        IncludeSubdirectories = false,
                    };
                    var botId = bot.Id;
                    var routineId = routine.Id;
                    w.Created += (_, e) => OnFileEvent(botId, routineId, e.FullPath, "added");
                    w.Changed += (_, e) => OnFileEvent(botId, routineId, e.FullPath, "changed");
                    w.Renamed += (_, e) => OnFileEvent(botId, routineId, e.FullPath, "added");
                    w.EnableRaisingEvents = true;
                    _watchers[id] = (Fingerprint(routine), w);
                }
                catch { /* bad path or permissions — the editor shows whether the folder exists */ }
            }
        }
    }

    private static string Fingerprint(Routine r) => $"{r.FolderPath}|{r.FilePattern}";

    private void OnFileEvent(string botId, string routineId, string path, string what)
    {
        // Editors and copies fire several events per file; act once per file per 10 seconds, after writes settle.
        var name = Path.GetFileName(path);
        if (name.StartsWith('.') || name.StartsWith('~') || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return;
        var now = DateTime.UtcNow;
        if (_recentFiles.TryGetValue(path, out var last) && now - last < TimeSpan.FromSeconds(10)) return;
        _recentFiles[path] = now;

        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            if (await FindTriggerAsync(routineId) is not { } f || !File.Exists(path)) return;
            var info = new FileInfo(path);
            var payload = new StringBuilder($"File {what}: {path}\nSize: {info.Length:N0} bytes, modified {info.LastWriteTime:yyyy-MM-dd HH:mm}\n\n");
            try
            {
                if (TextExtractor.IsSupported(path) && info.Length < 15 * 1024 * 1024)
                    payload.Append(Truncate(TextExtractor.Extract(path, await File.ReadAllBytesAsync(path)), MaxPayloadChars));
                else payload.Append("(binary or unsupported file type — content not included)");
            }
            catch (Exception ex) { payload.Append($"(couldn't read the file: {ex.Message})"); }
            await RunAsync(f.bot, f.routine, payload.ToString(), CancellationToken.None);
        });
    }

    // ------------------------------------------------------------------

    private Task<string?> PickModelAsync(Bot bot) => models.PickAsync(bot);

    private static string Clip(string s, int n) => s.Length <= n ? s : s[..n].TrimEnd() + "…";

    private static string Truncate(string s, int n) => s.Length <= n ? s : s[..n] + "\n…[truncated]";

    public void Dispose()
    {
        _timer?.Dispose();
        lock (_watchers)
        {
            foreach (var w in _watchers.Values) w.watcher.Dispose();
            _watchers.Clear();
        }
    }
}
