using System.Text.Json.Nodes;
using Hearth.Core.Models;
using Hearth.Core.Services;
using Hearth.Core.Services.Agents;
using Hearth.Core.Services.Workflows;
using Microsoft.Extensions.DependencyInjection;

namespace Hearth.Core.Tools;

/// <summary>
/// Drafts a workflow from a plain request: saved turned off, marked as drafted by the bot, for the user to check on the
/// Workflows page and turn on. Nothing runs until then, so it needs no approval. Drafts with problems aren't saved: the
/// model gets the list and tries again.
/// </summary>
public sealed class DraftWorkflowTool(IServiceProvider services) : ITool, IPermissionInfo
{
    private static readonly Dictionary<string, StepKind> Kinds = new()
    {
        ["ask_bot"] = StepKind.AskBot, ["ask_model"] = StepKind.AskModel, ["check"] = StepKind.Check,
        ["ask_user"] = StepKind.Approval, ["send"] = StepKind.Send, ["coding_agent"] = StepKind.CodingAgent,
    };

    private static readonly Dictionary<string, CheckKind> Checks = new()
    {
        ["contains"] = CheckKind.Contains, ["not_contains"] = CheckKind.NotContains, ["is_empty"] = CheckKind.IsEmpty,
        ["not_empty"] = CheckKind.NotEmpty, ["model_says_yes"] = CheckKind.AskModel,
    };

    private static readonly Dictionary<string, SendTarget> Targets = new()
    {
        ["bot_chat"] = SendTarget.BotChat, ["chat_apps"] = SendTarget.ChatApps, ["phone"] = SendTarget.Phone, ["webhook"] = SendTarget.Webhook,
    };

    public string Name => "draft_workflow";
    public string DisplayName => "Draft a workflow";
    public string Icon => "⚡";
    public string Description =>
        "Draft a workflow for the user: steps that run in order, top to bottom, each passing its answer on. It's saved turned " +
        "off; the user checks it under Workflows and turns it on. Use it when the user wants a repeatable process with several " +
        "stages (e.g. sum up new mail, check if it's urgent, ask them, then post it); for one prompt on a schedule, use " +
        "add_routine. Step kinds: ask_bot (a bot answers, with its tools), ask_model (quick model answer, no tools), check " +
        "(a test on text: contains, not_contains, is_empty, not_empty, or model_says_yes to a question; if_yes/if_no can " +
        "continue, stop, or skip ahead to a later step by name), ask_user (wait for the user's yes or no; same if_yes/if_no), " +
        "send (to a bot's chat, linked chat apps, the user's phone, or a webhook), coding_agent (a job for an agent like " +
        "Claude Code in a folder). In text, {{trigger}} is what started it (the new mail, file, feed item…), {{previous}} the " +
        "last answer, {{date}} and {{time}} now, and {{Step name}} an earlier step's answer.";

    public JsonObject Parameters
    {
        get
        {
            var step = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["kind"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. Kinds.Keys.Select(k => (JsonNode?)k)]) },
                    ["name"] = new JsonObject { ["type"] = "string", ["description"] = "Short and unique; later steps use its answer as {{name}}" },
                    ["text"] = new JsonObject { ["type"] = "string", ["description"] =
                        "ask_bot/ask_model: what to ask. check: the text to test (default {{previous}}). ask_user: the question. send: the message. coding_agent: the job" },
                    ["bot"] = new JsonObject { ["type"] = "string", ["description"] = "ask_bot: who answers. send to bot_chat: whose chat" },
                    ["check"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. Checks.Keys.Select(k => (JsonNode?)k)]) },
                    ["value"] = new JsonObject { ["type"] = "string", ["description"] =
                        "check contains/not_contains: words, alternatives separated by |. check model_says_yes: the yes-or-no question" },
                    ["if_yes"] = new JsonObject { ["type"] = "string", ["description"] = "check/ask_user: continue (default), stop, or a later step's name" },
                    ["if_no"] = new JsonObject { ["type"] = "string", ["description"] = "check/ask_user: stop (default), continue, or a later step's name" },
                    ["send_to"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray([.. Targets.Keys.Select(k => (JsonNode?)k)]) },
                    ["url"] = new JsonObject { ["type"] = "string", ["description"] = "send to webhook: the https address" },
                    ["agent"] = new JsonObject { ["type"] = "string", ["description"] = "coding_agent: e.g. claude, codex, hermes" },
                    ["folder"] = new JsonObject { ["type"] = "string", ["description"] = "coding_agent: full path of the folder it works in" },
                    ["wait_hours"] = new JsonObject { ["type"] = "integer", ["description"] = "ask_user: how long to wait, 1–72 (default 24)" },
                    ["keep_going_on_error"] = new JsonObject { ["type"] = "boolean" },
                },
                ["required"] = new JsonArray("kind", "name"),
            };
            var properties = new JsonObject
            {
                ["name"] = new JsonObject { ["type"] = "string" },
                ["description"] = new JsonObject { ["type"] = "string", ["description"] = "What it's for, in a sentence" },
                ["trigger"] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray([(JsonNode?)"manual", .. AddRoutineTool.Triggers.Keys.Select(k => (JsonNode?)k)]),
                    ["description"] = "What starts it (default: manual, the user runs it)",
                },
                ["steps"] = new JsonObject { ["type"] = "array", ["items"] = step },
                ["wait_for_approval_hours"] = new JsonObject { ["type"] = "integer", ["description"] =
                    "When an ask_bot step needs the user's OK (sending, editing): wait up to this many hours, 1–24, or 0 to skip it (default 4)" },
            };
            AddRoutineTool.AddTriggerProperties(properties);
            return new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray("name", "steps") };
        }
    }

    public bool RequiresApproval => false;
    public string Area => "routines";
    public string AreaTitle => "Routines";
    public bool IsWrite => true;

    public async Task<ToolResult> ExecuteAsync(JsonObject args, ToolContext ctx, CancellationToken ct)
    {
        var store = services.GetRequiredService<WorkflowStore>();
        var team = await services.GetRequiredService<BotStore>().ListAsync();
        var existing = await store.ListAsync();
        if (existing.Count >= Workflow.MaxWorkflows) return ToolResult.Error($"There are already {Workflow.MaxWorkflows} workflows.");

        var name = args.Str("name")?.Trim() ?? "";
        if (name.Length == 0) return ToolResult.Error("Give the workflow a name.");
        if (name.Length > 80) name = name[..80].Trim();
        var unique = name;
        for (var k = 2; existing.Any(w => w.Name.Equals(unique, StringComparison.OrdinalIgnoreCase)); k++) unique = $"{name} {k}";

        var wf = new Workflow
        {
            Name = unique,
            Description = args.Str("description")?.Trim() ?? "",
            Enabled = false,
            DraftedBy = ctx.Bot?.Name ?? "Hearth",
            ApprovalWaitHours = (int)Math.Clamp(args.Num("wait_for_approval_hours") ?? 4, 0, 24),
        };

        var triggerName = (args.Str("trigger") ?? "manual").Trim().ToLowerInvariant();
        if (triggerName != "manual")
        {
            if (!AddRoutineTool.Triggers.TryGetValue(triggerName, out var kind))
                return ToolResult.Error($"trigger is manual or one of: {string.Join(", ", AddRoutineTool.Triggers.Keys)}.");
            var trigger = new Routine { Name = unique, Prompt = "workflow", Trigger = kind };
            var setup = new AddRoutineTool(services.GetRequiredService<BotStore>(), services.GetService<PlatformInfo>(),
                services.GetService<Services.Mail.OutlookMailIndex>(), services.GetService<Services.Google.GoogleAuth>());
            if (await setup.SetUpTriggerAsync(trigger, args, null, ctx.Settings) is { } problem) return ToolResult.Error(problem);
            wf.Trigger = trigger;
        }

        if (args["steps"] is not JsonArray steps || steps.Count == 0) return ToolResult.Error("Give at least one step.");
        if (steps.Count > Workflow.MaxSteps) return ToolResult.Error($"A workflow has at most {Workflow.MaxSteps} steps.");
        var jumps = new List<(WorkflowStep step, string? yes, string? no)>();
        var errors = new List<string>();
        foreach (var (node, i) in steps.Select((n, i) => (n, i)))
        {
            if (node is not JsonObject s) { errors.Add($"Step {i + 1} isn't an object."); continue; }
            var label = $"Step {i + 1}";
            var kindName = (s.Str("kind") ?? "").Trim().ToLowerInvariant();
            if (!Kinds.TryGetValue(kindName, out var kind)) { errors.Add($"{label}: kind is one of {string.Join(", ", Kinds.Keys)}."); continue; }
            var step = new WorkflowStep
            {
                Kind = kind,
                Name = (s.Str("name") ?? "").Trim(),
                Text = s.Str("text")?.Trim() ?? "",
                CheckValue = s.Str("value")?.Trim() ?? "",
                Url = s.Str("url")?.Trim() ?? "",
                Folder = s.Str("folder")?.Trim() ?? "",
                WaitHours = (int)Math.Clamp(s.Num("wait_hours") ?? 24, 1, 72),
                KeepGoingOnError = s.Bool("keep_going_on_error"),
            };
            if (s.Str("bot")?.Trim().TrimStart('@') is { Length: > 0 } botName)
            {
                var bot = team.FirstOrDefault(b => b.Name.Equals(botName, StringComparison.OrdinalIgnoreCase));
                if (bot is null) errors.Add($"{label}: no bot named '{botName}'. Bots: {string.Join(", ", team.Select(b => b.Name))}.");
                step.BotId = bot?.Id;
            }
            else if (kind == StepKind.AskBot && ctx.Bot is { } self) step.BotId = self.Id;
            if (kind == StepKind.Check)
            {
                var check = (s.Str("check") ?? "contains").Trim().ToLowerInvariant();
                if (!Checks.TryGetValue(check, out var c)) errors.Add($"{label}: check is one of {string.Join(", ", Checks.Keys)}.");
                step.Check = c;
            }
            if (kind == StepKind.Send)
            {
                var to = (s.Str("send_to") ?? "bot_chat").Trim().ToLowerInvariant();
                if (!Targets.TryGetValue(to, out var target)) errors.Add($"{label}: send_to is one of {string.Join(", ", Targets.Keys)}.");
                step.SendTo = target;
                if (target == SendTarget.BotChat && step.BotId is null && ctx.Bot is { } self) step.BotId = self.Id;
            }
            if (kind == StepKind.CodingAgent)
            {
                var agent = AgentCatalog.Find((s.Str("agent") ?? "").Trim());
                if (agent is null) errors.Add($"{label}: agent is one of {string.Join(", ", AgentCatalog.All.Select(a => a.Id))}.");
                step.AgentId = agent?.Id ?? "";
            }
            if (kind is StepKind.Check or StepKind.Approval) jumps.Add((step, s.Str("if_yes"), s.Str("if_no")));
            wf.Steps.Add(step);
        }
        foreach (var (step, yes, no) in jumps)
        {
            (step.IfYes, step.IfYesStep) = Jump(wf, yes, StepJump.Continue, step, errors);
            (step.IfNo, step.IfNoStep) = Jump(wf, no, StepJump.Stop, step, errors);
        }
        errors.AddRange(wf.Problems(team));
        if (errors.Count > 0) return ToolResult.Error("Not saved. Fix these and draft it again: " + string.Join(" ", errors.Distinct()));

        await store.SaveAsync(wf);
        var notes = new List<string>();
        if (wf.Trigger?.Trigger is TriggerKind.OutlookMail or TriggerKind.OutlookCalendar
            && WorkflowRunner.OutlookProblem(wf, ctx.Settings, team) is { } outlook)
            notes.Add($"It can't be turned on as is: {outlook}");
        if (wf.Steps.Any(s => s.Kind == StepKind.CodingAgent) && services.GetService<AgentHub>() is not { Available: true })
            notes.Add("Coding agent steps only run in the desktop app or a web host allowed to use the computer.");
        if (wf.Trigger?.Trigger == TriggerKind.Webhook)
            notes.Add("Its web address and secret are on the workflow's page (they aren't shown here).");
        return new ToolResult(
            $"Drafted the workflow \"{wf.Name}\" ({wf.Steps.Count} step{(wf.Steps.Count == 1 ? "" : "s")}; starts: {wf.DescribeTrigger()}). " +
            "It's saved turned off: the user checks it under Workflows, tries it with Run now, and turns it on. " +
            string.Join(" ", notes));
    }

    /// <summary>"continue", "stop", or a later step's name.</summary>
    private static (StepJump, string?) Jump(Workflow wf, string? value, StepJump fallback, WorkflowStep from, List<string> errors)
    {
        var v = value?.Trim() ?? "";
        if (v.Length == 0) return (fallback, null);
        if (v.Equals("continue", StringComparison.OrdinalIgnoreCase)) return (StepJump.Continue, null);
        if (v.Equals("stop", StringComparison.OrdinalIgnoreCase)) return (StepJump.Stop, null);
        var target = wf.Steps.FirstOrDefault(s => s.Name.Equals(v, StringComparison.OrdinalIgnoreCase));
        if (target is null || wf.Steps.IndexOf(target) <= wf.Steps.IndexOf(from))
        {
            errors.Add($"Step \"{from.Name}\": \"{v}\" isn't a later step (use continue, stop, or a later step's name).");
            return (fallback, null);
        }
        return (StepJump.GoTo, target.Id);
    }
}
