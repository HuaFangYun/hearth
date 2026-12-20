using System.Globalization;
using System.Text.Json.Nodes;
using Hearth.Core.Models;
using Hearth.Core.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Hearth.Core.Tools;

/// <summary>
/// Tools that let a bot take initiative: come back to a chat later on its own (follow_up) and hand big jobs to a
/// background task (start_task). Services are looked up when used, since the task runner itself runs chats.
/// </summary>
public sealed class ProactiveToolProvider(IServiceProvider services) : IToolProvider
{
    public Task<IReadOnlyList<ITool>> GetToolsAsync(AppSettings settings, CancellationToken ct)
    {
        if (!settings.TakeInitiative) return Task.FromResult<IReadOnlyList<ITool>>([new RenameChatTool(services.GetRequiredService<ConversationStore>())]);
        var followUps = services.GetRequiredService<FollowUpStore>();
        return Task.FromResult<IReadOnlyList<ITool>>(
        [
            new FollowUpTool(followUps),
            new ListFollowUpsTool(followUps),
            new CancelFollowUpTool(followUps),
            new StartTaskTool(services),
            new ProposeBotTool(services.GetRequiredService<BotStore>()),
            new AddRoutineTool(services.GetRequiredService<BotStore>(), services.GetService<PlatformInfo>(),
                services.GetService<Services.Mail.OutlookMailIndex>(), services.GetService<Services.Google.GoogleAuth>()),
            new DraftWorkflowTool(services),
            new RenameChatTool(services.GetRequiredService<ConversationStore>()),
        ]);
    }

    /// <summary>"in 90 minutes", "tomorrow 9am" style input: a number of minutes, or a local date and time.</summary>
    public static DateTimeOffset? ParseWhen(JsonObject args, DateTimeOffset now)
    {
        if (args["in_minutes"] is JsonNode m && double.TryParse(m.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var mins) && mins > 0)
            return now.AddMinutes(mins);
        var at = args.Str("at");
        if (string.IsNullOrWhiteSpace(at)) return null;
        if (DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var when)) return when;
        if (DateTimeOffset.TryParse(at, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out when)) return when;
        return null;
    }
}

public sealed class FollowUpTool(FollowUpStore store) : ITool
{
    public static readonly TimeSpan Soonest = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan Latest = TimeSpan.FromDays(90);

    public string Name => "follow_up";
    public string DisplayName => "Follow up later";
    public string Icon => "⏰";
    public string Description =>
        "Come back to this chat later on your own: at the given time you'll get this note and can use your tools again, " +
        "then the user sees what you found. Use it whenever something should be checked again (a reply to wait for, new " +
        "job postings, a price, a deadline, a long download) or the user asks to be reminded — instead of asking them " +
        "to remind you. Give in_minutes or at (local time). repeat: daily or weekly for ongoing watching.";
    public JsonObject Parameters => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["note"] = new JsonObject { ["type"] = "string", ["description"] = "What to do then, specific enough to act on, e.g. 'Search for new Director of Software roles in Phoenix posted since today and compare them to his profile'" },
            ["in_minutes"] = new JsonObject { ["type"] = "number", ["description"] = "Minutes from now (at least 5)" },
            ["at"] = new JsonObject { ["type"] = "string", ["description"] = "Local date and time, e.g. 2026-11-05 09:00" },
            ["repeat"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("once", "daily", "weekly") },
        },
        ["required"] = new JsonArray("note"),
    };
    public bool RequiresApproval => false;

    public async Task<ToolResult> ExecuteAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var note = args.Str("note")?.Trim();
        if (string.IsNullOrEmpty(note)) return ToolResult.Error("Say what to do when you follow up (note).");
        var now = DateTimeOffset.Now;
        if (ProactiveToolProvider.ParseWhen(args, now) is not { } due) return ToolResult.Error("Give in_minutes (a number) or at (a local date and time like 2026-11-05 09:00).");
        if (due < now + Soonest) due = now + Soonest;
        if (due > now + Latest) return ToolResult.Error("That's too far ahead: follow-ups can be at most 90 days away.");
        var repeat = args.Str("repeat") is "daily" or "weekly" ? args.Str("repeat") : null;
        try
        {
            var f = await store.AddAsync(new FollowUp
            {
                ConversationId = ctx.Conversation.Id, BotId = ctx.Bot?.Id, Note = note, DueAt = due, Repeat = repeat,
            });
            return new ToolResult($"Follow-up {f.Id} scheduled for {Describe(due, now)}{(repeat is null ? "" : $", then {repeat}")}. " +
                "Tell the user when you'll be back and what you'll check.");
        }
        catch (InvalidOperationException ex) { return ToolResult.Error(ex.Message); }
    }

    public static string Describe(DateTimeOffset when, DateTimeOffset now)
    {
        var day = when.Date == now.Date ? "today" : when.Date == now.Date.AddDays(1) ? "tomorrow" : when.ToString("ddd MMM d", CultureInfo.InvariantCulture);
        return $"{day} at {when.ToString("h:mm tt", CultureInfo.InvariantCulture)}";
    }
}

public sealed class ListFollowUpsTool(FollowUpStore store) : ITool
{
    public string Name => "list_follow_ups";
    public string DisplayName => "Scheduled follow-ups";
    public string Icon => "⏰";
    public string Description => "List the follow-ups scheduled in this chat (id, when, what).";
    public JsonObject Parameters => new() { ["type"] = "object", ["properties"] = new JsonObject() };
    public bool RequiresApproval => false;

    public async Task<ToolResult> ExecuteAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var mine = (await store.ListAsync()).Where(f => f.ConversationId == ctx.Conversation.Id).ToList();
        if (mine.Count == 0) return new ToolResult("No follow-ups scheduled in this chat.");
        var now = DateTimeOffset.Now;
        return new ToolResult(string.Join("\n", mine.Select(f =>
            $"{f.Id}: {FollowUpTool.Describe(f.DueAt, now)}{(f.Repeat is null ? "" : $" ({f.Repeat})")} — {f.Note}")));
    }
}

public sealed class CancelFollowUpTool(FollowUpStore store) : ITool
{
    public string Name => "cancel_follow_up";
    public string DisplayName => "Cancel follow-up";
    public string Icon => "⏰";
    public string Description => "Cancel a follow-up in this chat by id (from list_follow_ups), e.g. when it's no longer needed.";
    public JsonObject Parameters => Schema.Object(("id", "string", "Follow-up id", true));
    public bool RequiresApproval => false;

    public async Task<ToolResult> ExecuteAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var id = args.Str("id") ?? "";
        var removed = await store.UpdateAsync(list => list.RemoveAll(f => f.Id == id && f.ConversationId == ctx.Conversation.Id) > 0);
        return removed ? new ToolResult($"Follow-up {id} canceled.") : ToolResult.Error($"No follow-up {id} in this chat.");
    }
}

public sealed class StartTaskTool(IServiceProvider services) : ITool
{
    public string Name => "start_task";
    public string DisplayName => "Start a background task";
    public string Icon => "🎯";
    public string Description =>
        "Hand a big job to a background task that plans it, works through it step by step (for as long as it takes, " +
        "surviving restarts) and reports back in this chat. Use it when the request needs many searches or steps — " +
        "research, comparing lots of options, a job hunt, a long write-up — rather than doing it all in one reply. " +
        "Write the goal with everything the task needs to know, since it won't see this chat.";
    public JsonObject Parameters => Schema.Object(("goal", "string", "The full goal, with the context and constraints from this chat", true));
    public bool RequiresApproval => false;

    public async Task<ToolResult> ExecuteAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var goal = args.Str("goal")?.Trim();
        if (string.IsNullOrEmpty(goal)) return ToolResult.Error("Give the goal.");
        var inTask = ctx.Conversation.Messages.LastOrDefault(m => m.Role == ChatRole.User)?.RoutineName == "Task";
        if (inTask || ctx.Depth > 0) return ToolResult.Error("You're already working inside a task or for another bot: do the work here instead.");
        var task = await services.GetRequiredService<TaskRunner>().StartAsync(goal, ctx.Bot?.Id, reportTo: ctx.Conversation.Id);
        return new ToolResult($"Task {task.Id} started; it will post its plan, any question and the final result in this chat. " +
            "Tell the user it's running in the background (Inbox → Tasks shows progress).");
    }
}

/// <summary>
/// "Hiring": when the same kind of work keeps coming up, a bot can propose a new teammate for it. Always asks you
/// first (you see the name, role, instructions and abilities), then the bot joins your team.
/// </summary>
public sealed class ProposeBotTool(BotStore bots) : ITool, IPermissionInfo
{
    /// <summary>Abilities a proposal can ask for; anything left out is off (except teamwork, skills and documents).</summary>
    public static readonly string[] AbilityNames = ["web", "browser", "files", "code", "images", "sheets", "gmail", "calendar"];

    public string Name => "propose_new_bot";
    public string DisplayName => "Hire a new bot";
    public string Icon => "🧑‍💼";
    public string Description =>
        "Propose adding a new bot to the user's team, like hiring an employee, when a kind of work keeps coming up that " +
        "no current bot specialises in (check search_past_chats for how often it happens). The user sees your proposal " +
        "and approves or declines it. Give it a clear role and instructions, and only the abilities it needs. For " +
        "scheduled work, add_routine after it joins.";
    public JsonObject Parameters => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["name"] = new JsonObject { ["type"] = "string", ["description"] = "Short first name, e.g. Scout" },
            ["title"] = new JsonObject { ["type"] = "string", ["description"] = "Role, e.g. Job hunter" },
            ["emoji"] = new JsonObject { ["type"] = "string" },
            ["instructions"] = new JsonObject { ["type"] = "string", ["description"] = "What it does and how, in the second person ('You find…')" },
            ["why"] = new JsonObject { ["type"] = "string", ["description"] = "Why the user would want it: what keeps coming up" },
            ["abilities"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(AbilityNames.Select(a => (JsonNode)a).ToArray()) } },
        },
        ["required"] = new JsonArray("name", "title", "instructions", "why"),
    };
    public bool RequiresApproval => true;
    public string Area => "hiring";
    public string AreaTitle => "New bots";
    public bool IsWrite => true;

    public async Task<ToolResult> ExecuteAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var name = args.Str("name")?.Trim();
        var title = args.Str("title")?.Trim();
        var instructions = args.Str("instructions")?.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(title) || string.IsNullOrEmpty(instructions))
            return ToolResult.Error("Give a name, title and instructions.");
        var team = await bots.ListAsync();
        if (team.Count >= Bot.MaxBots) return ToolResult.Error($"The team is full ({Bot.MaxBots} bots).");
        if (team.Any(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return ToolResult.Error($"There's already a bot called {name}. Pick another name, or improve that bot instead.");

        var wanted = Abilities(args);
        var bot = new Bot
        {
            Name = name.Length > 40 ? name[..40] : name,
            Title = title.Length > 60 ? title[..60] : title,
            Emoji = args.Str("emoji") is { Length: > 0 and <= 8 } e ? e : "🤖",
            Instructions = instructions,
            Abilities = new BotAbilities
            {
                WebSearch = wanted.Contains("web"), Browser = wanted.Contains("browser"), Files = wanted.Contains("files"),
                Code = wanted.Contains("code"), Images = wanted.Contains("images"), GoogleSheets = wanted.Contains("sheets"),
                Gmail = wanted.Contains("gmail"), Calendar = wanted.Contains("calendar"), Mcp = false,
            },
        };
        await bots.SaveAsync(bot);
        return new ToolResult($"{bot.Name} ({bot.Title}) joined the team. Hand them work with message_bot or by @mentioning " +
            $"@{bot.Name} in a chat. The user can fine-tune them under Bots → {bot.Name}.");
    }

    private static HashSet<string> Abilities(JsonObject args)
    {
        var node = args["abilities"];
        if (node is JsonValue v && v.TryGetValue<string>(out var s) && s.TrimStart().StartsWith('[')) node = JsonNode.Parse(s);
        var list = node is JsonArray arr ? arr.Select(x => x?.ToString() ?? "") : (args.Str("abilities") ?? "").Split(',');
        return list.Select(x => x.Trim().ToLowerInvariant()).Where(AbilityNames.Contains).ToHashSet();
    }
}

/// <summary>
/// Sets up a routine for a bot (itself or a teammate): on a schedule ("every Sunday at 10:00, plan the week's meals")
/// or when something happens ("when mail from my manager arrives, sum it up", "15 minutes before each meeting, prep me").
/// Always asks the user first. The routine runs in that bot's own chat without anyone there.
/// </summary>
public sealed class AddRoutineTool(BotStore bots, PlatformInfo? platform = null, Services.Mail.OutlookMailIndex? outlook = null,
    Services.Google.GoogleAuth? google = null) : ITool, IPermissionInfo
{
    public const int MaxRoutinesPerBot = 20;

    /// <summary>What can start a routine, as the model names it, and the trigger it becomes.</summary>
    public static readonly IReadOnlyDictionary<string, TriggerKind> Triggers = new Dictionary<string, TriggerKind>
    {
        ["schedule"] = TriggerKind.Schedule, ["new_outlook_mail"] = TriggerKind.OutlookMail, ["outlook_event"] = TriggerKind.OutlookCalendar,
        ["new_gmail"] = TriggerKind.Email, ["calendar_event"] = TriggerKind.Calendar, ["feed_item"] = TriggerKind.Feed,
        ["page_change"] = TriggerKind.PageChange, ["sheet_change"] = TriggerKind.Sheet, ["file_in_folder"] = TriggerKind.Folder,
        ["webhook"] = TriggerKind.Webhook,
    };

    public string Name => "add_routine";
    public string DisplayName => "Add a routine";
    public string Icon => "⏰";
    public string Description =>
        "Set up a bot (you or a teammate) to run a prompt on its own: on a schedule (every morning, weekdays, weekly, every " +
        "N minutes) or whenever something happens: new Outlook mail on this PC matching a search (new_outlook_mail), before " +
        "each Outlook meeting (outlook_event), new Gmail (new_gmail), before each Google Calendar event (calendar_event), a " +
        "new item in an RSS/Atom feed (feed_item), a web page changing (page_change), a Google Sheet changing (sheet_change), " +
        "a file arriving in a folder (file_in_folder), or a webhook. The user approves it. It runs unattended, with what " +
        "triggered it attached, so put every preference and constraint in the prompt. Options: stay quiet when there's " +
        "nothing new (for watches and checks), ask the user and wait when a step needs their OK, and hand the result to " +
        "another bot to carry on (e.g. one researches, another writes it up).";
    /// <summary>What a trigger needs (schedule, search, url…), for any tool that sets one up.</summary>
    public static void AddTriggerProperties(JsonObject properties)
    {
        var extra = new JsonObject
        {
            ["schedule"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("daily", "weekdays", "weekly", "every_minutes"),
                ["description"] = "trigger schedule: how often" },
            ["time"] = new JsonObject { ["type"] = "string", ["description"] = "schedule: HH:mm" },
            ["day"] = new JsonObject { ["type"] = "string", ["description"] = "schedule weekly: e.g. Sunday" },
            ["every_minutes"] = new JsonObject { ["type"] = "integer", ["description"] = "schedule every_minutes: at least 5" },
            ["search"] = new JsonObject { ["type"] = "string", ["description"] =
                "new_outlook_mail: mailbox_search filters, e.g. from:anna subject:invoice (default: mail you receive). new_gmail: a Gmail search (default: in:inbox is:unread)" },
            ["minutes_before"] = new JsonObject { ["type"] = "integer", ["description"] = "outlook_event / calendar_event: minutes before each event (default 15)" },
            ["url"] = new JsonObject { ["type"] = "string", ["description"] = "feed_item: the feed URL. page_change: the page URL. sheet_change: the spreadsheet URL, ID or name" },
            ["range"] = new JsonObject { ["type"] = "string", ["description"] = "sheet_change: A1 range to watch, e.g. Leads!A:F (default: the first tab)" },
            ["folder"] = new JsonObject { ["type"] = "string", ["description"] = "file_in_folder: full path of the folder to watch" },
            ["pattern"] = new JsonObject { ["type"] = "string", ["description"] = "file_in_folder: file pattern, e.g. *.pdf (default: all files)" },
            ["check_every_minutes"] = new JsonObject { ["type"] = "integer", ["description"] = "Mail, events, feeds, pages and sheets: how often to check (default 15)" },
        };
        foreach (var (key, value) in extra.ToList())
        {
            extra.Remove(key);
            properties[key] = value;
        }
    }

    public JsonObject Parameters
    {
        get
        {
            var p = Base;
            AddTriggerProperties((JsonObject)p["properties"]!);
            return p;
        }
    }

    private static JsonObject Base => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["bot"] = new JsonObject { ["type"] = "string", ["description"] = "Bot name (default: you)" },
            ["name"] = new JsonObject { ["type"] = "string" },
            ["prompt"] = new JsonObject { ["type"] = "string", ["description"] = "What to do each time it runs" },
            ["trigger"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. Triggers.Keys.Select(k => (JsonNode?)k)]),
                ["description"] = "What starts it (default: schedule)" },
            ["quiet_if_nothing_new"] = new JsonObject { ["type"] = "boolean", ["description"] =
                "Post nothing when a run finds nothing new or worth telling (default false)" },
            ["wait_for_approval_hours"] = new JsonObject { ["type"] = "integer", ["description"] =
                "When a step needs the user's OK (sending, editing, posting): ask them and wait up to this many hours, 1–24. 0 (default): skip such steps" },
            ["then_hand_to"] = new JsonObject { ["type"] = "string", ["description"] = "Another bot's name: it gets the result and carries on" },
            ["hand_off_instructions"] = new JsonObject { ["type"] = "string", ["description"] = "then_hand_to: what that bot should do with the result" },
        },
        ["required"] = new JsonArray("name", "prompt"),
    };
    public bool RequiresApproval => true;
    public string Area => "routines";
    public string AreaTitle => "Routines";
    public bool IsWrite => true;

    public async Task<ToolResult> ExecuteAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var team = await bots.ListAsync();
        var who = args.Str("bot")?.Trim().TrimStart('@');
        var bot = string.IsNullOrEmpty(who)
            ? ctx.Bot is { } self ? team.FirstOrDefault(b => b.Id == self.Id) : null
            : team.FirstOrDefault(b => b.Name.Equals(who, StringComparison.OrdinalIgnoreCase));
        if (bot is null)
            return ToolResult.Error(string.IsNullOrEmpty(who)
                ? "Say which bot runs it (bot)."
                : $"No bot named '{who}'. Bots: {string.Join(", ", team.Select(b => b.Name))}.");
        if (bot.Routines.Count >= MaxRoutinesPerBot) return ToolResult.Error($"{bot.Name} already has {MaxRoutinesPerBot} routines.");

        var name = args.Str("name")?.Trim();
        var prompt = args.Str("prompt")?.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(prompt)) return ToolResult.Error("Give the routine a name and a prompt.");
        var triggerName = (args.Str("trigger") ?? "schedule").Trim().ToLowerInvariant();
        if (!Triggers.TryGetValue(triggerName, out var trigger))
            return ToolResult.Error($"trigger is one of: {string.Join(", ", Triggers.Keys)}.");

        var routine = new Routine { Name = name.Length > 60 ? name[..60] : name, Prompt = prompt, Trigger = trigger };
        if (await SetUpTriggerAsync(routine, args, bot, ctx.Settings) is { } problem) return ToolResult.Error(problem);
        routine.QuietWhenNothingNew = args.Bool("quiet_if_nothing_new");
        routine.ApprovalWaitHours = (int)Math.Clamp(args.Num("wait_for_approval_hours") ?? 0, 0, 24);
        Bot? next = null;
        if (args.Str("then_hand_to")?.Trim().TrimStart('@') is { Length: > 0 } nextName)
        {
            next = team.FirstOrDefault(b => b.Name.Equals(nextName, StringComparison.OrdinalIgnoreCase));
            if (next is null) return ToolResult.Error($"No bot named '{nextName}' to hand to. Bots: {string.Join(", ", team.Select(b => b.Name))}.");
            if (next.Id == bot.Id) return ToolResult.Error("then_hand_to is another bot, not the one that runs the routine.");
            routine.HandOffBotId = next.Id;
            routine.HandOffPrompt = args.Str("hand_off_instructions")?.Trim() ?? "";
        }
        bot.Routines.Add(routine);
        await bots.SaveAsync(bot);
        var after = trigger switch
        {
            TriggerKind.Schedule when routine.NextRun(DateTimeOffset.Now) is { } n => $", next {FollowUpTool.Describe(n, DateTimeOffset.Now)}",
            TriggerKind.OutlookMail or TriggerKind.Email or TriggerKind.Feed or TriggerKind.PageChange or TriggerKind.Sheet =>
                $", checking every {routine.PollMinutes} min. The first check only notes what's already there, so it runs on what's new after that",
            TriggerKind.OutlookCalendar or TriggerKind.Calendar => $", checking every {routine.PollMinutes} min",
            TriggerKind.Webhook => ". Its web address and secret are under Bots → " + bot.Name + " → Routines (they aren't shown here)",
            _ => "",
        };
        var extras = new List<string>();
        if (routine.QuietWhenNothingNew) extras.Add("it posts nothing when there's nothing new");
        if (routine.ApprovalWait is { } wait) extras.Add($"steps that need an OK ask the user and wait up to {wait.TotalHours:0} hour(s)");
        if (next is not null) extras.Add($"{next.Name} gets each result and carries on in its own chat");
        return new ToolResult($"Routine \"{routine.Name}\" added to {bot.Name}: runs {routine.Describe()}{after}. " +
            (extras.Count > 0 ? $"Also: {string.Join("; ", extras)}. " : "") +
            $"Results appear in {(next is null ? $"{bot.Name}'s own chat" : $"{bot.Name}'s chat, and {next.Name}'s answer in {next.Name}'s")}. " +
            $"The user can change or turn it off under Bots → {bot.Name} → Routines.");
    }

    /// <summary>
    /// Fills in what starts the routine from the arguments; a message for the model when it can't be set up here.
    /// <paramref name="bot"/> runs it (null for a workflow).
    /// </summary>
    internal async Task<string?> SetUpTriggerAsync(Routine r, JsonObject args, Bot? bot, AppSettings settings)
    {
        int Minutes(string key, int fallback, int min, int max) => (int)Math.Clamp(args.Num(key) ?? fallback, min, max);
        string? Text(string key) => args.Str(key)?.Trim() is { Length: > 0 } v ? v : null;
        async Task<string?> NeedsGoogle() => google is not null && await google.IsConnectedAsync() ? null
            : "Google isn't connected, so this can't run. Ask the user to connect Google under Settings → Google first.";
        string? NeedsOutlook(bool calendar)
        {
            if (outlook?.Problem() is { } problem) return problem;
            if (outlook is null) return "Outlook (classic) isn't available here.";
            if (!settings.OutlookMail.Enabled) return "Outlook on this PC is off. Ask the user to turn it on under Settings → Microsoft 365 and Outlook first.";
            if (calendar && !settings.OutlookMail.Calendar) return "The Outlook calendar isn't indexed. Ask the user to turn on Include my calendar under Settings → Microsoft 365 and Outlook.";
            // No bot (a workflow): its steps are checked when it's turned on.
            return bot is null || Services.Mail.OutlookPrivacy.Allows(settings, settings.ProviderFor(bot)) ? null
                : $"{bot.Name} runs on a cloud model and Outlook content stays on local models, so it can't run this. Pick a bot on a local model, or give {bot.Name} one.";
        }
        static bool IsWebAddress(string? url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";

        switch (r.Trigger)
        {
            case TriggerKind.Schedule:
                if (Parse(args) is not { } when) return
                    "Give schedule: daily, weekdays or weekly with time (HH:mm, e.g. 09:00) — weekly also needs day (e.g. Sunday) — or every_minutes with every_minutes (at least 5).";
                (r.Schedule, r.TimeOfDay, r.Day, r.IntervalMinutes) = when;
                return null;
            case TriggerKind.OutlookMail:
                if (NeedsOutlook(calendar: false) is { } noMail) return noMail;
                r.Url = Text("search") ?? "";
                r.PollMinutes = Minutes("check_every_minutes", 15, 5, 1440);
                return null;
            case TriggerKind.OutlookCalendar:
                if (NeedsOutlook(calendar: true) is { } noCalendar) return noCalendar;
                r.LeadMinutes = Minutes("minutes_before", 15, 1, 1440);
                r.PollMinutes = Minutes("check_every_minutes", 5, 1, 120);
                return null;
            case TriggerKind.Email:
                if (await NeedsGoogle() is { } noGmail) return noGmail;
                r.Url = Text("search") ?? "";
                r.PollMinutes = Minutes("check_every_minutes", 15, 5, 1440);
                return null;
            case TriggerKind.Calendar:
                if (await NeedsGoogle() is { } noGoogleCalendar) return noGoogleCalendar;
                r.LeadMinutes = Minutes("minutes_before", 15, 1, 1440);
                r.PollMinutes = Minutes("check_every_minutes", 5, 1, 120);
                return null;
            case TriggerKind.Feed or TriggerKind.PageChange:
                if (!IsWebAddress(Text("url"))) return "Give url: the full web address (https://…) of the " + (r.Trigger == TriggerKind.Feed ? "feed." : "page.");
                r.Url = Text("url")!;
                r.PollMinutes = Minutes("check_every_minutes", r.Trigger == TriggerKind.Feed ? 30 : 60, 5, 1440);
                return null;
            case TriggerKind.Sheet:
                if (await NeedsGoogle() is { } noSheets) return noSheets;
                if (Text("url") is not { } sheet) return "Give url: the spreadsheet's URL, ID or name.";
                r.Url = sheet;
                r.SheetRange = Text("range") ?? "";
                r.PollMinutes = Minutes("check_every_minutes", 15, 5, 1440);
                return null;
            case TriggerKind.Folder:
                if (platform is not { CanUseComputer: true }) return platform?.ComputerProblem ?? "Watching folders works in the desktop app.";
                if (Text("folder") is not { } folder || !Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
                    return "Give folder: the full path of a folder that exists on this computer.";
                r.FolderPath = folder;
                r.FilePattern = Text("pattern") ?? "";
                return null;
            case TriggerKind.Webhook:
                return platform is { SupportsWebhooks: true } ? null : "Webhooks aren't available here.";
            default:
                return "That trigger can't be set up from chat.";
        }
    }

    /// <summary>The schedule from the arguments, or null when it's incomplete.</summary>
    public static (RoutineSchedule schedule, string time, DayOfWeek day, int minutes)? Parse(JsonObject args)
    {
        var schedule = (args.Str("schedule") ?? "").Trim().ToLowerInvariant().Replace(' ', '_') switch
        {
            "daily" or "every_day" => RoutineSchedule.Daily,
            "weekdays" => RoutineSchedule.Weekdays,
            "weekly" or "every_week" => RoutineSchedule.Weekly,
            "every_minutes" or "interval" => RoutineSchedule.EveryMinutes,
            _ => (RoutineSchedule?)null,
        };
        if (schedule is null) return null;
        if (schedule == RoutineSchedule.EveryMinutes)
            return args.Num("every_minutes") is { } m && m >= 5 ? (schedule.Value, "08:00", DayOfWeek.Sunday, (int)m) : null;

        if (!TimeOnly.TryParse(args.Str("time") ?? "", CultureInfo.InvariantCulture, out var t)) return null;
        var day = DayOfWeek.Sunday;
        if (schedule == RoutineSchedule.Weekly)
        {
            var d = (args.Str("day") ?? "").Trim();
            var found = Enum.GetValues<DayOfWeek>().Where(x => d.Length >= 3 && x.ToString().StartsWith(d[..3], StringComparison.OrdinalIgnoreCase)).ToList();
            if (found.Count != 1) return null;
            day = found[0];
        }
        return (schedule.Value, t.ToString("HH:mm", CultureInfo.InvariantCulture), day, 60);
    }
}

/// <summary>Lets a bot give the chat a clear name, or a better one when the topic becomes clear or changes.</summary>
public sealed class RenameChatTool(ConversationStore store) : ITool
{
    public string Name => "rename_chat";
    public string DisplayName => "Name this chat";
    public string Icon => "🏷️";
    public string Description =>
        "Give this chat a short, specific name (2-6 words, Title Case) so the user can find it later. Use it when the " +
        "chat's name is vague or wrong for what it has become, e.g. once a general question turns into a job search.";
    public JsonObject Parameters => Schema.Object(("title", "string", "The new name, e.g. Director-Level Job Search Phoenix", true));
    public bool RequiresApproval => false;

    public async Task<ToolResult> ExecuteAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        if (ChatService.Title(args.Str("title") ?? "") is not { } title) return ToolResult.Error("Give a 2-6 word title.");
        if (ctx.Conversation.Messages.LastOrDefault(m => m.Role == ChatRole.User)?.RoutineName is "Task" or "Heartbeat")
            return ToolResult.Error("This chat's name is set by Hearth.");
        ctx.Conversation.Title = title;
        await store.SaveAsync(ctx.Conversation);
        return new ToolResult($"Chat renamed to \"{title}\".");
    }
}
