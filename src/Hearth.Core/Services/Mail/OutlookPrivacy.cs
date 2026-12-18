using Hearth.Core.Models;

namespace Hearth.Core.Services.Mail;

/// <summary>What keeps a chat on local models.</summary>
[Flags]
public enum PrivateContent
{
    None = 0,
    /// <summary>Mail or calendar from Outlook (classic) on this computer.</summary>
    Outlook = 1,
    /// <summary>A picture of the screen, where anything could be in view.</summary>
    Screen = 2,
}

/// <summary>
/// Keeps what Hearth copies from Outlook (classic) on this computer, and anything written from it, on local models when
/// <see cref="OutlookMailSettings.LocalModelsOnly"/> is on (the default). A chat that has had Outlook content is marked
/// (<see cref="Conversation.HasOutlookContent"/>). While Hearth works on a marked chat, every model call in that work
/// goes only to servers on this computer or the local network: cloud backup servers are skipped and a cloud server is
/// refused (<see cref="Llm.FailoverLlmClient"/>, <see cref="Llm.LlmClientFactory"/>). Chats with a picture of the screen
/// (<see cref="Conversation.HasScreenContent"/>) follow the same rule, with their own switch
/// (<see cref="DesktopAppSettings.ScreenToLocalModelsOnly"/>).
/// </summary>
public static class OutlookPrivacy
{
    /// <summary>One piece of work (a reply, a routine run, a bot's answer to another bot). Nested work points to its caller.</summary>
    private sealed class Scope(Scope? parent, Conversation? conv, PrivateContent localOnly)
    {
        public Scope? Parent { get; } = parent;
        public Conversation? Conversation { get; } = conv;
        /// <summary>The kinds of content the settings keep on local models.</summary>
        public PrivateContent LocalOnly { get; } = localOnly;
        /// <summary>The kinds this work holds and must keep on local models.</summary>
        public volatile PrivateContent Held;
    }

    private static readonly AsyncLocal<Scope?> Current = new();

    /// <summary>True while work that holds Outlook content or a picture of the screen runs: model calls must stay on local servers.</summary>
    public static bool Active => Held != PrivateContent.None;

    private static PrivateContent Held => Current.Value?.Held ?? PrivateContent.None;

    private static PrivateContent LocalOnly(AppSettings settings) =>
        (settings.OutlookMail.LocalModelsOnly ? PrivateContent.Outlook : 0) | (settings.Desktop.ScreenToLocalModelsOnly ? PrivateContent.Screen : 0);

    private static PrivateContent In(Conversation? conv) =>
        (conv?.HasOutlookContent == true ? PrivateContent.Outlook : 0) | (conv?.HasScreenContent == true ? PrivateContent.Screen : 0);

    private static void Add(Conversation conv, PrivateContent kinds)
    {
        if (kinds.HasFlag(PrivateContent.Outlook)) conv.HasOutlookContent = true;
        if (kinds.HasFlag(PrivateContent.Screen)) conv.HasScreenContent = true;
    }

    /// <summary>
    /// Whether <paramref name="conv"/> has content these settings keep on local models. Such a chat also stays out of chat
    /// search, chat apps, notifications and webhooks, and nothing is learned from it automatically.
    /// </summary>
    public static bool KeepsLocal(AppSettings settings, Conversation? conv) => (In(conv) & LocalOnly(settings)) != 0;

    /// <summary>Marks a chat saved by work that holds private content with the same content; returns what it's marked with.</summary>
    public static PrivateContent MarkSaved(Conversation conv)
    {
        Add(conv, Held);
        return In(conv);
    }

    /// <summary>The private content <paramref name="conv"/> and the current work hold (to mark what they write).</summary>
    public static PrivateContent Holding(Conversation? conv) => In(conv) | Held;

    /// <summary>
    /// Content of <paramref name="kinds"/> read back into this work (from a dashboard that holds some): the chat and the
    /// work waiting on it hold it now, like <see cref="Mark(AppSettings, Conversation)"/>.
    /// </summary>
    public static void Mark(AppSettings settings, Conversation conv, PrivateContent kinds)
    {
        Add(conv, kinds);
        for (var s = Current.Value; s is not null; s = s.Parent)
        {
            if (s.Conversation is { } c) Add(c, kinds);
            s.Held |= kinds & (s.LocalOnly | LocalOnly(settings));
        }
    }

    /// <summary>Why content of <paramref name="kinds"/> can't go to <paramref name="server"/>; null when it may.</summary>
    public static string? Refusal(AppSettings settings, ProviderProfile? server, PrivateContent kinds) =>
        (kinds & LocalOnly(settings)) == PrivateContent.None || Personas.IsLocal(server) ? null
        : $"It holds {(kinds.HasFlag(PrivateContent.Outlook) ? "content from Outlook on this PC" : "a picture of the user's screen")}, " +
          $"which stays on local models, and this chat runs on {server?.Name ?? "a cloud model"}. The user can open it in Hearth themselves.";

    /// <summary>Marks a chat that an older copy of was marked with <paramref name="kinds"/>.</summary>
    public static void MarkAgain(Conversation conv, PrivateContent kinds) => Add(conv, kinds);

    /// <summary>
    /// Starts work on <paramref name="conv"/>. It's held to local models when the conversation already has private
    /// content, or when it's nested in work that does (the content flows in, so the conversation is marked too).
    /// </summary>
    public static IDisposable Enter(AppSettings settings, Conversation? conv)
    {
        var parent = Current.Value;
        var flowsIn = parent?.Held ?? PrivateContent.None;
        if (conv is not null) Add(conv, flowsIn);
        var localOnly = LocalOnly(settings);
        Current.Value = new Scope(parent, conv, localOnly) { Held = (flowsIn | In(conv)) & localOnly };
        return new Restore(parent);
    }

    /// <summary>Work with no conversation of its own (meeting notes from an Outlook event): held to local models when <paramref name="on"/>.</summary>
    public static IDisposable Enter(bool on)
    {
        var parent = Current.Value;
        var kinds = on ? PrivateContent.Outlook : PrivateContent.None;
        Current.Value = new Scope(parent, null, kinds) { Held = kinds | (parent?.Held ?? PrivateContent.None) };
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
            if (s.LocalOnly.HasFlag(PrivateContent.Outlook) || settings.OutlookMail.LocalModelsOnly) s.Held |= PrivateContent.Outlook;
        }
    }

    /// <summary>Whether a model server may see Outlook content under these settings.</summary>
    public static bool Allows(AppSettings settings, ProviderProfile? server) =>
        !settings.OutlookMail.LocalModelsOnly || Personas.IsLocal(server);

    /// <summary>Why a tool won't hand Outlook content to <paramref name="server"/>; null when it may.</summary>
    public static string? Refusal(AppSettings settings, ProviderProfile? server) => Allows(settings, server) ? null
        : $"Outlook on this PC is limited to local models, and this chat runs on {server?.Name ?? "a cloud model"}, which is " +
          "a cloud service. Tell the user: to use their Outlook mail or calendar, give this bot a model on this computer or " +
          "their network (Bots → bot → Profile → Model), or turn off \"Only local models\" under Settings → Microsoft 365 and Outlook → " +
          "Outlook on this PC if their organization allows that model for their mail.";

    /// <summary>What the current work holds, and where its switch is: for messages. Outlook first when it holds both.</summary>
    private static (string what, string where, string without) Why => Held == PrivateContent.Screen
        ? ("a picture of your screen", "Settings → Desktop app → Only local models", "a picture of the screen")
        : ("content from Outlook on this PC", "Settings → Microsoft 365 and Outlook → Outlook on this PC → Only local models", "Outlook content");

    /// <summary>The error when work holding private content would reach a cloud server.</summary>
    public static string CloudBlocked(string server) =>
        $"This chat has {Why.what}, which stays on local models, so it wasn't sent to {server} (a cloud service). Use a model " +
        $"on this computer or your network for this bot, or start a new chat. ({Why.where}.)";

    /// <summary>The note on a reply when a local server answered in place of a cloud one for that reason.</summary>
    public static string AnsweredLocally(string server, string? model, string instead) =>
        $"This chat has {Why.what}, which stays on local models, so {server} ({model}) answered instead of {instead}.";

    /// <summary>The error when work holding private content would hand a job to another agent (Claude Code, Copilot…).</summary>
    public static string AgentBlocked(string agent) =>
        $"This chat has {Why.what}, which stays on local models, so it wasn't handed to {agent}: other agents run on their " +
        "own vendors' models, which Hearth can't hold to this computer. Tell the user: start the job from a new chat without " +
        $"{Why.without}, or from Bots → Other agents. ({Why.where}.)";

    private sealed class Restore(Scope? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}
