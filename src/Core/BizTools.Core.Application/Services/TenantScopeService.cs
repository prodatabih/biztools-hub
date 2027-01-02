using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Platform;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Core.Application.Services;

/// <summary>
/// Centralna serverska provjera pristupa firmi (opseg podataka).
/// Tuđi zapis bez prava uvijek vraća 404 (ne otkriva postojanje firme).
/// </summary>
public sealed class TenantScopeService(
    ICoreDbContext db,
    ICurrentUser currentUser) : ITenantScopeGuard
{
    public Task EnsureCanReadTenantAsync(Guid tenantId, CancellationToken ct = default) =>
        EnsureCanReadTenantAsync(tenantId, null, ct);

    public async Task EnsureCanReadTenantAsync(Guid tenantId, int? fiscalYear, CancellationToken ct = default)
    {
        if (!currentUser.IsAuthenticated)
            throw DomainException.NotFound("tenant.not_found", "Firma nije pronađena.");

        if (!currentUser.HasAllTenantsAccess() && !currentUser.AllowedTenantIds.Contains(tenantId))
            throw DomainException.NotFound("tenant.not_found", "Firma nije pronađena.");

        var exists = await db.Tenants.AsNoTracking().AnyAsync(t => t.Id == tenantId, ct);
        if (!exists)
            throw DomainException.NotFound("tenant.not_found", "Firma nije pronađena.");

        if (fiscalYear.HasValue && !currentUser.HasAllTenantsAccess() && currentUser.UserId.HasValue)
        {
            var access = await db.UserTenantAccesses
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.UserId == currentUser.UserId.Value && x.TenantId == tenantId, ct);

            if (access?.AllowedFiscalYear is int allowedYear && allowedYear != fiscalYear.Value)
                throw DomainException.Forbidden("tenant.year_restricted", $"Vaš pristup ovoj firmi je ograničen isključivo na {allowedYear}. fiskalnu godinu.");
        }
    }

    public async Task EnsureCanWriteTenantAsync(Guid tenantId, CancellationToken ct = default)
    {
        await EnsureCanReadTenantAsync(tenantId, null, ct);

        if (currentUser.HasAllTenantsAccess())
            return;

        if (currentUser.UserId is null)
            throw DomainException.NotFound("tenant.not_found", "Firma nije pronađena.");

        var access = await db.UserTenantAccesses
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == currentUser.UserId.Value && x.TenantId == tenantId, ct);

        if (access is null)
            throw DomainException.NotFound("tenant.not_found", "Firma nije pronađena.");

        if (access.AccessLevel != TenantAccessLevel.Full)
            throw DomainException.Forbidden("tenant.read_only", "Imate samo pravo pregleda (ReadOnly) za ovu firmu.");
    }

    public async Task<int?> GetAllowedFiscalYearAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (currentUser.HasAllTenantsAccess() || currentUser.UserId is null)
            return null;

        var access = await db.UserTenantAccesses
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.UserId == currentUser.UserId.Value && x.TenantId == tenantId, ct);

        return access?.AllowedFiscalYear;
    }

    public async Task<TenantHeaderDto> GetTenantHeaderAsync(Guid tenantId, CancellationToken ct = default)
    {
        await EnsureCanReadTenantAsync(tenantId, null, ct);

        var t = await db.Tenants
            .AsNoTracking()
            .Where(x => x.Id == tenantId)
            .Select(x => new TenantHeaderDto(
                x.Id, x.Code, x.Name, x.TaxIdJib, x.Address, x.City, x.Jurisdiction, x.Currency, x.SizeCategory, x.IsVatPayer, x.IsVip,
                x.RegistrationNumberMb, x.ActivityCodeKd, x.Municipality, x.DirectorName, x.AccountantName, x.AccountantLicenseNumber, x.BankAccountNumber))
            .FirstOrDefaultAsync(ct)
            ?? throw DomainException.NotFound("tenant.not_found", "Firma nije pronađena.");

        return t;
    }
}

/// <summary>
/// Provjera aktivnih modula za firmu (TenantModuleEntitlement).
/// </summary>
public sealed class ModuleEntitlementService(
    ICoreDbContext db,
    ModuleRegistry moduleRegistry) : IModuleEntitlementService
{
    public async Task<bool> IsModuleEnabledAsync(Guid tenantId, string moduleKey, CancellationToken ct = default)
    {
        var normalized = moduleKey.Trim().ToLowerInvariant();
        if (!moduleRegistry.Exists(normalized))
            return false;

        var entitlement = await db.TenantModuleEntitlements
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.ModuleKey == normalized, ct);

        if (entitlement is not null)
            return entitlement.IsEnabled;

        return moduleRegistry.Get(normalized)?.DefaultEnabledForNewTenants ?? false;
    }

    public async Task<IReadOnlySet<string>> GetEnabledModuleKeysAsync(Guid tenantId, CancellationToken ct = default)
    {
        var rows = await db.TenantModuleEntitlements
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId)
            .ToDictionaryAsync(e => e.ModuleKey, e => e.IsEnabled, StringComparer.OrdinalIgnoreCase, ct);

        var enabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var descriptor in moduleRegistry.All)
        {
            var isEnabled = rows.TryGetValue(descriptor.ModuleKey, out var explicitVal)
                ? explicitVal
                : descriptor.DefaultEnabledForNewTenants;
            if (isEnabled)
                enabled.Add(descriptor.ModuleKey);
        }

        return enabled;
    }
}
