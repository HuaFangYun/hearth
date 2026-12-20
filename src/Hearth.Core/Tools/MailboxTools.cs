using System.Text;
using System.Text.Json.Nodes;
using Hearth.Core.Models;
using Hearth.Core.Services.Mail;

namespace Hearth.Core.Tools;

/// <summary>
/// Email and calendar from Outlook (classic) on this computer, searched in Hearth's local index (Connections →
/// Microsoft → Outlook on this PC). Read-only: nothing is sent, moved or changed in Outlook.
/// </summary>
public sealed class MailboxToolProvider(OutlookMailIndex index) : IToolProvider
{
    /// <summary>The calendar tools (the others are email).</summary>
    public static readonly HashSet<string> CalendarTools = ["mailbox_calendar", "mailbox_event", "mailbox_free_time"];

    public Task<IReadOnlyList<ITool>> GetToolsAsync(AppSettings settings, CancellationToken ct)
    {
        if (!settings.OutlookMail.Enabled || index.Problem() is not null) return Task.FromResult<IReadOnlyList<ITool>>([]);
        var scope = settings.OutlookMail.Folders == OutlookMailScope.AllMail ? "mail folders" : "Inbox and Sent Items";
        var days = settings.OutlookMail.Days;
        var window = days % 365 == 0 ? $"{days / 365} year{(days == 365 ? "" : "s")}" : $"{days} days";
        List<ITool> tools = [new MailboxSearchTool(index, scope, window), new MailboxReadTool(index), new MailboxDraftTool(index)];
        if (settings.OutlookMail.Calendar) tools.AddRange([new MailboxCalendarTool(index), new MailboxEventTool(index), new MailboxFreeTimeTool(index)]);
        return Task.FromResult<IReadOnlyList<ITool>>(tools);
    }
}

public abstract class MailboxTool(OutlookMailIndex index) : ITool, IPermissionInfo
{
    protected OutlookMailIndex Index { get; } = index;
    public abstract string Name { get; }
    public abstract string DisplayName { get; }
    public abstract string Icon { get; }
    public abstract string Description { get; }
    public abstract JsonObject Parameters { get; }
    public virtual bool RequiresApproval => false;
    public string Area => "outlookpc";
    public string AreaTitle => "Outlook on this PC";
    public virtual bool IsWrite => false;
    protected abstract Task<ToolResult> RunAsync(JsonObject args, ToolContext ctx, CancellationToken ct);

    /// <summary>
    /// Outlook content stays on local models (Settings → Microsoft 365 and Outlook → Outlook on this PC → Only local models): refused for a bot on
    /// a cloud server, and a chat that gets some is marked so the rest of it stays local too (<see cref="OutlookPrivacy"/>).
    /// </summary>
    public async Task<ToolResult> ExecuteAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        if (OutlookPrivacy.Refusal(ctx.Settings, ctx.Server ?? ctx.Settings.ProviderFor(ctx.Bot)) is { } refusal)
            return ToolResult.Error(refusal);
        var result = await RunAsync(args, ctx, ct);
        if (!result.IsError) OutlookPrivacy.Mark(ctx.Settings, ctx.Conversation);
        return result;
    }

    protected static string When(DateTimeOffset d) => d.ToString(d.Year == DateTime.Now.Year ? "ddd MMM d, h:mm tt" : "ddd MMM d yyyy, h:mm tt");

    protected static string Short(string s, int max) => s.Length <= max ? s : s[..(max - 1)].TrimEnd(' ', ',', ';') + "…";

    /// <summary>One line per message: id, date, who, subject, where, and what's notable.</summary>
    protected static string Line(MailRecord m)
    {
        var sb = new StringBuilder($"[{m.Id}] {When(m.When)} · ");
        sb.Append(m.Sent ? $"to {Short(m.To, 80)}" : $"from {m.From}");
        sb.Append($" · \"{(m.Subject.Length == 0 ? "(no subject)" : m.Subject)}\" · {m.Folder}");
        if (m.Attachments.Count > 0) sb.Append($" · 📎{m.Attachments.Count}");
        if (m.Unread) sb.Append(" · unread");
        if (m.Importance == 2) sb.Append(" · high importance");
        return sb.ToString();
    }
}

public sealed class MailboxSearchTool(OutlookMailIndex index, string scope, string window) : MailboxTool(index)
{
    public override string Name => "mailbox_search";
    public override string DisplayName => "Search Outlook (this PC)";
    public override string Icon => "📨";
    public override string Description =>
        $"Search the user's email from Outlook (classic) on this computer: Hearth's local copy of their {scope} from the last {window}. " +
        "Words match the subject, people, text and attachment names (every word first, then any). The query can also use " +
        "from:, to:, subject:, folder:, after:YYYY-MM-DD, before:YYYY-MM-DD, is:unread, has:attachment and in:sent. " +
        "No query: the newest email received. Returns the date, sender, subject, folder and an id for mailbox_read.";
    public override JsonObject Parameters => Schema.Object(
        ("query", "string", "Words to find, e.g. \"fixture schedule from:anna after:2026-11-01\" (optional)", false),
        ("from", "string", "Sender's name or address (optional)", false),
        ("to", "string", "Recipient's name or address (optional)", false),
        ("after", "string", "On or after this date, e.g. 2026-11-01 (optional)", false),
        ("before", "string", "Before this date (optional)", false),
        ("folder", "string", "Part of a folder name, e.g. Projects (optional)", false),
        ("unread_only", "boolean", "Only unread email (optional)", false),
        ("sent", "boolean", "true: only email the user sent; false: only email they received (optional)", false),
        ("newest_first", "boolean", "Sort by date instead of best match (optional)", false),
        ("max", "integer", "Up to 25 (default 10)", false));

    protected override async Task<ToolResult> RunAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var q = MailQuery.Parse(args.Str("query"));
        if (args.Str("from") is { Length: > 0 } from) q.From = from;
        if (args.Str("to") is { Length: > 0 } to) q.To = to;
        if (args.Str("folder") is { Length: > 0 } folder) q.Folder = folder;
        if (args.Str("after") is { Length: > 0 } after)
            q.After = MailQuery.Date(after) ?? throw new InvalidOperationException($"Couldn't read the date \"{after}\". Use YYYY-MM-DD.");
        if (args.Str("before") is { Length: > 0 } before)
            q.Before = MailQuery.Date(before) ?? throw new InvalidOperationException($"Couldn't read the date \"{before}\". Use YYYY-MM-DD.");
        if (args.Bool("unread_only")) q.UnreadOnly = true;
        if (args["sent"] is not null) q.Sent = args.Bool("sent");
        if (args.Bool("newest_first")) q.Newest = true;
        q.Max = Math.Clamp((int)(args.Num("max") ?? 10), 1, 25);
        if (q.IsEmpty) q.Sent = false; // the newest email received

        // New mail since the last check (Outlook open): a few seconds at most, so the answer includes what just arrived.
        await Index.RefreshAsync(TimeSpan.FromSeconds(15), ct);
        var hits = await Index.SearchAsync(q, ct);
        var status = await Index.StatusAsync();
        var asOf = status.LastSync is { } t ? $"(Index last updated {When(t)}.)" : "";
        if (status.Messages == 0)
            return new ToolResult(Index.Syncing
                ? "Hearth is still indexing the user's Outlook email for the first time. Try again in a minute."
                : "No Outlook email is indexed yet. The user can open Outlook (classic) and click Index now under Settings → Microsoft 365 and Outlook.");
        if (hits.Count == 0) return new ToolResult($"No email matches. {asOf}".Trim());
        var sb = new StringBuilder($"{hits.Count} email{(hits.Count == 1 ? "" : "s")}{(q.Newest || string.IsNullOrWhiteSpace(q.Words) ? ", newest first" : ", best match first")}:\n");
        foreach (var h in hits) sb.Append(Line(h.Mail)).Append("\n    ").Append(h.Snippet).Append('\n');
        if (asOf.Length > 0) sb.Append(asOf);
        return new ToolResult(sb.ToString().TrimEnd());
    }
}

public sealed class MailboxReadTool(OutlookMailIndex index) : MailboxTool(index)
{
    public override string Name => "mailbox_read";
    public override string DisplayName => "Read Outlook email (this PC)";
    public override string Icon => "📩";
    public override string Description =>
        "Read an email from Outlook (classic) on this computer by its id (from mailbox_search): sender, recipients, date, " +
        "attachment names and the full text. thread: true reads the whole conversation, oldest first.";
    public override JsonObject Parameters => Schema.Object(
        ("id", "integer", "The email's id from mailbox_search", true),
        ("thread", "boolean", "Read every message in its conversation (optional)", false));

    protected override async Task<ToolResult> RunAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var raw = args.Str("id") ?? args.Num("id")?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (raw?.Trim().Trim('[', ']').StartsWith('e') == true)
            return ToolResult.Error("That's a calendar event's id: read it with mailbox_event.");
        if (!long.TryParse(raw?.Trim().Trim('[', ']'), out var id))
            return ToolResult.Error("Give the email's id (the number in brackets from mailbox_search).");
        if (await Index.GetAsync(id) is not { } mail)
            return ToolResult.Error($"No email with id {id}. It may have been deleted or moved; search again with mailbox_search.");

        if (!args.Bool("thread")) return new ToolResult(Schema.Truncate(Full(mail), 20_000));
        var thread = await Index.ThreadAsync(mail);
        var sb = new StringBuilder($"Conversation \"{MailText.Topic(mail.Subject)}\": {thread.Count} message{(thread.Count == 1 ? "" : "s")} indexed, oldest first.\n");
        foreach (var m in thread)
        {
            sb.Append("\n---\n").Append(Line(m)).Append('\n');
            if (m.Protected) sb.Append("(Encrypted or rights-protected: open it in Outlook to read it.)\n");
            else sb.Append(Short(MailText.Split(m.Body).own, 4_000)).Append('\n');
        }
        return new ToolResult(Schema.Truncate(sb.ToString().TrimEnd(), 30_000));
    }

    /// <summary>The whole email as the bot reads it (also what the "new Outlook mail" trigger passes on).</summary>
    internal static string Full(MailRecord m)
    {
        var sb = new StringBuilder();
        sb.Append($"From: {m.From}\n");
        if (m.To.Length > 0) sb.Append($"To: {Short(m.To, 600)}\n");
        if (m.Cc.Length > 0) sb.Append($"Cc: {Short(m.Cc, 600)}\n");
        sb.Append($"Date: {m.When:dddd, MMMM d, yyyy h:mm tt}\n");
        sb.Append($"Subject: {(m.Subject.Length == 0 ? "(no subject)" : m.Subject)}\n");
        sb.Append($"Folder: {m.Folder}{(m.Unread ? " (unread)" : "")}\n");
        if (m.Importance == 2) sb.Append("Importance: high\n");
        if (m.Categories.Length > 0) sb.Append($"Categories: {m.Categories}\n");
        if (m.Labels.Length > 0) sb.Append($"Sensitivity label: {m.Labels}\n");
        if (m.Attachments.Count > 0) sb.Append($"Attachments (names only): {string.Join(", ", m.Attachments)}\n");
        sb.Append('\n');
        sb.Append(m.Protected ? "(This message is encrypted or rights-protected, so Hearth didn't copy its text. Open it in Outlook to read it.)"
            : m.Body.Length == 0 ? "(No text.)" : m.Body);
        return sb.ToString();
    }
}

/// <summary>
/// Saves a reply or a new email in Outlook's Drafts folder for the user to send. The only thing Hearth writes to
/// Outlook; it asks every time (no "always allow") and never sends.
/// </summary>
public sealed class MailboxDraftTool(OutlookMailIndex index) : MailboxTool(index)
{
    public override string Name => "mailbox_draft";
    public override string DisplayName => "Save Outlook draft (this PC)";
    public override string Icon => "📝";
    public override string Description =>
        "Save an email in the user's Drafts folder in Outlook (classic) on this computer, for the user to review and send " +
        "from Outlook. With reply_to (an id from mailbox_search) it's a reply in that email's thread, with Outlook's RE: " +
        "subject, recipients and the quoted message. Never sends. Outlook must be open. The user approves each draft.";
    public override JsonObject Parameters => Schema.Object(
        ("body", "string", "The email text in the user's voice, plain text with blank lines between paragraphs", true),
        ("reply_to", "integer", "The id of the email to reply to, from mailbox_search", false),
        ("reply_all", "boolean", "With reply_to: reply to everyone on it (default: only the sender)", false),
        ("to", "string", "For a new email, who it's to (addresses separated by ;); with reply_to, people to add", false),
        ("cc", "string", "People to copy (addresses separated by ;)", false),
        ("subject", "string", "For a new email (a reply keeps Outlook's RE: subject)", false));
    public override bool RequiresApproval => true;
    public override bool IsWrite => true;

    protected override async Task<ToolResult> RunAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        if (Index.Problem() is { } problem) return ToolResult.Error(problem);
        var body = args.Str("body")?.Trim();
        if (string.IsNullOrEmpty(body)) return ToolResult.Error("Write the email in body.");
        var draft = new OutlookDraft(body, args.Str("subject")?.Trim(), args.Str("to")?.Trim(), args.Str("cc")?.Trim(),
            ReplyAll: args.Bool("reply_all"));
        var raw = args["reply_to"]?.ToString().Trim().Trim('[', ']');
        if (!string.IsNullOrEmpty(raw))
        {
            if (!long.TryParse(raw, out var id)) return ToolResult.Error("reply_to takes the email's id (the number in brackets from mailbox_search).");
            if (await Index.LocateAsync(id) is not { } where)
                return ToolResult.Error($"No email with id {id}. It may have been deleted or moved; search again with mailbox_search.");
            draft = draft with { ReplyToEntryId = where.EntryId, ReplyToStoreId = where.StoreId };
        }
        else if (string.IsNullOrWhiteSpace(draft.Subject))
            return ToolResult.Error("A new email needs a subject (or give reply_to to answer an email).");

        try
        {
            var saved = await Index.SaveDraftAsync(draft, ct);
            var to = saved.To.Length == 0 ? "no recipients yet" : $"to {saved.To}";
            var cc = saved.Cc.Length == 0 ? "" : $", cc {saved.Cc}";
            return new ToolResult($"Saved in Outlook Drafts, not sent: \"{saved.Subject}\" {to}{cc}. The user can review and send it from Outlook.");
        }
        catch (Exception ex) when (ex is OutlookDraftException or OutlookUnavailableException)
        {
            return ToolResult.Error(ex.Message);
        }
    }
}

public sealed partial class MailboxCalendarTool(OutlookMailIndex index) : MailboxTool(index)
{
    public override string Name => "mailbox_calendar";
    public override string DisplayName => "Outlook calendar (this PC)";
    public override string Icon => "📅";
    public override string Description =>
        "The user's calendar from Outlook (classic) on this computer: Hearth's local copy, from " +
        $"{OutlookMailIndex.CalendarDaysBack} days ago to {OutlookMailIndex.CalendarDaysAhead} days ahead, with each occurrence of a " +
        "recurring meeting listed. Lists events in a date range (default: today and the next 6 days), or only those whose " +
        "subject, location, people or notes have the given words. Returns the time, subject, location, organizer, the user's " +
        "answer and an id for mailbox_event. Read-only.";
    public override JsonObject Parameters => Schema.Object(
        ("from", "string", "Start, e.g. 2026-12-01 or 2026-12-01 13:00 (default: today)", false),
        ("to", "string", "End; a date alone means through that day (default: 7 days after the start)", false),
        ("query", "string", "Words the event must have, e.g. budget or a person's name (optional)", false),
        ("max", "integer", "Up to 100 (default 40)", false));

    protected override async Task<ToolResult> RunAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var (from, to, error) = Range(args.Str("from"), args.Str("to"));
        if (error is not null) return ToolResult.Error(error);
        await Index.RefreshCalendarAsync(TimeSpan.FromSeconds(15), ct);
        var status = await Index.StatusAsync();
        if (status.CalendarSync is null)
            return new ToolResult(status.CalendarError ?? (Index.Syncing
                ? "Hearth is still reading the user's Outlook calendar. Try again in a minute."
                : "The Outlook calendar isn't indexed yet. The user can open Outlook (classic) and click Index now under Settings → Microsoft 365 and Outlook."));

        var events = await Index.EventsAsync(from, to, args.Str("query"), Math.Clamp((int)(args.Num("max") ?? 40), 1, 100), ct);
        var range = $"{CalendarText.Day(from)} to {CalendarText.Day(to.AddSeconds(-1))}";
        var sb = new StringBuilder();
        if (events.Count == 0) sb.Append($"No events from {range}{(string.IsNullOrWhiteSpace(args.Str("query")) ? "" : " with those words")}.\n");
        else
        {
            sb.Append($"{events.Count} event{(events.Count == 1 ? "" : "s")} from {range} (times are {CalendarText.Zone}):\n");
            foreach (var e in events) sb.Append(CalendarText.Line(e)).Append('\n');
        }
        var kept = DateTimeOffset.Now.Date;
        if (from < kept.AddDays(-OutlookMailIndex.CalendarDaysBack) || to > kept.AddDays(OutlookMailIndex.CalendarDaysAhead + 1))
            sb.Append($"(Hearth keeps the calendar from {OutlookMailIndex.CalendarDaysBack} days ago to {OutlookMailIndex.CalendarDaysAhead} days ahead; for other dates, check Outlook.)\n");
        sb.Append($"(Calendar last read {When(status.CalendarSync.Value)}.)");
        return new ToolResult(sb.ToString());
    }

    /// <summary>The range asked for: from (default today) to (default a week later; a date alone runs through that day).</summary>
    internal static (DateTimeOffset from, DateTimeOffset to, string? error) Range(string? fromText, string? toText)
    {
        var from = new DateTimeOffset(DateTime.Today);
        if (!string.IsNullOrWhiteSpace(fromText))
        {
            if (MailQuery.Date(fromText) is not { } f) return (default, default, $"Couldn't read the date \"{fromText}\". Use YYYY-MM-DD.");
            from = f;
        }
        var to = from.AddDays(7);
        if (!string.IsNullOrWhiteSpace(toText))
        {
            if (MailQuery.Date(toText) is not { } t) return (default, default, $"Couldn't read the date \"{toText}\". Use YYYY-MM-DD.");
            to = DateOnly().IsMatch(toText.Trim()) ? t.AddDays(1) : t;
        }
        if (to <= from) to = from.AddDays(1);
        return (from, to, null);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^\d{4}-\d{1,2}-\d{1,2}$")] private static partial System.Text.RegularExpressions.Regex DateOnly();
}

public sealed class MailboxEventTool(OutlookMailIndex index) : MailboxTool(index)
{
    public override string Name => "mailbox_event";
    public override string DisplayName => "Read Outlook event (this PC)";
    public override string Icon => "📅";
    public override string Description =>
        "Read one event from the user's Outlook (classic) calendar on this computer by its id (e12, from mailbox_calendar): " +
        "time, location, organizer, attendees, the user's answer and the notes. Join links and passcodes aren't kept. To prep " +
        "a meeting, also search mailbox_search for its subject and the people in it.";
    public override JsonObject Parameters => Schema.Object(("id", "string", "The event's id from mailbox_calendar, e.g. e12", true));

    protected override async Task<ToolResult> RunAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var raw = (args.Str("id") ?? args.Num("id")?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "").Trim().Trim('[', ']');
        if (!long.TryParse(raw.TrimStart('e', 'E'), out var id))
            return ToolResult.Error("Give the event's id (like e12, from mailbox_calendar).");
        if (await Index.GetEventAsync(id) is not { } e)
            return ToolResult.Error($"No event with id e{id}. It may have been changed or deleted; look again with mailbox_calendar.");
        return new ToolResult(CalendarText.Full(e));
    }
}

public sealed class MailboxFreeTimeTool(OutlookMailIndex index) : MailboxTool(index)
{
    public override string Name => "mailbox_free_time";
    public override string DisplayName => "Find free time (Outlook on this PC)";
    public override string Icon => "🕒";
    public override string Description =>
        "Find open time in the user's Outlook (classic) calendar on this computer: slots of at least the given length in " +
        "working hours (09:00–17:00 on weekdays unless told otherwise). Events shown as free or working elsewhere, declined " +
        "and canceled ones don't count; tentative ones do. Only the user's own calendar: it can't see other people's.";
    public override JsonObject Parameters => FreeTimeTools.Parameters;

    protected override async Task<ToolResult> RunAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var (from, to, minutes) = FreeTimeTools.Range(args, MailQuery.Date);
        await Index.RefreshCalendarAsync(TimeSpan.FromSeconds(15), ct);
        var status = await Index.StatusAsync();
        if (status.CalendarSync is null)
            return new ToolResult(status.CalendarError ?? "The Outlook calendar isn't indexed yet. The user can open Outlook (classic) and click Index now under Settings → Microsoft 365 and Outlook.");
        var busy = (await Index.EventsAsync(from, to, null, 500, ct)).Where(CalendarText.Blocks).Select(e => (e.Start, e.End));
        return new ToolResult(FreeTimeTools.Answer(args, busy, from, to, minutes));
    }
}
