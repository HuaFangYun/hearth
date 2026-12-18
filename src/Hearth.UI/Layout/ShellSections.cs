using Microsoft.AspNetCore.Components;

namespace Hearth.UI.Layout;

public sealed record ShellSection(string Id, string Title, string Icon, string Href, string[] Routes);

/// <summary>The app's places, and which routes belong to each (so the rail and side panel follow the page).</summary>
public static class ShellSections
{
    public static readonly IReadOnlyList<ShellSection> All =
    [
        new("chats", "Chats", "message-circle", "", ["", "c", "bot"]),
        new("code", "Code", "terminal", "code", ["code"]),
        new("bots", "Bots", "bot", "bots", ["bots", "agents"]),
        new("workflows", "Workflows", "workflow", "workflows", ["workflows", "schedule"]),
        new("calendar", "Calendar", "calendar", "calendar", ["calendar"]),
        new("meetings", "Meetings", "mic", "meetings", ["meetings"]),
        new("inbox", "Inbox", "inbox", "inbox", ["inbox", "dashboard", "boards", "tasks"]),
        new("library", "Library", "library", "skills", ["skills", "prompts", "documents", "memory", "files", "teach", "learned"]),
        new("settings", "Settings", "settings", "settings", ["settings", "connections", "permissions", "tools", "computer", "backup", "usage"]),
    ];

    public static string Current(NavigationManager nav)
    {
        var path = nav.ToBaseRelativePath(nav.Uri).Split('?', '#')[0];
        var first = path.Split('/', 2)[0];
        return All.FirstOrDefault(s => s.Routes.Contains(first))?.Id ?? "chats";
    }
}
