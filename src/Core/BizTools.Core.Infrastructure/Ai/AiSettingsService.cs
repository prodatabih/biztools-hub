using BizTools.Core.Application.Abstractions;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Core.Infrastructure.Ai;

public sealed record AiSettingsDto(
    string Provider,
    string Model,
    string? BaseUrl,
    bool HasSavedApiKey,
    string? ApiKeyMasked,
    bool IsChatEnabled,
    int DailyMessageLimitPerUser,
    string EffectiveSource,
    bool IsEffectiveConfigured,
    DateTimeOffset? UpdatedAt,
    string? UpdatedByEmail);

public sealed record SaveAiSettingsRequest(
    string Provider,
    string? ApiKey,
    bool ClearApiKey,
    string? Model,
    string? BaseUrl,
    bool IsChatEnabled,
    int DailyMessageLimitPerUser);

public sealed record TestAiConnectionRequest(
    string Provider,
    string? ApiKey,
    string? Model,
    string? BaseUrl);

public sealed record ListAiModelsRequest(
    string Provider,
    string? ApiKey,
    string? BaseUrl);

/// <summary>
/// Administratorsko upravljanje AI konfiguracijom platforme (šifrovan API ključ, izbor modela, dnevni limit).
/// </summary>
public sealed class AiSettingsService(
    CoreDbContext db,
    IRlsBypassAccessor rlsBypass,
    IDataProtectionProvider dataProtectionProvider,
    IPlatformAiClient aiClient,
    ICurrentUser currentUser,
    IAuditWriter audit)
{
    private IDataProtector Protector => dataProtectionProvider.CreateProtector(PlatformAiClient.ApiKeyProtectionPurpose);

    public async Task<AiSettingsDto> GetSettingsAsync(CancellationToken ct = default)
    {
        AiPlatformSetting? setting;
        using (rlsBypass.BeginBypass())
        {
            setting = await db.AiPlatformSettings
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Key == AiPlatformSetting.DefaultKey, ct);
        }

        var effective = await aiClient.GetEffectiveConfigInfoAsync(ct);

        var provider = setting is not null ? PlatformAiClient.NormalizeProvider(setting.Provider) : effective.Provider;
        var model = setting is not null ? PlatformAiClient.ResolveDefaultModel(provider, setting.Model) : effective.Model;
        var hasKey = !string.IsNullOrWhiteSpace(setting?.EncryptedApiKey);
        var masked = hasKey && !string.IsNullOrWhiteSpace(setting?.ApiKeyLast4)
            ? $"••••••{setting.ApiKeyLast4}"
            : null;

        return new AiSettingsDto(
            Provider: provider,
            Model: model,
            BaseUrl: setting?.BaseUrl,
            HasSavedApiKey: hasKey,
            ApiKeyMasked: masked,
            IsChatEnabled: setting?.IsChatEnabled ?? true,
            DailyMessageLimitPerUser: setting?.DailyMessageLimitPerUser ?? 100,
            EffectiveSource: effective.Source,
            IsEffectiveConfigured: effective.IsConfigured,
            UpdatedAt: setting?.UpdatedAt,
            UpdatedByEmail: setting?.UpdatedByEmail);
    }

    public async Task<AiSettingsDto> SaveSettingsAsync(SaveAiSettingsRequest req, CancellationToken ct = default)
    {
        var provider = PlatformAiClient.NormalizeProvider(req.Provider);
        if (req.DailyMessageLimitPerUser is < 1 or > 5000)
            throw DomainException.Validation("ai.invalid_limit", "Dnevni limit poruka po korisniku mora biti između 1 i 5000.");

        if (!string.IsNullOrWhiteSpace(req.BaseUrl) &&
            (!Uri.TryCreate(req.BaseUrl.Trim(), UriKind.Absolute, out var baseUri) ||
             (baseUri.Scheme != Uri.UriSchemeHttps && baseUri.Scheme != Uri.UriSchemeHttp)))
        {
            throw DomainException.Validation("ai.invalid_base_url", "Osnovna adresa (Base URL) mora biti ispravan HTTP/HTTPS URL.");
        }

        using (rlsBypass.BeginBypass())
        {
            var setting = await db.AiPlatformSettings
                .FirstOrDefaultAsync(x => x.Key == AiPlatformSetting.DefaultKey, ct);

            if (setting is null)
            {
                setting = new AiPlatformSetting { Key = AiPlatformSetting.DefaultKey };
                db.AiPlatformSettings.Add(setting);
            }

            setting.Provider = provider;
            setting.Model = string.IsNullOrWhiteSpace(req.Model)
                ? PlatformAiClient.ResolveDefaultModel(provider, null)
                : req.Model.Trim();
            setting.BaseUrl = string.IsNullOrWhiteSpace(req.BaseUrl) ? null : req.BaseUrl.Trim();
            setting.IsChatEnabled = req.IsChatEnabled;
            setting.DailyMessageLimitPerUser = req.DailyMessageLimitPerUser;
            setting.UpdatedAt = DateTimeOffset.UtcNow;
            setting.UpdatedByEmail = currentUser.Email;

            if (req.ClearApiKey)
            {
                setting.EncryptedApiKey = null;
                setting.ApiKeyLast4 = null;
            }
            else if (!string.IsNullOrWhiteSpace(req.ApiKey))
            {
                var trimmedKey = req.ApiKey.Trim();
                setting.EncryptedApiKey = Protector.Protect(trimmedKey);
                setting.ApiKeyLast4 = trimmedKey.Length >= 4 ? trimmedKey[^4..] : trimmedKey;
            }

            await db.SaveChangesAsync(ct);
        }

        await audit.WriteAsync(
            "core",
            "ai_settings.updated",
            "AiPlatformSetting",
            AiPlatformSetting.DefaultKey,
            $"Ažurirane AI postavke: provajder={provider}, model={req.Model ?? "(podrazumijevani)"}, chat={(req.IsChatEnabled ? "uključen" : "isključen")}.",
            ct: ct);

        return await GetSettingsAsync(ct);
    }

    public Task<AiConnectionTestResult> TestConnectionAsync(TestAiConnectionRequest req, CancellationToken ct = default) =>
        aiClient.TestConnectionAsync(req.Provider, req.ApiKey, req.Model, req.BaseUrl, ct);

    public Task<AiModelsListResult> ListModelsAsync(ListAiModelsRequest req, CancellationToken ct = default) =>
        aiClient.ListModelsAsync(req.Provider, req.ApiKey, req.BaseUrl, ct);
}
