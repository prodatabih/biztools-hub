using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Bilans.Application.Abstractions;

namespace BizTools.Modules.Bilans.Infrastructure.Ai;

/// <summary>
/// Adapter modula Bilans koji delegira sve AI zahtjeve jedinstvenom platformskom IPlatformAiClient servisu
/// (tako da centralno podešen Gemini / OpenAI / Anthropic ključ automatski radi i u Bilansu).
/// </summary>
public sealed class ConfigurableAiClient(IPlatformAiClient platformAiClient) : IAiClient
{
    public string ProviderName => platformAiClient.GetEffectiveConfigInfoAsync().GetAwaiter().GetResult().Provider;

    public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) =>
        platformAiClient.CompleteAsync(systemPrompt, userPrompt, ct);
}
