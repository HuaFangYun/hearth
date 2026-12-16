using Hearth.Core.Models;

namespace Hearth.Core.Services.Mail;

/// <summary>
/// Keeps what Hearth copies from Outlook (classic) on this computer, and anything written from it, on local models when
/// <see cref="OutlookMailSettings.LocalModelsOnly"/> is on (the default). A chat that has had Outlook content is marked
/// (<see cref="Conversation.HasOutlookContent"/>). While Hearth works on a marked chat, every model call in that work
/// goes only to servers on this computer or the local network: cloud backup servers are skipped and a cloud server is
/// refused (<see cref="Llm.FailoverLlmClient"/>, <see cref="Llm.LlmClientFactory"/>).
/// </summary>
public static class OutlookPrivacy
{
    /// <summary>One piece of work (a reply, a routine run, a bot's answer to another bot). Nested work points to its caller.</summary>
    private sealed class Scope(Scope? parent, Conversation? conv, bool localOnly)
    {
        public Scope? Parent { get; } = parent;
        public Conversation? Conversation { get; } = conv;
        public bool LocalOnly { get; } = localOnly;
        public volatile bool On;
    }

    private static readonly AsyncLocal<Scope?> Current = new();

    /// <summary>True while work that holds Outlook content runs: model calls must stay on local servers.</summary>
    public static bool Active => Current.Value?.On == true;

    /// <summary>
    /// Starts work on <paramref name="conv"/>. It's held to local models when the conversation already has Outlook
    /// content, or when it's nested in work that does (the content flows in, so the conversation is marked too).
    /// </summary>
    public static IDisposable Enter(AppSettings settings, Conversation? conv)
    {
        var parent = Current.Value;
        var scope = new Scope(parent, conv, settings.OutlookMail.LocalModelsOnly);
        if (parent?.On == true && conv is not null) conv.HasOutlookContent = true;
        scope.On = scope.LocalOnly && (parent?.On == true || conv?.HasOutlookContent == true);
        Current.Value = scope;
        return new Restore(parent);
    }

    /// <summary>Work with no conversation of its own (meeting notes from an Outlook event): held to local models when <paramref name="on"/>.</summary>
    public static IDisposable Enter(bool on)
    {
        var parent = Current.Value;
        Current.Value = new Scope(parent, null, on) { On = on || parent?.On == true };
        return new Restore(parent);
    }

    /// <summary>
    /// Outlook content just came into <paramref name="conv"/> (a mailbox_ tool's result, a routine's Outlook trigger).
    /// Marks it, and holds the rest of this work, and the work that's waiting on it (a bot that messaged this one), to
    /// local models: their conversations are marked too, since the answer flows back to them.
    /// </summary>
    public static void Mark(AppSettings settings, Conversation conv)
    {
        conv.HasOutlookContent = true;
        for (var s = Current.Value; s is not null; s = s.Parent)
        {
            if (s.Conversation is { } c) c.HasOutlookContent = true;
            if (s.LocalOnly || settings.OutlookMail.LocalModelsOnly) s.On = true;
        }
    }

    /// <summary>Whether a model server may see Outlook content under these settings.</summary>
    public static bool Allows(AppSettings settings, ProviderProfile? server) =>
        !settings.OutlookMail.LocalModelsOnly || Personas.IsLocal(server);

    /// <summary>Why a tool won't hand Outlook content to <paramref name="server"/>; null when it may.</summary>
    public static string? Refusal(AppSettings settings, ProviderProfile? server) => Allows(settings, server) ? null
        : $"Outlook on this PC is limited to local models, and this chat runs on {server?.Name ?? "a cloud model"}, which is " +
          "a cloud service. Tell the user: to use their Outlook mail or calendar, give this bot a model on this computer or " +
          "their network (Bots → bot → Profile → Model), or turn off \"Only local models\" under Connections → Microsoft → " +
          "Outlook on this PC if their organization allows that model for their mail.";

    /// <summary>The error when work holding Outlook content would reach a cloud server.</summary>
    public static string CloudBlocked(string server) =>
        $"This chat has content from Outlook on this PC, which stays on local models, so it wasn't sent to {server} (a cloud " +
        "service). Use a model on this computer or your network for this bot, or start a new chat. (Connections → " +
        "Microsoft → Outlook on this PC → Only local models.)";

    /// <summary>The error when work holding Outlook content would hand a job to another agent (Claude Code, Copilot…).</summary>
    public static string AgentBlocked(string agent) =>
        $"This chat has content from Outlook on this PC, which stays on local models, so it wasn't handed to {agent}: other " +
        "agents run on their own vendors' models, which Hearth can't hold to this computer. Tell the user: start the job " +
        "from a new chat without Outlook content, or from Bots → Other agents. (Connections → Microsoft → Outlook on this " +
        "PC → Only local models.)";

    private sealed class Restore(Scope? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}
