using Hearth.Core.Models;

namespace Hearth.UI.State;

/// <param name="FromScreen">The text read from a picture of the screen.</param>
public sealed record AttachedDoc(string Name, string? Text, bool Indexed, bool FromScreen = false);

/// <param name="UntrustedSource">Set when attached content came from the web (@https://…): the run is guarded.</param>
/// <param name="FromScreen">Has a picture of the screen: the chat is kept to local models (unless that's turned off).</param>
public sealed record ComposerInput(string Text, List<ImageAttachment> Images, List<AttachedDoc> Docs, string? UntrustedSource = null,
    bool FromScreen = false);
