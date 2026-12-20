using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Hearth.Core.Llm;
using Hearth.Core.Models;
using Hearth.Core.Services.Mail;
using Hearth.Core.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace Hearth.Core.Services;

/// <summary>What a dashboard tile shows.</summary>
public enum WidgetKind { Number, Chart, Table, List, Text }

/// <summary>A dashboard a bot built: tiles of numbers, charts, tables, lists and notes, kept up to date by the bot.</summary>
public sealed class Board
{
    public const int MaxBoards = 50, MaxWidgets = 24;

    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "New dashboard";
    public string Description { get; set; } = "";
    public List<BoardWidget> Widgets { get; set; } = [];
    /// <summary>The bot that keeps it up to date (null: Hearth itself).</summary>
    public string? BotId { get; set; }
    /// <summary>What the bot does to bring it up to date, with its tools.</summary>
    public string RefreshPrompt { get; set; } = "";
    /// <summary>How often it's brought up to date: 0 only when asked.</summary>
    public int RefreshHours { get; set; }
    public DateTimeOffset? LastRefreshed { get; set; }
    /// <summary>Why the last update failed, if it did.</summary>
    public string? LastProblem { get; set; }
    /// <summary>
    /// Written by work that held Outlook content or a picture of the screen: its updates stay on local models, and other
    /// chats read it only on local models.
    /// </summary>
    public PrivateContent Private { get; set; }
    public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.Now;

    /// <summary>The behind-the-scenes chat its updates run in.</summary>
    public string ChatId => "board-" + Id;

    public bool RefreshDue(DateTimeOffset now) =>
        RefreshHours > 0 && RefreshPrompt.Trim().Length > 0 && (LastRefreshed is null || now - LastRefreshed >= TimeSpan.FromHours(RefreshHours));
}

public sealed class BoardWidget
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = "";
    public WidgetKind Kind { get; set; }
    /// <summary>Number: the figure as shown ("42", "$1.2M", "87%").</summary>
    public string? Value { get; set; }
    /// <summary>Number: a line under it ("+5% on last week"). Text: the note, in Markdown.</summary>
    public string? Note { get; set; }
    /// <summary>Number: "up", "down" or null.</summary>
    public string? Trend { get; set; }
    /// <summary>Chart: bar, line or pie.</summary>
    public string ChartType { get; set; } = "bar";
    public List<string> Labels { get; set; } = [];
    public List<WidgetSeries> Series { get; set; } = [];
    public List<string> Columns { get; set; } = [];
    public List<List<string>> Rows { get; set; } = [];
    public List<string> Items { get; set; } = [];
    /// <summary>How wide it is: 1 to 3 columns of the grid.</summary>
    public int Width { get; set; } = 1;
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.Now;
}

public sealed class WidgetSeries
{
    public string Name { get; set; } = "";
    public List<double> Values { get; set; } = [];
}

/// <summary>Dashboards (boards.json), and bringing them up to date on their schedule.</summary>
public sealed class BoardStore(IAppPaths paths, IServiceProvider services) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly HashSet<string> _refreshing = [];
    private List<Board>? _cache;
    private Timer? _timer;
    private string FilePath => Path.Combine(paths.DataDirectory, "boards.json");

    public event Action? Changed;

    public async Task<List<Board>> ListAsync()
    {
        await _lock.WaitAsync();
        try { return (await LoadAsync()).Select(Json.Clone).OrderBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); }
        finally { _lock.Release(); }
    }

    public async Task<Board?> GetAsync(string id) => (await ListAsync()).FirstOrDefault(b => b.Id == id);

    /// <summary>A dashboard by id or name.</summary>
    public async Task<Board?> FindAsync(string idOrName)
    {
        var q = idOrName.Trim();
        var all = await ListAsync();
        return all.FirstOrDefault(b => b.Id == q) ?? all.FirstOrDefault(b => b.Name.Equals(q, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Changes a dashboard (or adds it, when <paramref name="id"/> is null) and saves it. Returns the result.</summary>
    public async Task<Board> UpdateAsync(string? id, Action<Board> change)
    {
        Board board;
        await _lock.WaitAsync();
        try
        {
            var list = await LoadAsync();
            board = (id is null ? null : list.FirstOrDefault(b => b.Id == id)) ?? (id is null
                ? (list.Count >= Board.MaxBoards ? throw new InvalidOperationException($"There are already {Board.MaxBoards} dashboards. Delete one first.") : new Board())
                : throw new InvalidOperationException("That dashboard doesn't exist any more."));
            change(board);
            board.Updated = DateTimeOffset.Now;
            if (!list.Contains(board)) list.Add(board);
            await Json.WriteAtomicAsync(FilePath, list);
            board = Json.Clone(board);
        }
        finally { _lock.Release(); }
        Changed?.Invoke();
        return board;
    }

    public async Task DeleteAsync(string id)
    {
        await _lock.WaitAsync();
        try
        {
            var list = await LoadAsync();
            list.RemoveAll(b => b.Id == id);
            await Json.WriteAtomicAsync(FilePath, list);
        }
        finally { _lock.Release(); }
        await services.GetRequiredService<ConversationStore>().DeleteAsync("board-" + id);
        Changed?.Invoke();
    }

    private async Task<List<Board>> LoadAsync() => _cache ??= await Json.ReadAsync<List<Board>>(FilePath) ?? [];

    // ------------------------------------------------------------------ keeping them up to date

    /// <summary>Checks every 10 minutes for dashboards due an update.</summary>
    public void EnsureStarted() => _timer ??= new Timer(_ => _ = TickAsync(), null, TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(10));

    public bool IsRefreshing(string id) { lock (_refreshing) return _refreshing.Contains(id); }

    private async Task TickAsync()
    {
        try
        {
            var now = DateTimeOffset.Now;
            foreach (var b in await ListAsync())
                if (b.RefreshDue(now)) await RefreshAsync(b.Id);
        }
        catch { /* the next tick tries again; problems are kept on the dashboard */ }
    }

    /// <summary>
    /// Has the dashboard's bot bring it up to date now, in the dashboard's own behind-the-scenes chat. Returns the
    /// problem, or null.
    /// </summary>
    public async Task<string?> RefreshAsync(string id, CancellationToken ct = default)
    {
        lock (_refreshing) if (!_refreshing.Add(id)) return "It's already being updated.";
        Changed?.Invoke();
        string? problem = null;
        try
        {
            var board = await GetAsync(id) ?? throw new InvalidOperationException("That dashboard doesn't exist any more.");
            if (board.RefreshPrompt.Trim().Length == 0) throw new InvalidOperationException("Say how to update it first (Update with).");
            var bots = services.GetRequiredService<BotStore>();
            var bot = board.BotId is null ? null : await bots.GetAsync(board.BotId) ?? throw new InvalidOperationException("The bot that keeps it up to date was deleted. Choose another.");
            var model = await services.GetRequiredService<ModelPicker>().PickAsync(bot)
                ?? throw new InvalidOperationException("No model is available for it. Check Settings → Models.");
            var store = services.GetRequiredService<ConversationStore>();
            var conv = await store.GetAsync(board.ChatId)
                ?? new Conversation { Id = board.ChatId, Title = $"📊 {board.Name}", BotIds = bot is null ? [] : [bot.Id], HandoffFrom = "board:" + board.Id };
            OutlookPrivacy.MarkAgain(conv, board.Private); // what it shows already stays local
            if (conv.Messages.Count > 40) conv.Messages.RemoveRange(0, conv.Messages.Count - 20); // only recent updates matter
            conv.Messages.Add(new ChatMessage { Role = ChatRole.User, RoutineName = "Dashboard update", Content =
                $"Bring the dashboard \"{board.Name}\" (id {board.Id}) up to date: {board.RefreshPrompt.Trim()}\n\n" +
                "Find the current figures with your tools, then update its tiles with dashboard_set_widget (same titles replace " +
                "tiles; remove ones that no longer apply with dashboard_remove_widget). Don't ask questions: no one is reading " +
                "this chat. Finish with one line on what changed." });
            await store.SaveAsync(conv, notify: false);
            var reply = await services.GetRequiredService<ChatService>().RunAgentAsync(conv, bot, new SendOptions(model, false, false, true),
                () => Task.CompletedTask, ct, autoTitle: false, unattended: true, learn: false);
            problem = reply?.Error;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { problem = ex.Message; }
        finally
        {
            lock (_refreshing) _refreshing.Remove(id);
            try
            {
                await UpdateAsync(id, b =>
                {
                    b.LastRefreshed = DateTimeOffset.Now;
                    b.LastProblem = problem;
                });
            }
            catch (InvalidOperationException) { /* deleted meanwhile */ }
        }
        if (problem is not null)
            await services.GetRequiredService<ActivityLog>().AddAsync(new Activity(DateTimeOffset.Now, ActivityKind.Error,
                "A dashboard couldn't be updated", problem, null, null, false));
        return problem;
    }

    public void Dispose() => _timer?.Dispose();
}

/// <summary>dashboard_list, dashboard_create, dashboard_set_widget and dashboard_remove_widget, for bots.</summary>
public sealed class BoardToolProvider(BoardStore boards) : IToolProvider
{
    public Task<IReadOnlyList<ITool>> GetToolsAsync(AppSettings settings, CancellationToken ct) => Task.FromResult<IReadOnlyList<ITool>>(
    [
        new BoardTool("dashboard_list", "Dashboards", "📊",
            "List the user's dashboards (on the Dashboards page) with their tiles. Pass a dashboard to see its tiles' current contents.",
            Schema.Object(("dashboard", "string", "A dashboard's id or name, to see its contents (optional)", false)), List),
        new BoardTool("dashboard_create", "Create dashboard", "📊",
            "Create a dashboard for the user: a page of tiles (numbers, charts, tables, lists, notes) that you fill with " +
            "dashboard_set_widget. Give update_with (what to do to bring it up to date, e.g. \"count open issues in repo X and " +
            "chart them by label\") and update_every_hours to have it kept up to date automatically by you.",
            Schema.Object(("name", "string", "Short name, e.g. \"Sales this quarter\"", true),
                ("description", "string", "One line on what it shows", false),
                ("update_with", "string", "What to do to bring it up to date, with your tools", false),
                ("update_every_hours", "integer", "How often to update it (1-168); 0 or empty: only when the user asks", false)), Create),
        new BoardTool("dashboard_set_widget", "Update dashboard tile", "📊",
            "Add or replace a tile on a dashboard (a tile with the same title is replaced). Kinds: number (value, note, " +
            "trend up/down), chart (chart_type bar/line/pie, labels, series [{name, values}]), table (columns, rows), list " +
            "(items), text (note, in Markdown). Use real figures from your tools; never make numbers up.",
            new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["dashboard"] = Prop("string", "The dashboard's id or name"),
                    ["title"] = Prop("string", "The tile's title"),
                    ["kind"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("number", "chart", "table", "list", "text") },
                    ["value"] = Prop("string", "number: the figure as shown, e.g. \"42\" or \"$1.2M\""),
                    ["note"] = Prop("string", "number: a line under the figure; text: the note (Markdown)"),
                    ["trend"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("up", "down", "flat") },
                    ["chart_type"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("bar", "line", "pie") },
                    ["labels"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "chart: the x-axis labels or pie slices" },
                    ["series"] = new JsonObject
                    {
                        ["type"] = "array", ["description"] = "chart: one or more series, each with a value per label",
                        ["items"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["properties"] = new JsonObject { ["name"] = Prop("string", "Series name"), ["values"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "number" } } },
                        },
                    },
                    ["columns"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "table: column headings" },
                    ["rows"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } }, ["description"] = "table: rows of cells" },
                    ["items"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = "list: the lines" },
                    ["width"] = Prop("integer", "1 (default), 2 or 3 grid columns wide"),
                },
                ["required"] = new JsonArray("dashboard", "title", "kind"),
            }, SetWidget),
        new BoardTool("dashboard_remove_widget", "Remove dashboard tile", "📊",
            "Remove a tile from a dashboard by its title.",
            Schema.Object(("dashboard", "string", "The dashboard's id or name", true), ("title", "string", "The tile's title", true)), RemoveWidget),
    ]);

    private static JsonObject Prop(string type, string description) => new() { ["type"] = type, ["description"] = description };

    private async Task<ToolResult> List(JsonObject args, ToolContext ctx)
    {
        var all = await boards.ListAsync();
        if (args.Str("dashboard") is { Length: > 0 } which)
        {
            if (await boards.FindAsync(which) is not { } b) return ToolResult.Error("No dashboard with that id or name. Call dashboard_list.");
            if (b.Private != PrivateContent.None)
            {
                if (OutlookPrivacy.Refusal(ctx.Settings, ctx.Server ?? ctx.Settings.ProviderFor(ctx.Bot), b.Private) is { } refusal)
                    return ToolResult.Error("You can't read that dashboard's contents here. " + refusal);
                OutlookPrivacy.Mark(ctx.Settings, ctx.Conversation, b.Private);
            }
            return new ToolResult(Describe(b, full: true));
        }
        if (all.Count == 0) return new ToolResult("No dashboards yet. Create one with dashboard_create.");
        return new ToolResult(string.Join("\n\n", all.Select(b => Describe(b, full: false))));
    }

    private async Task<ToolResult> Create(JsonObject args, ToolContext ctx)
    {
        var name = (args.Str("name") ?? "").Trim();
        if (name.Length == 0) return ToolResult.Error("Give the dashboard a name.");
        if (await boards.FindAsync(name) is { } existing) return new ToolResult($"A dashboard called \"{existing.Name}\" already exists (id {existing.Id}). Update its tiles with dashboard_set_widget.");
        var hours = (int)Math.Clamp(args.Num("update_every_hours") ?? 0, 0, 168);
        var board = await boards.UpdateAsync(null, b =>
        {
            b.Name = Clip(name, 60);
            b.Description = Clip(args.Str("description") ?? "", 200);
            b.RefreshPrompt = Clip(args.Str("update_with") ?? "", 2000);
            b.RefreshHours = b.RefreshPrompt.Length > 0 ? hours : 0;
            b.BotId = ctx.Bot?.Id;
            b.Private = OutlookPrivacy.Holding(ctx.Conversation);
        });
        return new ToolResult($"Created the dashboard \"{board.Name}\" (id {board.Id}). Add tiles with dashboard_set_widget. " +
                              $"The user sees it at Inbox → Dashboards. [Open it](boards/{board.Id})");
    }

    private async Task<ToolResult> SetWidget(JsonObject args, ToolContext ctx)
    {
        if (await boards.FindAsync(args.Str("dashboard") ?? "") is not { } board) return ToolResult.Error("No dashboard with that id or name. Call dashboard_list.");
        var title = Clip((args.Str("title") ?? "").Trim(), 80);
        if (title.Length == 0) return ToolResult.Error("Give the tile a title.");
        if (!Enum.TryParse<WidgetKind>(args.Str("kind"), true, out var kind)) return ToolResult.Error("kind must be number, chart, table, list or text.");
        var widget = new BoardWidget { Title = title, Kind = kind, Width = (int)Math.Clamp(args.Num("width") ?? 1, 1, 3) };
        switch (kind)
        {
            case WidgetKind.Number:
                widget.Value = Clip(args.Str("value") ?? "", 40);
                if (widget.Value.Length == 0) return ToolResult.Error("A number tile needs a value.");
                widget.Note = Clip(args.Str("note") ?? "", 160);
                widget.Trend = args.Str("trend") is "up" or "down" or "flat" ? args.Str("trend") : null;
                break;
            case WidgetKind.Chart:
                widget.ChartType = args.Str("chart_type") is "line" or "pie" ? args.Str("chart_type")! : "bar";
                widget.Labels = Strings(args["labels"], 60, 40);
                widget.Series = (args["series"] as JsonArray ?? []).OfType<JsonObject>().Take(8).Select(s => new WidgetSeries
                {
                    Name = Clip(s.Str("name") ?? "", 40),
                    Values = (s["values"] as JsonArray ?? []).Take(60).Select(v => v is JsonValue j && j.TryGetValue<double>(out var d) ? d
                        : double.TryParse(v?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : 0).ToList(),
                }).Where(s => s.Values.Count > 0).ToList();
                if (widget.Labels.Count == 0 || widget.Series.Count == 0) return ToolResult.Error("A chart needs labels and at least one series with values.");
                if (widget.ChartType == "pie") widget.Series = [widget.Series[0]];
                break;
            case WidgetKind.Table:
                widget.Columns = Strings(args["columns"], 12, 40);
                widget.Rows = (args["rows"] as JsonArray ?? []).Take(100).Select(r => Strings(r, 12, 200)).ToList();
                if (widget.Rows.Count == 0) return ToolResult.Error("A table needs rows.");
                break;
            case WidgetKind.List:
                widget.Items = Strings(args["items"], 50, 300);
                if (widget.Items.Count == 0) return ToolResult.Error("A list needs items.");
                break;
            case WidgetKind.Text:
                widget.Note = Clip(args.Str("note") ?? "", 4000);
                if (widget.Note.Length == 0) return ToolResult.Error("A text tile needs a note.");
                break;
        }
        var holding = OutlookPrivacy.Holding(ctx.Conversation);
        var replaced = false;
        var tooMany = false;
        await boards.UpdateAsync(board.Id, b =>
        {
            var at = b.Widgets.FindIndex(w => w.Title.Equals(title, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) { widget.Id = b.Widgets[at].Id; b.Widgets[at] = widget; replaced = true; }
            else if (b.Widgets.Count >= Board.MaxWidgets) tooMany = true;
            else b.Widgets.Add(widget);
            b.Private |= holding;
        });
        if (tooMany) return ToolResult.Error($"That dashboard already has {Board.MaxWidgets} tiles. Remove one first.");
        return new ToolResult($"{(replaced ? "Updated" : "Added")} \"{title}\" on \"{board.Name}\".");
    }

    private async Task<ToolResult> RemoveWidget(JsonObject args, ToolContext ctx)
    {
        if (await boards.FindAsync(args.Str("dashboard") ?? "") is not { } board) return ToolResult.Error("No dashboard with that id or name.");
        var title = (args.Str("title") ?? "").Trim();
        var removed = 0;
        await boards.UpdateAsync(board.Id, b => removed = b.Widgets.RemoveAll(w => w.Title.Equals(title, StringComparison.OrdinalIgnoreCase)));
        return removed > 0 ? new ToolResult($"Removed \"{title}\" from \"{board.Name}\".") : ToolResult.Error($"\"{board.Name}\" has no tile called \"{title}\".");
    }

    private static string Describe(Board b, bool full)
    {
        var sb = new StringBuilder($"\"{b.Name}\" (id {b.Id})");
        if (b.Description.Length > 0) sb.Append(" — ").Append(b.Description);
        sb.Append(b.RefreshHours > 0 ? $"\nUpdated every {b.RefreshHours} h with: {b.RefreshPrompt}" : b.RefreshPrompt.Length > 0 ? $"\nUpdated when asked, with: {b.RefreshPrompt}" : "");
        if (b.LastRefreshed is { } last) sb.Append($"\nLast updated {last:g}{(b.LastProblem is { } p ? $" (failed: {p})" : "")}");
        foreach (var w in b.Widgets)
        {
            sb.Append($"\n- {w.Title} [{w.Kind.ToString().ToLowerInvariant()}]");
            if (!full) continue;
            sb.Append(w.Kind switch
            {
                WidgetKind.Number => $": {w.Value}{(string.IsNullOrEmpty(w.Note) ? "" : $" ({w.Note})")}",
                WidgetKind.Chart => $": {w.ChartType}, {string.Join("; ", w.Series.Select(s => $"{s.Name}: " + string.Join(", ", w.Labels.Zip(s.Values, (l, v) => $"{l} {v.ToString(CultureInfo.InvariantCulture)}"))))}",
                WidgetKind.Table => $": {string.Join(" | ", w.Columns)}; {w.Rows.Count} rows" + string.Concat(w.Rows.Take(10).Select(r => "\n    " + string.Join(" | ", r))),
                WidgetKind.List => ": " + string.Join("; ", w.Items.Take(15)),
                _ => ": " + Clip(w.Note ?? "", 300),
            });
        }
        return sb.ToString();
    }

    private static List<string> Strings(JsonNode? node, int max, int length) =>
        (node as JsonArray ?? []).Take(max).Select(n => Clip(n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n?.ToJsonString() ?? "", length)).ToList();

    private static string Clip(string s, int n) => s.Length <= n ? s : s[..n].TrimEnd() + "…";

    private sealed class BoardTool(string name, string display, string icon, string description, JsonObject schema,
        Func<JsonObject, ToolContext, Task<ToolResult>> run) : ITool
    {
        public string Name => name;
        public string DisplayName => display;
        public string Icon => icon;
        public string Description => description;
        public JsonObject Parameters => schema;
        public bool RequiresApproval => false;

        public async Task<ToolResult> ExecuteAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
        {
            try { return await run(args, ctx); }
            catch (InvalidOperationException ex) { return ToolResult.Error(ex.Message); }
        }
    }
}
