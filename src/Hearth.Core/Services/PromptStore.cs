using System.Globalization;
using System.Text.RegularExpressions;

namespace Hearth.Core.Services;

/// <summary>A saved prompt: text you reuse, put in the message box by typing "/" and its command.</summary>
public sealed class SavedPrompt
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>What you type after "/", e.g. "summarize" (lowercase letters, digits and dashes).</summary>
    public string Command { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>The text. {{blanks}} are filled in after it's inserted (Tab moves to the next one).</summary>
    public string Text { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
}

/// <summary>The saved prompt library (prompts.json).</summary>
public sealed partial class PromptStore(IAppPaths paths)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private List<SavedPrompt>? _cache;
    private string FilePath => Path.Combine(paths.DataDirectory, "prompts.json");

    public event Action? Changed;

    /// <summary>Examples offered on an empty library.</summary>
    public static SavedPrompt[] Examples() =>
    [
        new() { Command = "summarize", Title = "Summarize", Text = "Summarize this in {{how many}} bullet points, then list any decisions and action items:\n\n{{text}}" },
        new() { Command = "reply", Title = "Draft a reply", Text = "Draft a short, friendly reply to this message. Say {{what I want to say}}.\n\n{{message}}" },
        new() { Command = "explain", Title = "Explain simply", Text = "Explain {{topic}} in plain words, as if to a smart 12-year-old. Use one everyday example." },
        new() { Command = "proofread", Title = "Proofread", Text = "Fix spelling, grammar and clarity in this text. Keep my voice, and list what you changed:\n\n{{text}}" },
    ];

    public async Task<List<SavedPrompt>> ListAsync()
    {
        await _lock.WaitAsync();
        try { return (await LoadAsync()).OrderBy(p => p.Command, StringComparer.Ordinal).ToList(); }
        finally { _lock.Release(); }
    }

    /// <summary>Adds or updates a prompt. Returns a problem to show, or null when saved.</summary>
    public async Task<string?> SaveAsync(SavedPrompt prompt)
    {
        var command = Slug(prompt.Command);
        var title = prompt.Title.Trim();
        var text = prompt.Text.Trim();
        if (command.Length == 0) return "Give it a command, like summarize.";
        if (text.Length == 0) return "Write the prompt's text.";
        await _lock.WaitAsync();
        try
        {
            var list = await LoadAsync();
            if (list.Any(p => p.Command == command && p.Id != prompt.Id)) return $"/{command} is already used by another prompt.";
            list.RemoveAll(p => p.Id == prompt.Id);
            list.Add(new SavedPrompt { Id = prompt.Id, Command = command, Title = title.Length > 0 ? title : command, Text = text });
            await Json.WriteAtomicAsync(FilePath, list);
        }
        finally { _lock.Release(); }
        Changed?.Invoke();
        return null;
    }

    public async Task DeleteAsync(string id)
    {
        await _lock.WaitAsync();
        try
        {
            var list = await LoadAsync();
            if (list.RemoveAll(p => p.Id == id) == 0) return;
            await Json.WriteAtomicAsync(FilePath, list);
        }
        finally { _lock.Release(); }
        Changed?.Invoke();
    }

    private async Task<List<SavedPrompt>> LoadAsync() => _cache ??= await Json.ReadAsync<List<SavedPrompt>>(FilePath) ?? [];

    /// <summary>"Draft Reply!" becomes "draft-reply".</summary>
    public static string Slug(string command) =>
        SlugJunk().Replace(command.Trim().TrimStart('/').ToLowerInvariant().Replace(' ', '-'), "").Trim('-');

    /// <summary>
    /// The text with the blanks that fill themselves in: {{date}}, {{time}} and {{weekday}} (also Open WebUI's
    /// {{CURRENT_DATE}}, {{CURRENT_TIME}} and {{CURRENT_WEEKDAY}}). Other blanks are left for the user.
    /// </summary>
    public static string Fill(string text, DateTimeOffset now)
    {
        var us = CultureInfo.GetCultureInfo("en-US");
        return AutoBlank().Replace(text, m => m.Groups[1].Value.ToLowerInvariant() switch
        {
            "date" or "current_date" => now.ToString("dddd, MMMM d, yyyy", us),
            "time" or "current_time" => now.ToString("h:mm tt", us),
            "weekday" or "current_weekday" => now.ToString("dddd", us),
            _ => m.Value,
        });
    }

    [GeneratedRegex(@"[^a-z0-9-]")]
    private static partial Regex SlugJunk();

    [GeneratedRegex(@"\{\{\s*([A-Za-z_]+)\s*\}\}")]
    private static partial Regex AutoBlank();
}
