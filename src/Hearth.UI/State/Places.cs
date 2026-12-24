namespace Hearth.UI.State;

/// <summary>A page or settings group, for the Settings list and for search.</summary>
/// <param name="Id">For settings groups on the main Settings page, its tab (settings?tab=Id); otherwise a short key.</param>
/// <param name="Words">Other words people might search for.</param>
public sealed record Place(string Id, string Title, string Icon, string Href, string Group, string Words = "");

/// <summary>Every place in the app: the pages, and the settings groups shown as one list under Settings.</summary>
public static class Places
{
    /// <summary>
    /// The settings groups, in the order the Settings list shows them under its headings. Groups whose Href starts with
    /// "settings?tab=" are parts of the main Settings page; the rest are pages of their own.
    /// </summary>
    public static readonly IReadOnlyList<Place> Settings =
    [
        new("models", "Models", "server", "settings?tab=models", "Models and tools", "model servers ollama lm studio openai claude api keys backup servers generation temperature personality soul"),
        new("web", "Web and images", "globe", "settings?tab=web", "Models and tools", "web search deepsearch searxng images image generation comfyui"),
        new("tools", "Tools and MCP", "plug", "tools", "Models and tools", "tools mcp servers integrations built-in tools"),
        new("permissions", "Permissions", "shield", "permissions", "Models and tools", "permissions approvals allow ask what bots did audit"),
        new("computer", "Computer", "monitor", "computer", "Models and tools", "bot computer browser computer use saved logins workspace ssh"),
        new("phone", "Phone and remote access", "laptop", "connections?tab=phone", "Connections", "phone app pair qr remote access tunnel away from home calls twilio"),
        new("chat", "Chat apps", "message-circle", "connections?tab=chat", "Connections", "telegram discord slack signal imessage"),
        new("google", "Google", "calendar", "connections?tab=google", "Connections", "google sheets gmail calendar docs drive contacts"),
        new("microsoft", "Microsoft 365 and Outlook", "mail", "connections?tab=microsoft", "Connections", "microsoft 365 outlook classic onedrive"),
        new("email", "Email", "mail", "connections?tab=email", "Connections", "email imap smtp inbox"),
        new("more", "API and webhooks", "link", "connections?tab=more", "Connections", "api key openai compatible endpoint webhooks"),
        new("notifications", "Notifications", "bell", "settings?tab=notifications", "Everyday", "notifications alerts bell quiet hours daily summary phone ntfy tray"),
        new("daily", "Daily", "clock", "settings?tab=daily", "Everyday", "daily brief morning briefing check-ins self-check nightly"),
        new("voice", "Voice", "mic", "settings?tab=voice", "Everyday", "voice speech dictation read aloud transcription kokoro"),
        new("notes", "Notes and meetings", "book-open", "settings?tab=notes", "Everyday", "notes obsidian meetings recording transcripts"),
        new("appearance", "Appearance", "palette", "settings?tab=appearance", "Everyday", "appearance theme dark light color accent font marking banner cui"),
        new("desktop", "Desktop app", "laptop", "settings?tab=desktop", "Everyday", "desktop app tray start at sign-in alerts shortcut ask about your screen dock top of screen bar notifications"),
        new("data", "Data", "hard-drive-download", "settings?tab=data", "Data and account", "data delete chats export folder"),
        new("backup", "Backup and restore", "archive-restore", "backup", "Data and account", "backup restore daily copies"),
        new("usage", "Usage and cost", "chart-bar", "usage", "Data and account", "usage cost tokens spending models bots"),
        new("accounts", "Accounts", "users", "settings?tab=accounts", "Data and account", "accounts people sign in users family"),
        new("about", "About and updates", "info", "settings?tab=about", "Data and account", "about version updates install release"),
    ];

    /// <summary>The settings group a page address belongs to (settings and connections tell theirs apart by ?tab=).</summary>
    public static Place? SettingsAt(string relativeUri)
    {
        var rel = relativeUri.Split('#')[0];
        var path = rel.Split('?')[0].TrimEnd('/');
        var tab = rel.Contains("tab=") ? rel[(rel.IndexOf("tab=", StringComparison.Ordinal) + 4)..].Split('&')[0] : null;
        if (path == "settings") return Settings.FirstOrDefault(p => p.Href == $"settings?tab={tab ?? "models"}") ?? Settings[0];
        if (path == "connections") return Settings.FirstOrDefault(p => p.Href == $"connections?tab={tab ?? "phone"}") ?? Settings.First(p => p.Id == "phone");
        return Settings.FirstOrDefault(p => p.Href == path);
    }

    /// <summary>The pages outside Settings.</summary>
    public static readonly IReadOnlyList<Place> Pages =
    [
        new("chats", "Chats", "message-circle", "", "Chats", "home new chat conversations"),
        new("code", "Code", "terminal", "code", "Chats", "code sessions projects coding"),
        new("bots", "Bots", "bot", "bots", "Bots", "bots team group chats"),
        new("agents", "Other agents", "terminal", "agents", "Bots", "coding agents claude code codex other computers"),
        new("workflows", "Workflows", "workflow", "workflows", "Workflows", "workflows automations routines"),
        new("schedule", "Schedule", "calendar-clock", "schedule", "Workflows", "schedule calendar routines week planned"),
        new("calendar", "Calendar", "calendar", "calendar", "Calendar", "calendar outlook week events"),
        new("meetings", "Meetings", "mic", "meetings", "Calendar", "meetings recordings transcripts notes"),
        new("inbox", "Inbox", "inbox", "inbox", "Inbox", "inbox overview needs you today approvals"),
        new("boards", "Dashboards", "gauge", "boards", "Inbox", "dashboards boards charts tiles"),
        new("tasks", "Tasks", "target", "tasks", "Inbox", "tasks long jobs goals"),
        new("skills", "Skills", "zap", "skills", "Library", "skills catalog how-to"),
        new("prompts", "Saved prompts", "bookmark", "prompts", "Library", "saved prompts templates"),
        new("files", "Files", "folder", "files", "Library", "files workspace downloads images"),
        new("documents", "Documents", "file-text", "documents", "Library", "documents library linked folders search"),
        new("memory", "Memory", "brain", "memory", "Library", "memory profile people what hearth knows"),
        new("teach", "Teach Hearth", "lightbulb", "teach", "Library", "teach hearth habits show it"),
        new("learned", "What Hearth learned", "sparkles", "learned", "Library", "learned weekly recap"),
    ];

    /// <summary>Whether every word of the query is in the place's title, group or words.</summary>
    public static bool Matches(Place p, string[] words)
    {
        var text = $"{p.Title} {p.Group} {p.Words}".ToLowerInvariant();
        return words.All(text.Contains);
    }

    public static string[] Words(string query) =>
        query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
