namespace Hearth.Core.Models;

public enum ProviderKind
{
    /// <summary>Ollama native API (http://host:11434).</summary>
    Ollama,
    /// <summary>Any OpenAI-compatible server: LM Studio, llama.cpp server, vLLM, Jan, LocalAI, OpenAI, OpenRouter, Groq…</summary>
    OpenAICompatible,
    /// <summary>Claude via the Anthropic API (API key from console.anthropic.com).</summary>
    Anthropic,
    /// <summary>Claude via the local Claude Code CLI, using your Claude subscription login (desktop only).</summary>
    ClaudeCode,
}

public sealed class ProviderProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Ollama";
    public ProviderKind Kind { get; set; } = ProviderKind.Ollama;
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string? ApiKey { get; set; }
    public string? DefaultModel { get; set; }
    /// <summary>Optional prices (USD per million tokens) for cloud servers, for cost estimates.</summary>
    public decimal? InputPricePerMillion { get; set; }
    public decimal? OutputPricePerMillion { get; set; }
    /// <summary>The models' context window in tokens (null = a default for the kind of server); long chats are
    /// summarized to fit.</summary>
    public int? ContextTokens { get; set; }
    /// <summary>More API keys for the same server: calls take turns and move on when one is rate-limited
    /// (encrypted at rest).</summary>
    public List<string> ExtraApiKeys { get; set; } = [];

    /// <summary>This server with a different API key (for key pools).</summary>
    public ProviderProfile WithKey(string key) => new()
    {
        Id = Id, Name = Name, Kind = Kind, BaseUrl = BaseUrl, ApiKey = key, DefaultModel = DefaultModel,
        InputPricePerMillion = InputPricePerMillion, OutputPricePerMillion = OutputPricePerMillion, ContextTokens = ContextTokens,
    };
}

public sealed class AppSettings
{
    public List<ProviderProfile> Providers { get; set; } =
    [
        new() { Name = "Ollama", Kind = ProviderKind.Ollama, BaseUrl = "http://localhost:11434" },
        new() { Name = "LM Studio", Kind = ProviderKind.OpenAICompatible, BaseUrl = "http://localhost:1234/v1" },
    ];
    public string? ActiveProviderId { get; set; }
    public string DefaultPersonaId { get; set; } = Personas.Default.Id;
    public double Temperature { get; set; } = 0.7;
    public int MaxTokens { get; set; } = 2048;
    /// <summary>When a reply hits the length limit, ask the model to continue it (up to twice) instead of stopping mid-sentence.</summary>
    public bool ContinueCutOffReplies { get; set; } = true;
    /// <summary>Check answers against their sources before showing them (one or two extra model turns).</summary>
    public AnswerCheck CheckAnswers { get; set; } = AnswerCheck.AfterResearch;
    /// <summary>Context window requested from Ollama (num_ctx). 0 = server default.</summary>
    public int ContextLength { get; set; } = 8192;
    public bool ShowThinking { get; set; } = true;
    /// <summary>Optional self-hosted SearXNG instance for the DeepSearch toggle, e.g. http://localhost:8080.</summary>
    public string? SearxngUrl { get; set; }
    public int SearchResultCount { get; set; } = 5;
    public string? CustomSystemPrompt { get; set; }
    /// <summary>Backup model servers, tried in order when the active one can't be reached.</summary>
    public List<string> FallbackProviderIds { get; set; } = [];
    /// <summary>Permission overrides keyed "area.read"/"area.write" (see PermissionCatalog).</summary>
    public Dictionary<string, PermissionLevel> Permissions { get; set; } = [];
    public bool AutoTitle { get; set; } = true;
    /// <summary>After a reply, the model guesses your next message; it shows in the empty message box and Tab takes it.</summary>
    public bool SuggestNextMessage { get; set; } = true;
    /// <summary>How the sidebar groups chats: "time", "person", "topic" or "project".</summary>
    public string ChatGroupBy { get; set; } = "time";

    public ToolSettings Tools { get; set; } = new();
    public bool MemoryEnabled { get; set; } = true;
    /// <summary>In plain chats, quietly pick out things worth remembering after each reply.</summary>
    public bool MemoryAutoLearn { get; set; } = true;
    /// <summary>Find memories and past chats by meaning, not just matching words (needs an embedding model).</summary>
    public bool RecallByMeaning { get; set; } = true;
    public SkillLearningSettings SkillLearning { get; set; } = new();
    public Services.HeartbeatSettings Heartbeat { get; set; } = new();
    public Services.NotificationSettings Notifications { get; set; } = new();
    public Services.ApiSettings Api { get; set; } = new();
    public List<Services.OutgoingWebhook> Webhooks { get; set; } = [];
    public Services.BackupSettings Backup { get; set; } = new();
    /// <summary>First-run setup finished (or skipped because Hearth was already in use).</summary>
    public bool SetupDone { get; set; }
    /// <summary>The "Get started" checklist on the Inbox was closed.</summary>
    public bool GetStartedHidden { get; set; }
    /// <summary>A marking banner across the top of the app and on exports (for example CUI).</summary>
    public MarkingSettings Marking { get; set; } = new();
    /// <summary>The company templates bots' Word and PowerPoint files start from (Library → Files → Templates).</summary>
    public TemplateSettings Templates { get; set; } = new();
    /// <summary>Text size, line spacing, font and link underlines, for easier reading (Settings → Appearance).</summary>
    public ReadingSettings Reading { get; set; } = new();
    /// <summary>Bots act on clear next steps without asking, schedule their own follow-ups and hand big jobs to tasks.</summary>
    public bool TakeInitiative { get; set; } = true;
    /// <summary>Other computers bots may run commands on over SSH.</summary>
    public List<Tools.RemoteHost> RemoteHosts { get; set; } = [];
    public DocumentSettings Documents { get; set; } = new();
    public ImageGenSettings ImageGen { get; set; } = new();
    public VoiceSettings Voice { get; set; } = new();
    public ObsidianSettings Obsidian { get; set; } = new();
    public MeetingSettings Meetings { get; set; } = new();
    public OutlookMailSettings OutlookMail { get; set; } = new();
    public DesktopAppSettings Desktop { get; set; } = new();
    public Services.UpdateSettings Updates { get; set; } = new();
    public ModelRoutingSettings ModelRouting { get; set; } = new();
    /// <summary>"Always allow": bot id (or "hearth") → tools that bot may run without asking, chosen on approval cards.</summary>
    public Dictionary<string, List<string>> AlwaysAllow { get; set; } = [];
    public BriefingSettings Briefing { get; set; } = new();
    public CheckInSettings CheckIns { get; set; } = new();
    public TeachingSettings Teaching { get; set; } = new();
    /// <summary>Other AI agents on this computer (Hermes, Claude Code…) that Hearth and its bots can hand work to.</summary>
    public AgentsSettings Agents { get; set; } = new();
    /// <summary>Reaching Hearth from a phone away from home (Cloudflare quick tunnel).</summary>
    public Services.Phone.RemoteAccessSettings RemoteAccess { get; set; } = new();
    /// <summary>The starter skills were added (once; deleted ones aren't brought back on their own).</summary>
    public bool StarterSkillsAdded { get; set; }
    public SelfCheckSettings SelfCheck { get; set; } = new();
    public List<McpServerConfig> McpServers { get; set; } = [];
    /// <summary>Max bot replies triggered by one user message in a group (stops bots looping).</summary>
    public int MaxBotHops { get; set; } = 8;
    /// <summary>Who answers new chats: null = the coordinator (Mai, the chief of staff) when there is one; "" = plain Hearth;
    /// otherwise that bot's id.</summary>
    public string? DefaultBotId { get; set; }
    public TeamworkSettings Teamwork { get; set; } = new();
    public ComputerSettings Computer { get; set; } = new();
    public GoogleSettings Google { get; set; } = new();
    /// <summary>How the app looks: light/dark mode, color theme and accent.</summary>
    public ThemeSettings Theme { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore]
    public ProviderProfile ActiveProvider =>
        Providers.FirstOrDefault(p => p.Id == ActiveProviderId) ?? Providers.FirstOrDefault()
        ?? new ProviderProfile();

    /// <summary>The server a bot runs on: its own choice if that server still exists, otherwise the active one.</summary>
    public ProviderProfile ProviderFor(Bot? bot) =>
        bot?.ProviderId is { } id && Providers.FirstOrDefault(p => p.Id == id) is { } own ? own : ActiveProvider;
}

/// <summary>
/// A marking shown in a banner across the top of every page and at the top of exported chats. HEARTH_MARKING (and
/// HEARTH_MARKING_COLOR) set by IT take its place and can't be changed in the app.
/// </summary>
public sealed class MarkingSettings
{
    /// <summary>The banner text, for example CUI. Empty: no banner.</summary>
    public string Text { get; set; } = "";
    /// <summary>green, purple, blue, red, orange or yellow.</summary>
    public string Color { get; set; } = "green";

    public static readonly string[] Colors = ["green", "purple", "blue", "red", "orange", "yellow"];

    /// <summary>The marking in force: IT's from the environment if set, else this one. Null when there's none.</summary>
    public (string Text, string Color, bool SetByIt)? Effective()
    {
        var it = Environment.GetEnvironmentVariable("HEARTH_MARKING");
        if (!string.IsNullOrWhiteSpace(it))
        {
            var color = Environment.GetEnvironmentVariable("HEARTH_MARKING_COLOR")?.Trim().ToLowerInvariant();
            return (it.Trim(), Colors.Contains(color) ? color! : "green", true);
        }
        return string.IsNullOrWhiteSpace(Text) ? null : (Text.Trim(), Colors.Contains(Color) ? Color : "green", false);
    }
}

/// <summary>Default templates for the Word and PowerPoint files bots make (a program workspace can choose its own).</summary>
public sealed class TemplateSettings
{
    /// <summary>Workspace path of a .dotx or .docx file; empty: Hearth's own look.</summary>
    public string WordTemplate { get; set; } = "";
    /// <summary>Workspace path of a .potx or .pptx file; empty: Hearth's own look.</summary>
    public string PowerPointTemplate { get; set; } = "";
}

/// <summary>Settings → Appearance → Text and reading. Applies on every device, like the theme.</summary>
public sealed class ReadingSettings
{
    /// <summary>The sizes offered, in percent of the standard size.</summary>
    public static readonly int[] Sizes = [90, 100, 112, 125, 150];
    /// <summary>Text size in percent of the standard size (80–200).</summary>
    public int TextSize { get; set; } = 100;
    /// <summary>"normal", or "roomy" for more space between lines and paragraphs.</summary>
    public string Spacing { get; set; } = "normal";
    /// <summary>"standard", "legible" (wider letters that are hard to mix up) or "serif".</summary>
    public string Font { get; set; } = "standard";
    /// <summary>Underline links in text, so they don't stand out by color alone.</summary>
    public bool UnderlineLinks { get; set; }

    public int Size => Math.Clamp(TextSize, 80, 200);
    public bool IsDefault => Size == 100 && Spacing != "roomy" && Font is not ("legible" or "serif") && !UnderlineLinks;
    /// <summary>What the page script applies (see hearth.js).</summary>
    public object ForJs() => new
    {
        size = Size,
        spacing = Spacing == "roomy" ? "roomy" : "normal",
        font = Font is "legible" or "serif" ? Font : "standard",
        underline = UnderlineLinks,
    };
    public string Key => $"{Size}|{Spacing}|{Font}|{UnderlineLinks}";
}

public sealed class ThemeSettings
{
    /// <summary>"system" (follow the device), "light" or "dark".</summary>
    public string Mode { get; set; } = "system";
    /// <summary>
    /// Color theme id (see ThemeCatalog in Hearth.UI): "hearth" is the default, following the flame icon; "custom" uses
    /// <see cref="CustomDark"/> and <see cref="CustomLight"/>.
    /// </summary>
    public string Palette { get; set; } = "hearth";
    /// <summary>Optional custom accent color (#rrggbb) used instead of the theme's own.</summary>
    public string? Accent { get; set; }
    /// <summary>The person's own theme in dark mode: CSS color variable (e.g. "--bg") → #rrggbb.</summary>
    public Dictionary<string, string> CustomDark { get; set; } = [];
    /// <summary>The person's own theme in light mode.</summary>
    public Dictionary<string, string> CustomLight { get; set; } = [];
    /// <summary>Set once someone picks a theme here (older per-device choices are carried over until then).</summary>
    public bool Chosen { get; set; }
}

public sealed class ToolSettings
{
    /// <summary>After reading web pages, email and the like, ask before actions that change things.</summary>
    public bool GuardUntrustedContent { get; set; } = true;
    /// <summary>
    /// Before a bot changes a file that already exists (write_file, edit_document, make_document over a file), show the
    /// changes and ask, even when files may change without asking. Chats only: routines and tasks aren't held up.
    /// </summary>
    public bool ReviewFileChanges { get; set; }
    /// <summary>Default state of the Tools toggle in the composer.</summary>
    public bool EnabledByDefault { get; set; } = true;
    public List<string> DisabledTools { get; set; } = [];
    /// <summary>Skip the approval prompt for tools that can change things (Python, write-capable MCP tools).</summary>
    public bool AutoApproveAll { get; set; }
    public bool PythonEnabled { get; set; }
    public string PythonPath { get; set; } = "";
    public int MaxRounds { get; set; } = 12;
    /// <summary>Tool rounds per reply in code sessions (exploring and fixing code takes many steps).</summary>
    public int CodeMaxRounds { get; set; } = 60;
    public SandboxSettings Sandbox { get; set; } = new();
    /// <summary>How many helper agents (delegate_task) may work at the same time; 0 turns helpers off.</summary>
    public int MaxHelpers { get; set; } = 3;
    /// <summary>
    /// Offer each reply only the tools it's likely to need (core tools always; email, calendar, documents… when the
    /// conversation is about them; the rest on request). Much faster on local models with many integrations.
    /// </summary>
    public bool PickToolsPerMessage { get; set; } = true;
}

/// <summary>Where bots run code: a Docker container (no approval needed) instead of directly on this computer.</summary>
public sealed class SandboxSettings
{
    /// <summary>Run Python and commands in a container when Docker is installed.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>Image for code (a project folder can use its own, e.g. mcr.microsoft.com/dotnet/sdk:10.0).</summary>
    public string Image { get; set; } = "python:3.12-slim";
    /// <summary>Internet access inside the sandbox (for pip/npm/nuget installs).</summary>
    public bool Network { get; set; } = true;
    public int MemoryMb { get; set; } = 2048;
}

public sealed class DocumentSettings
{
    /// <summary>Embedding model on the active provider, e.g. nomic-embed-text (ollama pull nomic-embed-text).</summary>
    public string EmbeddingModel { get; set; } = "nomic-embed-text";
    public int TopK { get; set; } = 6;
    public int ChunkSize { get; set; } = 1200;
    /// <summary>Attached documents shorter than this are pasted into the message instead of indexed.</summary>
    public int InlineLimit { get; set; } = 16000;
}

public enum ImageBackend { None, Automatic1111, ComfyUI }

public sealed class ImageGenSettings
{
    public ImageBackend Backend { get; set; } = ImageBackend.None;
    /// <summary>A1111/Forge: http://localhost:7860 · ComfyUI: http://localhost:8188</summary>
    public string Url { get; set; } = "http://localhost:7860";
    /// <summary>Checkpoint file name (required for ComfyUI, optional for A1111).</summary>
    public string? Model { get; set; }
    public int Width { get; set; } = 1024;
    public int Height { get; set; } = 1024;
    public int Steps { get; set; } = 25;
    public double CfgScale { get; set; } = 6.5;
    public string NegativePrompt { get; set; } = "blurry, low quality, watermark, text";
}

public enum AnswerCheck { Off, AfterResearch, AnyTools }

/// <summary>Automatic model choice: a fast model for everyday messages, a strong one for hard work.</summary>
public sealed class ModelRoutingSettings
{
    public bool Enabled { get; set; }
    public string? FastProviderId { get; set; }
    public string FastModel { get; set; } = "";
    public string? StrongProviderId { get; set; }
    public string StrongModel { get; set; } = "";
    /// <summary>Optional: a model that can see pictures, used when a message has one or a screenshot comes back.</summary>
    public string? VisionProviderId { get; set; }
    public string VisionModel { get; set; } = "";
}

/// <summary>How Hearth helps you teach it: offers to make repeated requests skills or routines, and a weekly recap.</summary>
public sealed class TeachingSettings
{
    /// <summary>Offer to make a request that keeps coming up into a skill or a routine.</summary>
    public bool Nudges { get; set; } = true;
    /// <summary>What Hearth learned this week, sent once a week (in Hearth, by push and to chat apps that get routine results).</summary>
    public bool WeeklyRecap { get; set; } = true;
    public DayOfWeek RecapDay { get; set; } = DayOfWeek.Sunday;
    /// <summary>Local time, HH:mm.</summary>
    public string RecapTime { get; set; } = "18:00";
    public DateTimeOffset? LastRecap { get; set; }
    /// <summary>Offers turned down with "Not now" (their keys), so they aren't made again.</summary>
    public List<string> DismissedNudges { get; set; } = [];
}

/// <summary>Check-ins: short, friendly messages from your lead bot — a morning hello and an evening "how did it go?".</summary>
public sealed class CheckInSettings
{
    public bool Morning { get; set; }
    /// <summary>Local time, HH:mm.</summary>
    public string MorningTime { get; set; } = "08:30";
    public bool Evening { get; set; }
    public string EveningTime { get; set; } = "20:30";
    /// <summary>Who checks in (null = the default bot, else the coordinator).</summary>
    public string? BotId { get; set; }
    public string? MorningRoutineId { get; set; }
    public string? EveningRoutineId { get; set; }
}

/// <summary>The morning brief: a routine Hearth keeps on the chosen bot, built from these choices.</summary>
public sealed class BriefingSettings
{
    public bool Enabled { get; set; }
    /// <summary>Local time, HH:mm.</summary>
    public string Time { get; set; } = "07:00";
    /// <summary>Weekdays only (otherwise every day).</summary>
    public bool WeekdaysOnly { get; set; } = true;
    /// <summary>The bot that writes it (null: the coordinator, or the first bot).</summary>
    public string? BotId { get; set; }
    public bool Calendar { get; set; } = true;
    public bool Email { get; set; } = true;
    public bool Tasks { get; set; } = true;
    /// <summary>New job openings matching <see cref="JobCriteria"/>.</summary>
    public bool Jobs { get; set; }
    public string JobCriteria { get; set; } = "";
    public bool News { get; set; }
    public string NewsTopics { get; set; } = "";
    public bool Weather { get; set; }
    public string Location { get; set; } = "";
    /// <summary>What Hearth learned since the last brief, so mistakes are caught early.</summary>
    public bool Learned { get; set; } = true;
    /// <summary>Anything else to include, in the user's words.</summary>
    public string Extra { get; set; } = "";
    /// <summary>The routine Hearth made for it (so it's updated, not duplicated).</summary>
    public string? RoutineId { get; set; }
}

/// <summary>Nightly self-check: a few quick test questions to catch a model or server getting worse.</summary>
/// <summary>How the coordinator runs the team on bigger requests.</summary>
public sealed class TeamworkSettings
{
    /// <summary>Before answering, the coordinator decides: answer itself, hand to one specialist, or split the work.</summary>
    public bool Plan { get; set; } = true;
    /// <summary>Team answers that matter get checked by the reviewer (Critic) and fixed before the final answer.</summary>
    public bool Review { get; set; } = true;
    /// <summary>Most specialists on one request.</summary>
    public int MaxSpecialists { get; set; } = 3;
}

public sealed class SelfCheckSettings
{
    public bool Enabled { get; set; }
    /// <summary>Local time, HH:mm.</summary>
    public string Time { get; set; } = "03:30";
    /// <summary>Alert (Activity → problem, and a phone notification if set up) when results drop.</summary>
    public bool Alert { get; set; } = true;
    /// <summary>Also run the slow checks: web research with the answer check, and a team hand-off (several minutes).</summary>
    public bool Thorough { get; set; }
}

public sealed class VoiceSettings
{
    /// <summary>OpenAI-compatible speech-to-text server (faster-whisper-server/speaches, LocalAI…). Empty = on-device recognition.</summary>
    public string? SttUrl { get; set; }
    public string SttModel { get; set; } = "Systran/faster-whisper-small";
    /// <summary>OpenAI-compatible text-to-speech server (Kokoro-FastAPI, LocalAI…). Empty = system voices.</summary>
    public string? TtsUrl { get; set; }
    public string TtsModel { get; set; } = "kokoro";
    public string TtsVoice { get; set; } = "af_heart";
    /// <summary>
    /// With no TTS server: the system voice to read aloud with, by name (as the browser or computer lists it). Empty or
    /// not on this device = its default voice for <see cref="Language"/>.
    /// </summary>
    public string? SystemVoice { get; set; }
    public bool AutoReadAloud { get; set; }
    public string Language { get; set; } = "en-US";

    /// <summary>These settings with <paramref name="bot"/>'s own voice, when it has one (each bot can sound different).</summary>
    public VoiceSettings For(Bot? bot)
    {
        if (bot is null || (string.IsNullOrWhiteSpace(bot.TtsVoice) && string.IsNullOrWhiteSpace(bot.SystemVoice))) return this;
        var copy = (VoiceSettings)MemberwiseClone();
        if (!string.IsNullOrWhiteSpace(bot.TtsVoice)) copy.TtsVoice = bot.TtsVoice.Trim();
        if (!string.IsNullOrWhiteSpace(bot.SystemVoice)) copy.SystemVoice = bot.SystemVoice;
        return copy;
    }
}

/// <summary>The team's Obsidian vault: a folder of Markdown notes that bots can search, read and write.</summary>
/// <summary>Which Outlook folders are indexed.</summary>
public enum OutlookMailScope
{
    /// <summary>The Inbox (with its subfolders) and Sent Items of the default mailbox.</summary>
    InboxAndSent,
    /// <summary>Every mail folder in the default mailbox except Deleted Items, Junk Email, Drafts, Outbox and sync logs.</summary>
    AllMail,
}

/// <summary>Email from Outlook (classic) on this computer, copied into a local index so bots can search it.</summary>
public sealed class OutlookMailSettings
{
    /// <summary>Markings that keep a message out of the index unless the user changes the list.</summary>
    public static readonly string[] DefaultSkipMarkings = ["CUI", "Controlled Unclassified", "ITAR", "Export Controlled", "NOFORN", "FOUO"];

    /// <summary>Index the mailbox (and offer bots the mailbox_ tools).</summary>
    public bool Enabled { get; set; }
    public OutlookMailScope Folders { get; set; } = OutlookMailScope.InboxAndSent;
    /// <summary>How far back to index, in days.</summary>
    public int Days { get; set; } = 365;
    /// <summary>Look for new mail this often while Outlook is open (0 = only when the user clicks Index now).</summary>
    public int EveryMinutes { get; set; } = 15;
    /// <summary>
    /// Also keep the default calendar, from <see cref="Services.Mail.OutlookMailIndex.CalendarDaysBack"/> days back to
    /// <see cref="Services.Mail.OutlookMailIndex.CalendarDaysAhead"/> ahead (offers bots the calendar tools and the
    /// "Outlook event is coming up" trigger).
    /// </summary>
    public bool Calendar { get; set; } = true;
    /// <summary>
    /// Messages and events with any of these as whole words (in the subject, text, attachment names, categories,
    /// sensitivity label or an event's location) are never copied into Hearth.
    /// </summary>
    public List<string> SkipMarkings { get; set; } = [.. DefaultSkipMarkings];
    /// <summary>
    /// Mail and calendar from Outlook on this PC, and chats that hold them, go only to models on this computer or the
    /// local network, and not to chat apps (<see cref="Services.Mail.OutlookPrivacy"/>).
    /// </summary>
    public bool LocalModelsOnly { get; set; } = true;
}

/// <summary>The desktop app on Windows: its icon by the clock, and asking about part of the screen.</summary>
public sealed class DesktopAppSettings
{
    /// <summary>H for Hearth. (Not Alt+Q: that's the search box in Office.)</summary>
    public const string DefaultShortcut = "Alt+Shift+H";

    /// <summary>Closing the window leaves Hearth running behind its icon, so routines and replies carry on.</summary>
    public bool KeepRunning { get; set; } = true;
    /// <summary>The "still running" message was shown once.</summary>
    public bool KeepRunningExplained { get; set; }
    /// <summary>While the window is closed or behind other apps: approvals, problems, tasks and follow-ups by the clock.</summary>
    public bool Alerts { get; set; } = true;
    /// <summary>A small dock at the top middle of the screen, above other apps: bots, alerts and quick chats.</summary>
    public bool Dock { get; set; }
    /// <summary>The dock shrinks to a thin strip while nothing needs the user.</summary>
    public bool DockTucks { get; set; } = true;
    /// <summary>The strip's color (#rrggbb); null for the theme's.</summary>
    public string? DockStripColor { get; set; }
    /// <summary>The shortcut to ask about part of the screen is on.</summary>
    public bool AskAboutScreen { get; set; } = true;
    public string Shortcut { get; set; } = DefaultShortcut;
    /// <summary>
    /// Chats with a picture of the screen go only to models on this computer or the local network, since anything could
    /// be in view (<see cref="Services.Mail.OutlookPrivacy"/>).
    /// </summary>
    public bool ScreenToLocalModelsOnly { get; set; } = true;
}

public sealed class ObsidianSettings
{
    /// <summary>The team vault: the folder Obsidian opens (the one holding ".obsidian"). Empty = no team vault.</summary>
    public string? VaultPath { get; set; }
    /// <summary>Every bot (and plain chats) can use the team vault, not just bots with the Obsidian ability on.</summary>
    public bool EveryBot { get; set; }
}

/// <summary>Where meeting notes go.</summary>
public enum MeetingNotesDestination
{
    /// <summary>An Obsidian vault: the vault of the bot writing the notes, else the team vault.</summary>
    Obsidian,
    /// <summary>A plain folder on this computer.</summary>
    Folder,
}

/// <summary>Recording this computer's audio for meeting notes.</summary>
public sealed class MeetingSettings
{
    public MeetingNotesDestination SaveTo { get; set; } = MeetingNotesDestination.Obsidian;
    /// <summary>Obsidian: the folder inside the vault for meeting notes.</summary>
    public string VaultFolder { get; set; } = "Meetings";
    /// <summary>Folder: the full path notes are written to.</summary>
    public string? FolderPath { get; set; }
    /// <summary>Also record the microphone (your own voice), not only what the computer plays.</summary>
    public bool Microphone { get; set; } = true;
    /// <summary>Keep the audio next to the notes. Off: it's deleted once the transcript is saved.</summary>
    public bool KeepAudio { get; set; }
    /// <summary>Save the full transcript as its own note, linked from the meeting notes.</summary>
    public bool SaveTranscript { get; set; } = true;
    /// <summary>Recording stops by itself after this long, in case it's forgotten.</summary>
    public int MaxMinutes { get; set; } = 240;
    /// <summary>
    /// After notes from a meeting in the Outlook calendar on this PC, the email assistant (a bot with Outlook on this
    /// PC) offers to draft the follow-up email to the invitees.
    /// </summary>
    public bool OfferFollowUp { get; set; } = true;
    /// <summary>The bot that writes notes for recordings started from the record button; null = the first bot with the
    /// Meeting notes ability.</summary>
    public string? BotId { get; set; }
}

public enum McpTransport { Stdio, Http }

public sealed class McpServerConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "server";
    public McpTransport Transport { get; set; } = McpTransport.Stdio;
    public string Command { get; set; } = "";
    /// <summary>Space-separated; quote arguments that contain spaces.</summary>
    public string Arguments { get; set; } = "";
    public Dictionary<string, string> Environment { get; set; } = [];
    public string Url { get; set; } = "";
    public Dictionary<string, string> Headers { get; set; } = [];
    /// <summary>HTTP servers that sign people in (MCP authorization): the OAuth client id registered for Hearth. Empty = no sign-in.</summary>
    public string OAuthClientId { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>Run this server's tools without asking.</summary>
    public bool AutoApprove { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public string Fingerprint => System.Text.Json.JsonSerializer.Serialize(this);
}

/// <summary>The bots' shared computer: a persistent browser profile plus a workspace folder.</summary>
public sealed class ComputerSettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>Run the browser without a window. Use "Show browser" on the Computer page to sign in to sites.</summary>
    public bool Headless { get; set; } = true;
    /// <summary>"" = Playwright's Chromium; "chrome" or "msedge" = your installed browser.</summary>
    public string Channel { get; set; } = "";
    /// <summary>Let bots click and type in the browser without asking each time.</summary>
    public bool AutoApproveActions { get; set; }
    /// <summary>Refuse to type into password / payment fields (off: bots may, e.g. to log in for you).</summary>
    public bool ProtectSensitiveFields { get; set; }
    /// <summary>Let bots see the screen and control the mouse and keyboard.</summary>
    public bool DesktopControl { get; set; }
    /// <summary>Let bots control the desktop without asking before each action.</summary>
    public bool AutoApproveDesktop { get; set; }
    /// <summary>Allow the run_command tool (shell commands in the workspace, always asks first).</summary>
    public bool AllowCommands { get; set; }
    public int IdleMinutes { get; set; } = 15;
}

public sealed class GoogleSettings
{
    /// <summary>Offer the Google Sheets tools to bots (once a Google account is connected).</summary>
    public bool SheetsEnabled { get; set; } = true;
    /// <summary>Offer Gmail tools (search, read, draft, send, label) once Google is connected with Gmail access.</summary>
    public bool GmailEnabled { get; set; }
    /// <summary>Offer Google Calendar tools once connected with Calendar access.</summary>
    public bool CalendarEnabled { get; set; }
    /// <summary>Offer Google Docs and Drive tools (search and read any file; create Google Docs) once connected with that access.</summary>
    public bool DocsEnabled { get; set; }
    /// <summary>Let bots look up your Google contacts (names, emails, phone numbers; read-only).</summary>
    public bool ContactsEnabled { get; set; }
    /// <summary>Let bots send email without asking (off: every send asks, even with other auto-approvals on).</summary>
    public bool AutoApproveSend { get; set; }
    /// <summary>Let bots change sheets/labels/events (write, append, create, clear) without asking each time.</summary>
    public bool AutoApproveEdits { get; set; }
    /// <summary>Testing only: send all Google API calls to this base URL instead of Google.</summary>
    public string? ApiBaseOverride { get; set; }
}

/// <summary>How much an outside agent may do without asking.</summary>
public enum AgentMode
{
    /// <summary>Reads freely; asks before changing files or running commands.</summary>
    Ask,
    /// <summary>Changes files in the folder freely; asks before running commands.</summary>
    AcceptEdits,
    /// <summary>Does anything without asking.</summary>
    FullAuto,
    /// <summary>Only looks: changes and commands are refused.</summary>
    ReadOnly,
}

public sealed class AgentSettings
{
    /// <summary>Bots may hand work to it (the Agents page can always run it).</summary>
    public bool Enabled { get; set; } = true;
    public AgentMode Mode { get; set; } = AgentMode.Ask;
    /// <summary>A run is stopped after this long.</summary>
    public int MaxMinutes { get; set; } = 30;
    /// <summary>Hearth's skills are linked into the agent's skills folder on this computer (default profile).</summary>
    public bool ShareSkills { get; set; }
    /// <summary>Where Hearth's skills are shared: "local" or a computer's id, with "/profile" for a named profile.</summary>
    public List<string> SharedSkillsAt { get; set; } = [];
}

public sealed class AgentsSettings
{
    public Dictionary<string, AgentSettings> ByAgent { get; set; } = [];

    public AgentSettings For(string agentId) => ByAgent.TryGetValue(agentId, out var s) ? s : new AgentSettings();
}
