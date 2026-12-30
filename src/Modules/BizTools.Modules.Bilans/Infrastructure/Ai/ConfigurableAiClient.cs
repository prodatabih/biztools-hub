using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Modules.Bilans.Application.Services;

namespace BizTools.Modules.Bilans.Infrastructure.Ai;

/// <summary>
/// Scoped adapter modula Bilans koji delegira sve AI zahtjeve jedinstvenom platformskom IPlatformAiClient servisu
/// uz automatsko prosljeđivanje aktivnog TenantId (vlastiti ključ firme -> odobreni zajednički AI).
/// </summary>
public sealed class ConfigurableAiClient(
    IPlatformAiClient platformAiClient,
    IBilansTenantScope tenantScope) : IAiClient
{
    public string ProviderName =>
        platformAiClient.GetEffectiveConfigInfoAsync(tenantScope.ActiveTenantId).GetAwaiter().GetResult().Provider;

    public Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default) =>
        platformAiClient.CompleteAsync(systemPrompt, userPrompt, tenantScope.ActiveTenantId, ct);
}
