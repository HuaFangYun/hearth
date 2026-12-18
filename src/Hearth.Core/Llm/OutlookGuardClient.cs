using System.Runtime.CompilerServices;
using Hearth.Core.Models;
using Hearth.Core.Services.Mail;

namespace Hearth.Core.Llm;

/// <summary>
/// The last line of <see cref="OutlookPrivacy"/>: every client <see cref="LlmClientFactory"/> makes refuses to send a
/// chat or an embedding to a cloud server while work that holds Outlook content or a picture of the screen runs. (<see cref="FailoverLlmClient"/>
/// skips such servers before it gets here.)
/// </summary>
public sealed class OutlookGuardClient(ILlmClient inner, ProviderProfile profile) : ILlmClient
{
    private bool Blocked => OutlookPrivacy.Active && !Personas.IsLocal(profile);

    public Task<IReadOnlyList<ModelInfo>> ListModelsAsync(CancellationToken ct = default) => inner.ListModelsAsync(ct);
    public Task<ModelCapabilities?> GetCapabilitiesAsync(string model, CancellationToken ct = default) => inner.GetCapabilitiesAsync(model, ct);

    public Task<float[][]> EmbedAsync(string model, IReadOnlyList<string> inputs, CancellationToken ct = default) =>
        Blocked ? Task.FromException<float[][]>(new LlmException(OutlookPrivacy.CloudBlocked(profile.Name)))
            : inner.EmbedAsync(model, inputs, ct);

    public async IAsyncEnumerable<LlmChunk> StreamChatAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (Blocked) throw new LlmException(OutlookPrivacy.CloudBlocked(profile.Name));
        await foreach (var chunk in inner.StreamChatAsync(request, ct)) yield return chunk;
    }
}
