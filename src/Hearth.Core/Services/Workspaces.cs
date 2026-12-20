namespace Hearth.Core.Services;

/// <summary>
/// A program workspace: a chat folder with its own instructions, default bot, files folder, document templates and
/// document marking. Every chat filed in the folder uses them.
/// </summary>
public sealed class ChatWorkspace
{
    public const int MaxInstructions = 8000;

    /// <summary>The chat folder's name (matched without regard to capitals).</summary>
    public string Name { get; set; } = "";
    /// <summary>Told to every bot in the folder's chats.</summary>
    public string Instructions { get; set; } = "";
    /// <summary>The bot new chats in the folder go to; empty: the usual default bot.</summary>
    public string DefaultBotId { get; set; } = "";
    /// <summary>A folder in the bots' workspace for this program's files; empty: none.</summary>
    public string FilesFolder { get; set; } = "";
    /// <summary>Workspace path of the Word template (.dotx or .docx) for documents made here; empty: the app's default.</summary>
    public string WordTemplate { get; set; } = "";
    /// <summary>Workspace path of the PowerPoint template (.potx or .pptx) for decks made here; empty: the app's default.</summary>
    public string PowerPointTemplate { get; set; } = "";
    /// <summary>
    /// The marking for documents made in these chats, in place of the app's marking (for example CUI//SP-EXPT). Empty: the
    /// app's. Not used when IT set the marking (HEARTH_MARKING).
    /// </summary>
    public string Marking { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Instructions) && DefaultBotId.Length == 0 && string.IsNullOrWhiteSpace(FilesFolder)
        && string.IsNullOrWhiteSpace(WordTemplate) && string.IsNullOrWhiteSpace(PowerPointTemplate) && string.IsNullOrWhiteSpace(Marking);

    /// <summary>The document marking in force here: IT's, else this workspace's, else the app's. Empty when there's none.</summary>
    public static string MarkingFor(Models.AppSettings settings, ChatWorkspace? workspace)
    {
        var app = settings.Marking.Effective();
        if (app is { SetByIt: true }) return app.Value.Text;
        if (workspace?.Marking is { } own && !string.IsNullOrWhiteSpace(own)) return own.Trim();
        return app?.Text ?? "";
    }
}

/// <summary>Program workspaces, in workspaces.json (one per chat folder that has settings).</summary>
public sealed class WorkspaceStore(IAppPaths paths)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string FilePath => Path.Combine(paths.DataDirectory, "workspaces.json");
    public event Action? Changed;

    public async Task<List<ChatWorkspace>> ListAsync() => await Json.ReadAsync<List<ChatWorkspace>>(FilePath) ?? [];

    /// <summary>The workspace for a chat folder, or null when the folder has no settings (or the chat isn't in one).</summary>
    public async Task<ChatWorkspace?> GetAsync(string? folder) =>
        string.IsNullOrWhiteSpace(folder) ? null
            : (await ListAsync()).FirstOrDefault(w => w.Name.Equals(folder.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Saves a workspace's settings (a workspace with nothing set is removed).</summary>
    public async Task SaveAsync(ChatWorkspace workspace)
    {
        var name = workspace.Name.Trim();
        if (name.Length == 0) throw new ArgumentException("A workspace needs its folder's name.");
        if (workspace.Instructions.Length > ChatWorkspace.MaxInstructions)
            throw new ArgumentException($"Instructions can be up to {ChatWorkspace.MaxInstructions:N0} characters.");
        await _lock.WaitAsync();
        try
        {
            var list = await ListAsync();
            list.RemoveAll(w => w.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            workspace.Name = name;
            if (!workspace.IsEmpty) list.Add(workspace);
            await Json.WriteAtomicAsync(FilePath, list.OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase).ToList());
        }
        finally { _lock.Release(); }
        Changed?.Invoke();
    }

    /// <summary>Moves a workspace's settings to a folder's new name (when the user renames the folder).</summary>
    public async Task RenameAsync(string from, string to)
    {
        if (await GetAsync(from) is not { } w || from.Trim().Equals(to.Trim(), StringComparison.Ordinal)) return;
        await SaveAsync(new ChatWorkspace { Name = from });   // removes the old entry
        w.Name = to;
        await SaveAsync(w);
    }
}
