namespace Hearth.Core.Models;

/// <summary>What a tool call would change in a file, shown on its approval card before it runs (and kept with the call).</summary>
public sealed class FileChanges
{
    /// <summary>The file, relative to the workspace.</summary>
    public string Path { get; set; } = "";
    /// <summary>The file doesn't exist yet.</summary>
    public bool NewFile { get; set; }
    /// <summary>Changes can be taken or left one by one (text files); otherwise it's all or nothing (Word, Excel, PowerPoint, PDF).</summary>
    public bool Selectable { get; set; }
    /// <summary>For example "3 changes: 2 lines removed, 5 added".</summary>
    public string Summary { get; set; } = "";
    /// <summary>The changes shown (the first <see cref="LineDiffLimits.MaxHunks"/>).</summary>
    public List<ChangeHunk> Hunks { get; set; } = [];
    /// <summary>Changes not shown because there were too many; they're always made.</summary>
    public int Hidden { get; set; }
    /// <summary>A fingerprint of the file as reviewed, so changes the user picked aren't applied to a file that changed since.</summary>
    public string? BaseHash { get; set; }
    /// <summary>The changes the user chose to leave out (by <see cref="ChangeHunk.Id"/>); null or empty: all of them are made.</summary>
    public List<int>? LeftOut { get; set; }

    public int Count => Hunks.Count + Hidden;
}

/// <summary>One change: lines removed and lines added at one place, with a little of the unchanged text around it.</summary>
public sealed class ChangeHunk
{
    /// <summary>1, 2, 3… in file order.</summary>
    public int Id { get; set; }
    /// <summary>The line it starts at in the file as it is now (counting from 1).</summary>
    public int Line { get; set; }
    public List<string> Before { get; set; } = [];
    public List<string> Removed { get; set; } = [];
    public List<string> Added { get; set; } = [];
    public List<string> After { get; set; } = [];
    /// <summary>Lines of this change not shown (very long changes).</summary>
    public int MoreLines { get; set; }
}

public static class LineDiffLimits
{
    public const int MaxHunks = 60;
    public const int MaxLinesPerHunk = 40;
    /// <summary>Changed lines shown in all (keeps saved chats small); later changes still list where they are.</summary>
    public const int MaxLines = 600;
    public const int MaxLineLength = 400;
}
