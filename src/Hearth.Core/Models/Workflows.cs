using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Hearth.Core.Models;

/// <summary>
/// Steps that run top to bottom on their own, started by a trigger (the ones routines use) or by hand. Each step's
/// answer is passed on with {{placeholders}}. A check or an approval can skip ahead or end the run; jumps only go
/// forward, so a workflow can't loop.
/// </summary>
public sealed class Workflow
{
    public const int MaxWorkflows = 100;
    public const int MaxSteps = 25;

    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "New workflow";
    public string Description { get; set; } = "";
    /// <summary>Off: its trigger doesn't start it. Run now still works.</summary>
    public bool Enabled { get; set; }
    /// <summary>What starts it, using the routine triggers. Null: only by hand.</summary>
    public Routine? Trigger { get; set; }
    public List<WorkflowStep> Steps { get; set; } = [];
    /// <summary>When a step's tools need the user's OK: ask and wait this many hours (1–24). 0: skip those tools.</summary>
    public int ApprovalWaitHours { get; set; } = 4;
    /// <summary>The bot that drafted it, when a bot did.</summary>
    public string? DraftedBy { get; set; }
    public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.Now;

    [JsonIgnore]
    public TimeSpan? ApprovalWait => ApprovalWaitHours > 0 ? TimeSpan.FromHours(Math.Clamp(ApprovalWaitHours, 1, 24)) : null;

    public int IndexOf(string stepId) => Steps.FindIndex(s => s.Id == stepId);

    /// <summary>Names a step's answer can't use: they mean something else in {{…}}.</summary>
    public static readonly IReadOnlySet<string> Reserved =
        new HashSet<string>(["trigger", "previous", "date", "time", "workflow"], StringComparer.OrdinalIgnoreCase);

    /// <summary>What stops it from running as set up, in plain words. Empty when it's ready.</summary>
    public List<string> Problems(IReadOnlyCollection<Bot> bots) => Issues(bots).Select(i => i.Text).ToList();

    /// <summary>The same problems, each with the step it belongs to (null: the whole workflow), for showing on that step.</summary>
    public List<WorkflowIssue> Issues(IReadOnlyCollection<Bot> bots)
    {
        var issues = new List<WorkflowIssue>();
        if (string.IsNullOrWhiteSpace(Name)) issues.Add(new(null, "Give the workflow a name.", "Give the workflow a name."));
        if (Steps.Count == 0) issues.Add(new(null, "Add at least one step.", "Add at least one step."));
        if (Steps.Count > MaxSteps) issues.Add(new(null, $"A workflow has at most {MaxSteps} steps.", $"A workflow has at most {MaxSteps} steps."));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < Steps.Count; i++)
        {
            var s = Steps[i];
            var label = $"Step {i + 1}" + (string.IsNullOrWhiteSpace(s.Name) ? "" : $" ({s.Name})");
            var at = i;
            // "pick a bot." → "Step 2 (Post): pick a bot." for lists, "Pick a bot." on the step itself.
            void Add(string detail) => issues.Add(new(at, $"{label}: {detail}", char.ToUpperInvariant(detail[0]) + detail[1..]));

            if (string.IsNullOrWhiteSpace(s.Name)) issues.Add(new(i, $"Step {i + 1} needs a name.", "Give this step a name."));
            else if (Reserved.Contains(s.Name.Trim())) Add($"\"{s.Name}\" is taken by {{{{{s.Name.Trim().ToLowerInvariant()}}}}}. Pick another name.");
            else if (!seen.Add(s.Name.Trim())) Add("another step has this name.");
            else if (s.Name.Contains('{') || s.Name.Contains('}')) Add("a name can't contain { or }.");

            switch (s.Kind)
            {
                case StepKind.AskBot:
                    if (s.BotId is null || bots.All(b => b.Id != s.BotId)) Add("pick a bot.");
                    if (string.IsNullOrWhiteSpace(s.Text)) Add("say what to ask.");
                    break;
                case StepKind.AskModel:
                    if (string.IsNullOrWhiteSpace(s.Text)) Add("say what to ask.");
                    break;
                case StepKind.Check:
                    if (s.Check is CheckKind.Contains or CheckKind.NotContains or CheckKind.AskModel && string.IsNullOrWhiteSpace(s.CheckValue))
                        Add("say what to look for.");
                    break;
                case StepKind.Send:
                    if (string.IsNullOrWhiteSpace(s.Text)) Add("say what to send.");
                    if (s.SendTo == SendTarget.BotChat && (s.BotId is null || bots.All(b => b.Id != s.BotId))) Add("pick the bot's chat to post in.");
                    if (s.SendTo == SendTarget.Webhook && !(Uri.TryCreate(s.Url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https"))
                        Add("give the full web address (https://…) to send to.");
                    break;
                case StepKind.CodingAgent:
                    if (string.IsNullOrWhiteSpace(s.AgentId)) Add("pick an agent.");
                    if (string.IsNullOrWhiteSpace(s.Folder)) Add("give the folder it works in.");
                    if (string.IsNullOrWhiteSpace(s.Text)) Add("say what it should do.");
                    break;
            }
            if (s.Kind is StepKind.Check or StepKind.Approval)
                foreach (var (jump, target, which) in new[] { (s.IfYes, s.IfYesStep, "yes"), (s.IfNo, s.IfNoStep, "no") })
                    if (jump == StepJump.GoTo && (target is null || IndexOf(target) <= i))
                        Add($"\"if {which}\" must go to a later step.");

            foreach (var name in Placeholders.Names(s.AllText))
            {
                if (Reserved.Contains(name)) continue;
                var from = Steps.FindIndex(x => x.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase));
                if (from < 0) Add($"there's no step called \"{name}\" for {{{{{name}}}}}.");
                else if (from >= i) Add($"{{{{{name}}}}} isn't ready yet. A step can only use the answers of steps above it.");
            }
        }
        return issues;
    }

    /// <summary>How it starts, in words.</summary>
    public string DescribeTrigger() => Trigger is null ? "When you run it" : Trigger.Describe();

    /// <summary>A separate copy to edit, or to run while the original is edited.</summary>
    public Workflow Clone() => System.Text.Json.JsonSerializer.Deserialize<Workflow>(System.Text.Json.JsonSerializer.Serialize(this))!;
}

/// <summary>One thing to fix. <paramref name="Step"/> is the step's index, or null for the whole workflow;
/// <paramref name="Short"/> is the message without the "Step 2 (Post):" label, for showing on the step itself.</summary>
public sealed record WorkflowIssue(int? Step, string Text, string Short);

public enum StepKind { AskBot, AskModel, Check, Approval, Send, CodingAgent }

public enum CheckKind { Contains, NotContains, IsEmpty, NotEmpty, AskModel }

public enum StepJump { Continue, Stop, GoTo }

public enum SendTarget { BotChat, ChatApps, Phone, Webhook }

public sealed class WorkflowStep
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public StepKind Kind { get; set; }
    /// <summary>Short and unique in the workflow. Later steps use this step's answer as {{Name}}.</summary>
    public string Name { get; set; } = "";
    /// <summary>
    /// What to ask (a bot, the model), what the coding agent should do, the question for an approval, what to send,
    /// or the text a check looks at (empty: {{previous}}). {{placeholders}} are filled in when it runs.
    /// </summary>
    public string Text { get; set; } = "";
    /// <summary>The bot to ask, or whose chat a message is posted in.</summary>
    public string? BotId { get; set; }

    public CheckKind Check { get; set; } = CheckKind.Contains;
    /// <summary>What to look for (alternatives separated by |), or the yes/no question for the model.</summary>
    public string CheckValue { get; set; } = "";
    /// <summary>Checks and approvals: where to go on yes, and on no (or no answer).</summary>
    public StepJump IfYes { get; set; } = StepJump.Continue;
    public string? IfYesStep { get; set; }
    public StepJump IfNo { get; set; } = StepJump.Stop;
    public string? IfNoStep { get; set; }

    public SendTarget SendTo { get; set; } = SendTarget.BotChat;
    /// <summary>The web address a Send step posts to.</summary>
    public string Url { get; set; } = "";

    public string AgentId { get; set; } = "";
    public string Folder { get; set; } = "";

    /// <summary>An approval step waits this long for an answer (1–72 hours).</summary>
    public int WaitHours { get; set; } = 24;
    /// <summary>When the step fails, carry on (its answer is empty) instead of ending the run.</summary>
    public bool KeepGoingOnError { get; set; }

    /// <summary>Every text the step fills in when it runs.</summary>
    [JsonIgnore]
    public string AllText => Kind == StepKind.Check ? Text + "\n" + CheckValue : Text;

    /// <summary>Control steps answer yes/no or "sent": they don't change {{previous}}.</summary>
    [JsonIgnore]
    public bool WritesAnswer => Kind is StepKind.AskBot or StepKind.AskModel or StepKind.CodingAgent;

    public static string KindLabel(StepKind kind) => kind switch
    {
        StepKind.AskBot => "Ask a bot",
        StepKind.AskModel => "Ask the model",
        StepKind.Check => "Check",
        StepKind.Approval => "Ask me first",
        StepKind.Send => "Send",
        StepKind.CodingAgent => "Hand to a coding agent",
        _ => kind.ToString(),
    };
}

public enum WorkflowRunStatus { Queued, Running, Waiting, Done, Stopped, Failed }

public enum StepRunStatus { Running, Waiting, Done, Skipped, Failed }

/// <summary>One time a workflow ran: what started it and what each step did.</summary>
public sealed class WorkflowRun
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string WorkflowId { get; set; } = "";
    public string WorkflowName { get; set; } = "";
    public DateTimeOffset Started { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? Ended { get; set; }
    public WorkflowRunStatus Status { get; set; } = WorkflowRunStatus.Queued;
    /// <summary>"By hand", the trigger, or the run it retries.</summary>
    public string StartedBy { get; set; } = "By hand";
    /// <summary>What started it ({{trigger}}): the event, or what was typed for Run now.</summary>
    public string? TriggerPayload { get; set; }
    /// <summary>It holds content from Outlook on this PC: models stay local and nothing leaves Hearth.</summary>
    public bool HasOutlookContent { get; set; }
    /// <summary>The behind-the-scenes chat its bots answered in (tool calls and all).</summary>
    public string? ConversationId { get; set; }
    /// <summary>How it ended, in words.</summary>
    public string? Summary { get; set; }
    public string? RetryOf { get; set; }
    public List<StepRun> Steps { get; set; } = [];

    [JsonIgnore]
    public bool Active => Status is WorkflowRunStatus.Queued or WorkflowRunStatus.Running or WorkflowRunStatus.Waiting;
}

public sealed class StepRun
{
    public string StepId { get; set; } = "";
    public string Name { get; set; } = "";
    public StepKind Kind { get; set; }
    public StepRunStatus Status { get; set; } = StepRunStatus.Running;
    /// <summary>The step's text with its placeholders filled in.</summary>
    public string Input { get; set; } = "";
    public string Output { get; set; } = "";
    public string? Error { get; set; }
    /// <summary>What happened next because of it ("went to …", "ended the run").</summary>
    public string? Note { get; set; }
    public DateTimeOffset Started { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? Ended { get; set; }
    public string? AgentRunId { get; set; }
    /// <summary>The approval it's waiting on, so the Workflows page can answer it too.</summary>
    public string? ApprovalId { get; set; }
}

/// <summary>{{name}} placeholders: the trigger, earlier steps' answers, the date and time.</summary>
public static partial class Placeholders
{
    /// <summary>Longest text one placeholder puts in, so a big page or file can't swamp a step.</summary>
    public const int MaxValueChars = 20_000;

    [GeneratedRegex(@"\{\{\s*([^{}]+?)\s*\}\}")]
    private static partial Regex Token();

    public static IEnumerable<string> Names(string text) =>
        Token().Matches(text ?? "").Select(m => m.Groups[1].Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Fills in the names it knows; unknown ones stay as written, so a typo is easy to spot.</summary>
    public static string Fill(string text, IReadOnlyDictionary<string, string> values) =>
        Token().Replace(text ?? "", m => values.TryGetValue(m.Groups[1].Value.Trim(), out var v)
            ? v.Length > MaxValueChars ? v[..MaxValueChars] + "\n…[cut]" : v
            : m.Value);

    /// <summary>Whether the text takes in what came from outside (the trigger, or an earlier step's answer).</summary>
    public static bool CarriesData(string text) =>
        Names(text).Any(n => !n.Equals("date", StringComparison.OrdinalIgnoreCase) && !n.Equals("time", StringComparison.OrdinalIgnoreCase)
            && !n.Equals("workflow", StringComparison.OrdinalIgnoreCase));

    /// <summary>Renames {{old}} to {{new}} (when a step is renamed).</summary>
    public static string Rename(string text, string oldName, string newName) =>
        Token().Replace(text ?? "", m => m.Groups[1].Value.Trim().Equals(oldName.Trim(), StringComparison.OrdinalIgnoreCase)
            ? "{{" + newName.Trim() + "}}" : m.Value);
}
