using System.Globalization;
using System.Text.Json.Nodes;
using Hearth.Core.Llm;
using Hearth.Core.Models;

namespace Hearth.Core.Tools;

public sealed record ToolResult(
    string Text,
    IReadOnlyList<ImageAttachment>? Images = null,
    IReadOnlyList<SearchResult>? Sources = null,
    bool IsError = false,
    /// <summary>An image the model should see (e.g. a screenshot after a computer-use action).</summary>
    ImageAttachment? ModelImage = null)
{
    public static ToolResult Error(string message) => new(message, IsError: true);
}

public sealed class ToolContext
{
    public required Conversation Conversation { get; init; }
    public required ChatMessage Reply { get; init; }
    public required AppSettings Settings { get; init; }
    public required ILlmClient Client { get; init; }
    public required string Model { get; init; }
    /// <summary>The model server this reply runs on first (backups may take over if it can't be reached).</summary>
    public ProviderProfile? Server { get; init; }
    /// <summary>The bot replying, if this is a bot chat.</summary>
    public Bot? Bot { get; init; }
    /// <summary>Nesting depth of bot-to-bot calls (0 = answering the user).</summary>
    public int Depth { get; init; }
    /// <summary>No one is watching (routines): tools that need approval are declined, unless <see cref="ApprovalWait"/> is set.</summary>
    public bool Unattended { get; init; }
    /// <summary>Unattended, but the user can still say yes from the Inbox, a chat app or the phone: ask and wait this long.</summary>
    public TimeSpan? ApprovalWait { get; init; }
    /// <summary>Set once this run has read untrusted content (web, email…); see <see cref="Models.ContentTrust"/>.</summary>
    public string? TaintedBy { get; set; }
    public bool Tainted => TaintedBy is not null;
    /// <summary>The folder this run codes in (the chat's code session, or the replying bot's project folder).</summary>
    public CodeSession? Code { get; init; }
    /// <summary>The tools this run may use (so a script or helper can call them).</summary>
    public IReadOnlyDictionary<string, ITool> Tools { get; init; } = new Dictionary<string, ITool>();
    /// <summary>
    /// Tools the user chose "Allow for this request" for, so they run without asking until this reply ends. The value says
    /// whether that OK was given after the run read untrusted content; if not, reading such content later asks again.
    /// </summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, bool> AllowedThisRequest { get; } = new();
}

public interface ITool
{
    /// <summary>Function name the model calls ([a-zA-Z0-9_-], ≤ 64 chars).</summary>
    string Name { get; }
    string DisplayName { get; }
    string Icon { get; }
    string Description { get; }
    JsonObject Parameters { get; }
    /// <summary>True when the tool can change things or run code — the user is asked first.</summary>
    bool RequiresApproval { get; }
    Task<ToolResult> ExecuteAsync(JsonObject args, ToolContext ctx, CancellationToken ct);
}

/// <summary>A tool whose need for approval depends on who's calling (e.g. a bot's own sandbox vs. your screen).</summary>
public interface IContextualApproval
{
    bool RequiresApprovalFor(ToolContext ctx);
}

/// <summary>A tool that can turn a call down before the user is asked to approve it (e.g. a saved login kept for other bots).</summary>
public interface IPrecheck
{
    /// <returns>Why the call can't go ahead, or null.</returns>
    Task<string?> PrecheckAsync(JsonObject args, ToolContext ctx);
}

/// <summary>A tool that can show what it would change in a file before it runs (on the approval card).</summary>
public interface IChangePreview
{
    /// <returns>The changes, or null when there's nothing to show.</returns>
    Task<FileChanges?> PreviewAsync(JsonObject args, ToolContext ctx, CancellationToken ct);

    /// <summary>
    /// Arguments that make only the changes not in <paramref name="leftOut"/>, for a preview that's
    /// <see cref="FileChanges.Selectable"/>. Null when that can't be done. Throws InvalidOperationException when the file
    /// changed after the user reviewed it.
    /// </summary>
    Task<JsonObject?> NarrowAsync(JsonObject args, FileChanges changes, IReadOnlySet<int> leftOut, ToolContext ctx, CancellationToken ct) =>
        Task.FromResult<JsonObject?>(null);
}

/// <summary>Supplies the tools that are currently available (depends on settings and platform).</summary>
public interface IToolProvider
{
    Task<IReadOnlyList<ITool>> GetToolsAsync(AppSettings settings, CancellationToken ct);
}

public static class Schema
{
    public static JsonObject Object(params (string name, string type, string description, bool required)[] props)
    {
        var properties = new JsonObject();
        foreach (var p in props)
            properties[p.name] = new JsonObject { ["type"] = p.type, ["description"] = p.description };
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray(props.Where(p => p.required).Select(p => (JsonNode)JsonValue.Create(p.name)!).ToArray()),
        };
    }

    public static string? Str(this JsonObject args, string name) => args[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        var n => n.ToJsonString(),
    };

    public static double? Num(this JsonObject args, string name) => args[name] switch
    {
        JsonValue v when v.TryGetValue<double>(out var d) => d,
        JsonValue v when v.TryGetValue<string>(out var s) &&
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d2) => d2,
        // Values built in code (e.g. an int) rather than parsed from JSON.
        JsonValue v when double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d3) => d3,
        _ => null,
    };

    public static bool Bool(this JsonObject args, string name) => args[name] switch
    {
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Equals("true", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    public static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + $"\n…[truncated {text.Length - max} characters]";
}
