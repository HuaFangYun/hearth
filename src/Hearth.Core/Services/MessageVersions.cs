using Hearth.Core.Models;

namespace Hearth.Core.Services;

/// <summary>
/// Keeps the earlier versions of a message when it's regenerated or edited, and switches between them (‹ 2/3 ›).
/// Only the shown version is in the chat. The others hang off it (<see cref="ChatMessage.Versions"/>), each with the
/// messages that followed it (<see cref="ChatMessage.After"/>), so switching back restores that whole branch.
/// </summary>
public static class MessageVersions
{
    /// <summary>The message's version number (a message that never had another version is 1).</summary>
    public static int Number(ChatMessage m) => m.Version == 0 ? 1 : m.Version;

    /// <summary>Every version of the shown message <paramref name="m"/>, itself included, oldest first.</summary>
    public static List<ChatMessage> All(ChatMessage m) => [.. new[] { m }.Concat(m.Versions ?? []).OrderBy(Number)];

    /// <summary>
    /// Makes <paramref name="fresh"/> the newest version of <paramref name="old"/>. The old one keeps
    /// <paramref name="tail"/>, the messages that followed it, as its branch.
    /// </summary>
    public static void Adopt(ChatMessage fresh, ChatMessage old, List<ChatMessage> tail)
    {
        var versions = old.Versions ?? [];
        old.Versions = null;
        if (old.Version == 0) old.Version = 1;
        old.After = tail.Count > 0 ? tail : null;
        versions.Add(old);
        fresh.Versions = versions;
        fresh.Version = versions.Max(Number) + 1;
        fresh.After = null;
    }

    /// <summary>Puts <paramref name="fresh"/> in place of the message at <paramref name="index"/>; the old one and
    /// everything after it become an earlier version.</summary>
    public static void Replace(Conversation conv, int index, ChatMessage fresh)
    {
        var old = conv.Messages[index];
        var tail = Cut(conv, index);
        Adopt(fresh, old, tail);
        conv.Messages[index] = fresh;
    }

    /// <summary>Shows version <paramref name="number"/> of the message at <paramref name="index"/>, with its branch.</summary>
    public static bool Switch(Conversation conv, int index, int number)
    {
        if (index < 0 || index >= conv.Messages.Count) return false;
        var current = conv.Messages[index];
        if (current.Versions?.FirstOrDefault(v => Number(v) == number) is not { } target) return false;
        var others = current.Versions.Where(v => !ReferenceEquals(v, target)).ToList();
        current.Versions = null;
        current.After = Cut(conv, index) is { Count: > 0 } tail ? tail : null;
        if (current.Version == 0) current.Version = 1;
        others.Add(current);
        target.Versions = others;
        var branch = target.After ?? [];
        target.After = null;
        conv.Messages[index] = target;
        conv.Messages.AddRange(branch);
        return true;
    }

    /// <summary>Shows the previous (-1) or next (+1) version of the message at <paramref name="index"/>.</summary>
    public static bool Step(Conversation conv, int index, int delta)
    {
        if (index < 0 || index >= conv.Messages.Count) return false;
        var all = All(conv.Messages[index]);
        var at = all.IndexOf(conv.Messages[index]) + delta;
        return at >= 0 && at < all.Count && Switch(conv, index, Number(all[at]));
    }

    /// <summary>A copy of a message the user wrote, to edit as a new version (attachments kept, history not).</summary>
    public static ChatMessage CopyForEdit(ChatMessage m) => new()
    {
        Role = m.Role, Content = m.Content, Images = [.. m.Images], AttachedFiles = [.. m.AttachedFiles],
        AttachmentText = m.AttachmentText, UntrustedSource = m.UntrustedSource, BotId = m.BotId, FromBotId = m.FromBotId,
        RoutineName = m.RoutineName, EventPayload = m.EventPayload,
    };

    /// <summary>Removes and returns the messages after <paramref name="index"/>.</summary>
    private static List<ChatMessage> Cut(Conversation conv, int index)
    {
        var tail = conv.Messages.GetRange(index + 1, conv.Messages.Count - index - 1);
        conv.Messages.RemoveRange(index + 1, tail.Count);
        return tail;
    }
}
