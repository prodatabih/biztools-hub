using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Bilans.Domain;

namespace BizTools.Modules.Bilans.Application.Services;

public sealed record BilansTenantScope(
    bool HasAllTenants,
    IReadOnlySet<Guid> AllowedTenantIds);

/// <summary>
/// Centralni adapter pristupa firmi i modulu 'bilans' za sve Bilans servise (HTTP i MCP).
/// </summary>
public interface IBilansTenantScope
{
    Task<BilansTenantScope> GetScopeAsync(CancellationToken ct = default);
    Task<bool> CanAccessTenantAsync(Guid tenantId, CancellationToken ct = default);
    Task EnsureModuleEnabledAsync(Guid tenantId, CancellationToken ct = default);
    Task<int?> GetAllowedFiscalYearAsync(Guid tenantId, CancellationToken ct = default);
    Guid? ActiveTenantId { get; }
    Task<TenantHeaderDto> GetTenantHeaderAsync(Guid tenantId, CancellationToken ct = default);
}

public sealed class BilansTenantScopeAdapter(
    ITenantScopeGuard guard,
    IModuleEntitlementService entitlements,
    ICurrentUser currentUser) : IBilansTenantScope
{
    public Guid? ActiveTenantId { get; private set; }

    public Task<BilansTenantScope> GetScopeAsync(CancellationToken ct = default) =>
        Task.FromResult(new BilansTenantScope(currentUser.HasAllTenantsAccess(), currentUser.AllowedTenantIds));

    public async Task<bool> CanAccessTenantAsync(Guid tenantId, CancellationToken ct = default)
    {
        try
        {
            await guard.EnsureCanReadTenantAsync(tenantId, ct);
        }
        catch (DomainException ex) when (ex.StatusCode == 404)
        {
            return false;
        }

        await EnsureModuleEnabledAsync(tenantId, ct);
        ActiveTenantId = tenantId;
        return true;
    }

    public async Task EnsureModuleEnabledAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (!await entitlements.IsModuleEnabledAsync(tenantId, BilansPermissions.ModuleKey, ct))
            throw DomainException.Forbidden("module.disabled", "Modul 'Analiza bilansa i BI/Kontroling' nije uključen za ovu firmu.");
        ActiveTenantId = tenantId;
    }

    public Task<int?> GetAllowedFiscalYearAsync(Guid tenantId, CancellationToken ct = default) =>
        guard.GetAllowedFiscalYearAsync(tenantId, ct);

    public async Task<TenantHeaderDto> GetTenantHeaderAsync(Guid tenantId, CancellationToken ct = default)
    {
        await EnsureModuleEnabledAsync(tenantId, ct);
        return await guard.GetTenantHeaderAsync(tenantId, ct);
    }
}

/// <summary>
/// Adapter koji preusmjerava revizorske zapise Modula 1 u centralni core.audit_logs putem IAuditWriter.
/// </summary>
public interface IBilansAudit
{
    Task LogAsync(
        string entityType,
        string entityId,
        string action,
        Guid? tenantId = null,
        string? reason = null,
        object? changes = null,
        CancellationToken ct = default);
}

public sealed class BilansAuditAdapter(IAuditWriter writer) : IBilansAudit
{
    public Task LogAsync(
        string entityType,
        string entityId,
        string action,
        Guid? tenantId = null,
        string? reason = null,
        object? changes = null,
        CancellationToken ct = default) =>
        writer.WriteAsync(
            BilansPermissions.ModuleKey,
            action,
            entityType,
            entityId,
            reason ?? $"{entityType}: {action}",
            tenantId,
            reason,
            changes,
            ct);
}
