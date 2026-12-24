using Hearth.Core.Models;

namespace Hearth.UI.State;

/// <param name="FromScreen">The text read from a picture of the screen.</param>
/// <param name="SavedAs">Where a copy of the file is in the workspace (Word, Excel, PowerPoint and PDF files), for bots to edit.</param>
public sealed record AttachedDoc(string Name, string? Text, bool Indexed, bool FromScreen = false, string? SavedAs = null);

/// <summary>A part of a picture to cover before it's sent, as fractions (0–1) of the picture's width and height.</summary>
public sealed record HideBox(double X, double Y, double W, double H);

/// <param name="UntrustedSource">Set when attached content came from the web (@https://…): the run is guarded.</param>
/// <param name="FromScreen">Has a picture of the screen: the chat is kept to local models (unless that's turned off).</param>
public sealed record ComposerInput(string Text, List<ImageAttachment> Images, List<AttachedDoc> Docs, string? UntrustedSource = null,
    bool FromScreen = false)
{
    public ChatMessage ToMessage()
    {
        var message = new ChatMessage { Role = ChatRole.User, Content = Text, Images = Images, UntrustedSource = UntrustedSource };
        foreach (var doc in Docs)
        {
            message.AttachedFiles.Add(doc.Name);
            message.AttachmentText += doc.Indexed
                ? $"\n[{doc.Name} was added to the document library; use search_documents to read it]\n"
                : $"\n--- {doc.Name} ---\n{doc.Text}\n";
            if (doc.SavedAs is { } saved) message.AttachmentText += Hearth.Core.Tools.OfficeFiles.AttachmentNote(doc.Name, saved) + "\n";
        }
        return message;
    }
}
