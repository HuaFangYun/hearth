using System.Text;

namespace Hearth.Core.Services.Mail;

/// <summary>Calendar events from Outlook on this PC, written out for bots (tools and the "event coming up" trigger).</summary>
public static class CalendarText
{
    /// <summary>The time zone the times are in, as Windows names it.</summary>
    public static string Zone => TimeZoneInfo.Local.Id;

    public static string Day(DateTimeOffset d) => d.ToString(d.Year == DateTime.Now.Year ? "ddd MMM d" : "ddd MMM d yyyy");

    /// <summary>"Mon Dec 1, 2:00 PM–3:00 PM", or "Tue Dec 2 (all day)".</summary>
    public static string When(EventRecord e)
    {
        if (e.AllDay)
        {
            var last = e.End > e.Start ? e.End.AddDays(-1) : e.Start; // an all-day event ends at the next midnight
            return last.Date > e.Start.Date ? $"{Day(e.Start)} – {Day(last)} (all day)" : $"{Day(e.Start)} (all day)";
        }
        return e.End.Date == e.Start.Date
            ? $"{Day(e.Start)}, {e.Start:h:mm tt}–{e.End:h:mm tt}"
            : $"{Day(e.Start)}, {e.Start:h:mm tt} – {Day(e.End)}, {e.End:h:mm tt}";
    }

    public static string ShowAs(int busy) => busy switch
    {
        0 => "free", 1 => "tentative", 3 => "out of office", 4 => "working elsewhere", _ => "busy",
    };

    /// <summary>The user's answer to a meeting, or null for their own appointments.</summary>
    public static string? Answer(EventRecord e) => !e.Meeting ? null : e.Response switch
    {
        1 => "you organized it", 2 => "you said tentative", 3 => "you accepted", 4 => "you declined", 5 => "you haven't answered",
        _ => null,
    };

    /// <summary>Counts as busy for free time: not canceled or declined, and shown as tentative, busy or out of office.</summary>
    public static bool Blocks(EventRecord e) => !e.Cancelled && e.Response != 4 && e.Busy is 1 or 2 or 3;

    public static IReadOnlyList<string> Names(string attendees) =>
        attendees.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>One line per event: id, time, subject, place, and what's notable.</summary>
    public static string Line(EventRecord e)
    {
        var sb = new StringBuilder($"[e{e.Id}] {When(e)} · \"{(e.Subject.Length == 0 ? "(no subject)" : e.Subject)}\"");
        if (e.Cancelled) sb.Append(" · CANCELED");
        if (e.Location.Length > 0) sb.Append($" · {Short(e.Location, 80)}");
        if (e.Online) sb.Append(" · online");
        if (e.Meeting && e.Response != 1 && e.Organizer.Length > 0) sb.Append($" · organizer {e.Organizer}");
        if (Answer(e) is { } answer) sb.Append($" · {answer}");
        var people = Names(e.Required).Count + Names(e.Optional).Count;
        if (people > 1) sb.Append($" · {people} people");
        if (e.Busy != 2 && !e.Cancelled) sb.Append($" · shows as {ShowAs(e.Busy)}");
        if (e.Recurring) sb.Append(" · recurring");
        if (e.Private) sb.Append(" · private");
        return sb.ToString();
    }

    /// <summary>Everything about one event, notes last.</summary>
    public static string Full(EventRecord e, int maxNotes = 10_000)
    {
        var sb = new StringBuilder();
        sb.Append($"Subject: {(e.Subject.Length == 0 ? "(no subject)" : e.Subject)}{(e.Cancelled ? " (CANCELED)" : "")}\n");
        sb.Append($"When: {When(e)} ({Zone})\n");
        if (e.Location.Length > 0) sb.Append($"Location: {e.Location}\n");
        if (e.Online) sb.Append("Online meeting: yes (join from Outlook; Hearth doesn't keep join links or passcodes)\n");
        if (e.Meeting && e.Organizer.Length > 0) sb.Append($"Organizer: {e.Organizer}\n");
        if (e.Required.Length > 0) sb.Append($"Required: {Short(e.Required, 1_500)}\n");
        if (e.Optional.Length > 0) sb.Append($"Optional: {Short(e.Optional, 1_000)}\n");
        if (Answer(e) is { } answer) sb.Append($"Your answer: {answer}\n");
        sb.Append($"Shows as: {ShowAs(e.Busy)}\n");
        if (e.Recurring) sb.Append("Recurring: yes (this is one occurrence)\n");
        if (e.Categories.Length > 0) sb.Append($"Categories: {e.Categories}\n");
        if (e.Private) sb.Append("Private: yes\n");
        sb.Append('\n').Append(e.Body.Length == 0 ? "(No notes.)" : "Notes:\n" + Short(e.Body, maxNotes));
        return sb.ToString();
    }

    private static string Short(string s, int max) => s.Length <= max ? s : s[..(max - 1)].TrimEnd(' ', ',', ';') + "…";
}
