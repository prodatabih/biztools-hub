using BizTools.Core.Application.Abstractions;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Domain.Security;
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

public sealed record TenantAiSettingsDto(
    Guid TenantId,
    string Provider,
    string Model,
    string? BaseUrl,
    bool HasSavedApiKey,
    string? ApiKeyMasked,
    bool IsChatEnabled,
    bool AllowSharedPlatformAi,
    bool CanManageSharedPlatformAi,
    bool SharedPlatformAiAvailable,
    string EffectiveSource,
    string EffectiveProvider,
    string EffectiveModel,
    bool IsEffectiveConfigured,
    DateTimeOffset? UpdatedAt,
    string? UpdatedByEmail);

public sealed record SaveTenantAiSettingsRequest(
    string Provider,
    string? ApiKey,
    bool ClearApiKey,
    string? Model,
    string? BaseUrl,
    bool IsChatEnabled,
    bool? AllowSharedPlatformAi);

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
/// Upravljanje AI konfiguracijom na dva nivoa:
/// 1) Globalni (zajednički) AI platforme — isključivo Glavni administrator.
/// 2) AI podešenja pojedinačne firme — Administrator firme (svoj API ključ/model) + Glavni administrator (odobrenje zajedničkog AI-ja).
/// </summary>
public sealed class AiSettingsService(
    CoreDbContext db,
    IRlsBypassAccessor rlsBypass,
    ITenantScopeGuard tenantScopeGuard,
    IDataProtectionProvider dataProtectionProvider,
    IPlatformAiClient aiClient,
    ICurrentUser currentUser,
    IAuditWriter audit)
{
    private IDataProtector Protector => dataProtectionProvider.CreateProtector(PlatformAiClient.ApiKeyProtectionPurpose);

    private bool IsGlobalAdmin => currentUser.HasPermission(CorePermissions.AdminUsersWrite);

    // ─── GLOBALNA (ZAJEDNIČKA) AI PODEŠENJA ───────────────────────────────────────────────

    public async Task<AiSettingsDto> GetSettingsAsync(CancellationToken ct = default)
    {
        AiPlatformSetting? setting;
        using (rlsBypass.BeginBypass())
        {
            setting = await db.AiPlatformSettings
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Key == AiPlatformSetting.DefaultKey, ct);
        }

        var effective = await aiClient.GetEffectiveConfigInfoAsync(null, ct);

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

        ValidateBaseUrl(req.BaseUrl);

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
            $"Ažurirane globalne AI postavke: provajder={provider}, model={req.Model ?? "(podrazumijevani)"}, chat={(req.IsChatEnabled ? "uključen" : "isključen")}.",
            ct: ct);

        return await GetSettingsAsync(ct);
    }

    public Task<AiConnectionTestResult> TestConnectionAsync(TestAiConnectionRequest req, CancellationToken ct = default) =>
        aiClient.TestConnectionAsync(req.Provider, req.ApiKey, req.Model, req.BaseUrl, null, ct);

    public Task<AiModelsListResult> ListModelsAsync(ListAiModelsRequest req, CancellationToken ct = default) =>
        aiClient.ListModelsAsync(req.Provider, req.ApiKey, req.BaseUrl, null, ct);

    // ─── AI PODEŠENJA PO POJEDINAČNOJ FIRMI ───────────────────────────────────────────────

    public async Task<TenantAiSettingsDto> GetTenantSettingsAsync(Guid tenantId, CancellationToken ct = default)
    {
        await tenantScopeGuard.EnsureCanWriteTenantAsync(tenantId, ct);

        TenantAiSetting? ts;
        using (rlsBypass.BeginBypass())
        {
            ts = await db.TenantAiSettings
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.TenantId == tenantId, ct);
        }

        var sharedInfo = await aiClient.GetEffectiveConfigInfoAsync(null, ct);
        var effective = await aiClient.GetEffectiveConfigInfoAsync(tenantId, ct);

        var provider = ts is not null ? PlatformAiClient.NormalizeProvider(ts.Provider) : "Mock";
        var model = ts is not null && provider != "Mock"
            ? PlatformAiClient.ResolveDefaultModel(provider, ts.Model)
            : "";
        var hasKey = !string.IsNullOrWhiteSpace(ts?.EncryptedApiKey);
        var masked = hasKey && !string.IsNullOrWhiteSpace(ts?.ApiKeyLast4)
            ? $"••••••{ts.ApiKeyLast4}"
            : null;

        return new TenantAiSettingsDto(
            TenantId: tenantId,
            Provider: provider,
            Model: model,
            BaseUrl: ts?.BaseUrl,
            HasSavedApiKey: hasKey,
            ApiKeyMasked: masked,
            IsChatEnabled: ts?.IsChatEnabled ?? true,
            AllowSharedPlatformAi: ts?.AllowSharedPlatformAi ?? false,
            CanManageSharedPlatformAi: IsGlobalAdmin,
            SharedPlatformAiAvailable: sharedInfo.IsConfigured,
            EffectiveSource: effective.Source,
            EffectiveProvider: effective.Provider,
            EffectiveModel: effective.Model,
            IsEffectiveConfigured: effective.IsConfigured,
            UpdatedAt: ts?.UpdatedAt,
            UpdatedByEmail: ts?.UpdatedByEmail);
    }

    public async Task<TenantAiSettingsDto> SaveTenantSettingsAsync(
        Guid tenantId,
        SaveTenantAiSettingsRequest req,
        CancellationToken ct = default)
    {
        await tenantScopeGuard.EnsureCanWriteTenantAsync(tenantId, ct);
        ValidateBaseUrl(req.BaseUrl);

        var provider = PlatformAiClient.NormalizeProvider(req.Provider);

        using (rlsBypass.BeginBypass())
        {
            var tenantExists = await db.Tenants.AnyAsync(t => t.Id == tenantId, ct);
            if (!tenantExists)
                throw DomainException.NotFound("tenant.not_found", "Firma nije pronađena.");

            var ts = await db.TenantAiSettings
                .FirstOrDefaultAsync(x => x.TenantId == tenantId, ct);

            var currentSharedFlag = ts?.AllowSharedPlatformAi ?? false;
            if (req.AllowSharedPlatformAi.HasValue &&
                req.AllowSharedPlatformAi.Value != currentSharedFlag &&
                !IsGlobalAdmin)
            {
                throw DomainException.Forbidden(
                    "ai.shared_toggle_forbidden",
                    "Samo glavni administrator sistema može uključiti ili isključiti zajednički AI platforme za firmu.");
            }

            if (ts is null)
            {
                ts = new TenantAiSetting { TenantId = tenantId };
                db.TenantAiSettings.Add(ts);
            }

            ts.Provider = provider;
            ts.Model = provider == "Mock"
                ? null
                : (string.IsNullOrWhiteSpace(req.Model) ? PlatformAiClient.ResolveDefaultModel(provider, null) : req.Model.Trim());
            ts.BaseUrl = string.IsNullOrWhiteSpace(req.BaseUrl) ? null : req.BaseUrl.Trim();
            ts.IsChatEnabled = req.IsChatEnabled;
            if (IsGlobalAdmin && req.AllowSharedPlatformAi.HasValue)
            {
                ts.AllowSharedPlatformAi = req.AllowSharedPlatformAi.Value;
            }
            ts.UpdatedAt = DateTimeOffset.UtcNow;
            ts.UpdatedByEmail = currentUser.Email;

            if (req.ClearApiKey)
            {
                ts.EncryptedApiKey = null;
                ts.ApiKeyLast4 = null;
            }
            else if (!string.IsNullOrWhiteSpace(req.ApiKey))
            {
                var trimmedKey = req.ApiKey.Trim();
                ts.EncryptedApiKey = Protector.Protect(trimmedKey);
                ts.ApiKeyLast4 = trimmedKey.Length >= 4 ? trimmedKey[^4..] : trimmedKey;
            }

            await db.SaveChangesAsync(ct);
        }

        await audit.WriteAsync(
            "core",
            "tenant_ai_settings.updated",
            "TenantAiSetting",
            tenantId.ToString(),
            $"Ažurirana AI podešenja firme: provajder={provider}, zajednički AI={(req.AllowSharedPlatformAi?.ToString() ?? "nepromijenjeno")}.",
            tenantId: tenantId,
            ct: ct);

        return await GetTenantSettingsAsync(tenantId, ct);
    }

    public async Task<AiConnectionTestResult> TestTenantConnectionAsync(
        Guid tenantId,
        TestAiConnectionRequest req,
        CancellationToken ct = default)
    {
        await tenantScopeGuard.EnsureCanWriteTenantAsync(tenantId, ct);
        return await aiClient.TestConnectionAsync(req.Provider, req.ApiKey, req.Model, req.BaseUrl, tenantId, ct);
    }

    public async Task<AiModelsListResult> ListTenantModelsAsync(
        Guid tenantId,
        ListAiModelsRequest req,
        CancellationToken ct = default)
    {
        await tenantScopeGuard.EnsureCanWriteTenantAsync(tenantId, ct);
        return await aiClient.ListModelsAsync(req.Provider, req.ApiKey, req.BaseUrl, tenantId, ct);
    }

    private static void ValidateBaseUrl(string? baseUrl)
    {
        if (!string.IsNullOrWhiteSpace(baseUrl) &&
            (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var baseUri) ||
             (baseUri.Scheme != Uri.UriSchemeHttps && baseUri.Scheme != Uri.UriSchemeHttp)))
        {
            throw DomainException.Validation("ai.invalid_base_url", "Osnovna adresa (Base URL) mora biti ispravan HTTP/HTTPS URL.");
        }
    }
}
