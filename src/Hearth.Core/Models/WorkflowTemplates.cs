namespace Hearth.Core.Models;

/// <summary>Ready-made workflows to start from. Each is saved turned off, for the user to check and adjust.</summary>
public static class WorkflowTemplates
{
    public sealed record Template(string Id, string Icon, string Title, string Blurb, bool NeedsAgent = false);

    public static readonly IReadOnlyList<Template> All =
    [
        new("sort", "🗂️", "Sort and share", "Sums up text you give it, checks whether it matters, and asks you before posting it."),
        new("brief", "☀️", "Morning brief", "Weekdays at 7:30, a bot gathers what's on your plate and posts a short brief."),
        new("reply", "✉️", "Draft a reply", "Paste in a message. It drafts a reply and asks you before sharing it."),
        new("research", "🔎", "Research, then write", "One bot looks into a topic, another writes it up, and the result is posted."),
        new("agent", "🛠️", "Fix it with a coding agent", "Describe a problem. A coding agent works on it in your project folder and reports back.", NeedsAgent: true),
    ];

    /// <summary>A new workflow from a template, using the user's bots: the first one, or the first two where one hands to another.</summary>
    public static Workflow Build(string id, IReadOnlyList<Bot> bots, string? agentId)
    {
        var t = All.First(x => x.Id == id);
        var first = bots.Count > 0 ? bots[0].Id : null;
        var second = bots.Count > 1 ? bots[1].Id : first;
        var wf = new Workflow { Name = t.Title, Description = t.Blurb };
        switch (id)
        {
            case "sort":
                wf.Steps =
                [
                    new() { Kind = StepKind.AskModel, Name = "Summary", Text = "Sum up this text in three short bullet points:\n\n{{trigger}}" },
                    new() { Kind = StepKind.Check, Name = "Matters", Text = "{{trigger}}", Check = CheckKind.AskModel,
                        CheckValue = "Does this need someone to act on it soon?" },
                    new() { Kind = StepKind.Approval, Name = "My OK", Text = "Post this summary?\n\n{{Summary}}", WaitHours = 4 },
                    new() { Kind = StepKind.Send, Name = "Post", BotId = first, Text = "Needs attention:\n\n{{Summary}}" },
                ];
                break;
            case "brief":
                wf.Trigger = new Routine { Name = t.Title, Trigger = TriggerKind.Schedule, Schedule = RoutineSchedule.Weekdays, TimeOfDay = "07:30" };
                wf.Steps =
                [
                    new() { Kind = StepKind.AskBot, Name = "Brief", BotId = first,
                        Text = "Give me a short brief for {{date}}: what's on my calendar today, anything urgent waiting for me, and my open tasks. Five bullet points at most." },
                    new() { Kind = StepKind.Send, Name = "Post", BotId = first, Text = "Your brief for {{date}}:\n\n{{Brief}}" },
                ];
                break;
            case "reply":
                wf.Steps =
                [
                    new() { Kind = StepKind.AskModel, Name = "Draft", Text = "Write a short, friendly reply to this message. Give only the reply.\n\n{{trigger}}" },
                    new() { Kind = StepKind.Approval, Name = "My OK", Text = "Use this reply?\n\n{{Draft}}", WaitHours = 4 },
                    new() { Kind = StepKind.Send, Name = "Share", BotId = first, Text = "Reply ready to send:\n\n{{Draft}}" },
                ];
                break;
            case "research":
                wf.Steps =
                [
                    new() { Kind = StepKind.AskBot, Name = "Research", BotId = first,
                        Text = "Look into this and list the key facts, with sources where you can:\n\n{{trigger}}" },
                    new() { Kind = StepKind.AskBot, Name = "Write-up", BotId = second, Text = "Write a short, clear post from these notes:\n\n{{Research}}" },
                    new() { Kind = StepKind.Send, Name = "Post", BotId = second, Text = "{{Write-up}}" },
                ];
                break;
            case "agent":
                wf.Steps =
                [
                    new() { Kind = StepKind.CodingAgent, Name = "Fix", AgentId = agentId ?? "",
                        Text = "Fix the problem described here, run the tests, and say what you changed:\n\n{{trigger}}" },
                    new() { Kind = StepKind.Send, Name = "Report", BotId = first, Text = "The coding agent finished:\n\n{{Fix}}" },
                ];
                break;
        }
        return wf;
    }
}
