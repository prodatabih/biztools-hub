using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Dtos;
using BizTools.Core.Application.Platform;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Core.Application.Services;

public sealed class TenantService(
    ICoreDbContext db,
    ICurrentUser currentUser,
    TenantScopeService scopeService,
    ModuleRegistry moduleRegistry,
    IRlsBypassAccessor rlsBypass,
    IAuditWriter audit)
{
    public async Task<IReadOnlyList<TenantSummaryDto>> ListAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        var query = db.Tenants.AsNoTracking().AsQueryable();

        if (!currentUser.HasAllTenantsAccess())
        {
            var allowed = currentUser.AllowedTenantIds;
            if (allowed.Count == 0)
                return [];

            query = query.Where(t => allowed.Contains(t.Id));
        }

        if (!includeInactive)
            query = query.Where(t => t.IsActive);

        var tenants = await query
            .Include(t => t.ModuleEntitlements)
            .OrderBy(t => t.Code)
            .ToListAsync(ct);

        return tenants.Select(t => new TenantSummaryDto(
            t.Id,
            t.Code,
            t.Name,
            t.TaxIdJib,
            t.Jurisdiction,
            t.SizeCategory,
            t.IsVatPayer,
            t.Currency,
            t.City,
            t.IsVip,
            t.IsActive,
            ResolveEnabledModuleKeys(t.ModuleEntitlements))).ToList();
    }

    public async Task<TenantDetailDto> GetByIdAsync(Guid tenantId, CancellationToken ct = default)
    {
        await scopeService.EnsureCanReadTenantAsync(tenantId, ct);

        var tenant = await db.Tenants
            .AsNoTracking()
            .Include(t => t.ModuleEntitlements)
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("tenant.not_found", "Firma nije pronađena.");

        return MapDetail(tenant);
    }

    public async Task<TenantDetailDto> CreateAsync(SaveTenantRequest request, int maxTenantsForUser, CancellationToken ct = default)
    {
        ValidateTenantRequest(request);

        var code = request.Code.Trim().ToUpperInvariant();
        var jib = request.TaxIdJib.Trim();

        // Za samostalnog korisnika provjeri kvotu firmi
        if (!currentUser.HasPermission(CorePermissions.TenantsAllWrite) && currentUser.UserId.HasValue)
        {
            var ownedCount = await db.UserTenantAccesses
                .AsNoTracking()
                .CountAsync(x => x.UserId == currentUser.UserId.Value && x.AccessLevel == TenantAccessLevel.Full, ct);

            if (ownedCount >= maxTenantsForUser)
            {
                throw DomainException.PreconditionFailed(
                    "tenant.quota_exceeded",
                    $"Dostigli ste dozvoljeni limit firmi ({maxTenantsForUser}). Kontaktirajte administratora za povećanje kvote.");
            }
        }

        Tenant created;
        using (rlsBypass.BeginBypass())
        {
            var codeExists = await db.Tenants.AnyAsync(t => t.Code == code, ct);
            if (codeExists)
                throw DomainException.Conflict("tenant.code_exists", $"Šifra firme '{code}' već postoji — izaberite drugu.");

            created = new Tenant
            {
                Code = code,
                Name = request.Name.Trim(),
                TaxIdJib = jib,
                Jurisdiction = request.Jurisdiction,
                SizeCategory = request.SizeCategory,
                IsVatPayer = request.IsVatPayer,
                Currency = string.IsNullOrWhiteSpace(request.Currency) ? "BAM" : request.Currency.Trim().ToUpperInvariant(),
                Address = NormalizeOptional(request.Address),
                City = NormalizeOptional(request.City),
                RegistrationNumberMb = NormalizeOptional(request.RegistrationNumberMb),
                ActivityCodeKd = NormalizeOptional(request.ActivityCodeKd),
                Municipality = NormalizeOptional(request.Municipality),
                DirectorName = NormalizeOptional(request.DirectorName),
                AccountantName = NormalizeOptional(request.AccountantName),
                AccountantLicenseNumber = NormalizeOptional(request.AccountantLicenseNumber),
                BankAccountNumber = NormalizeOptional(request.BankAccountNumber),
                IsVip = request.IsVip,
                IsActive = request.IsActive,
                InternalNotes = NormalizeOptional(request.InternalNotes),
                CreatedAt = DateTimeOffset.UtcNow
            };

            db.Tenants.Add(created);

            // Automatska dodjela pristupa kreatoru (ako nije administrator sa svim firmama, ili svakako za evidenciju)
            if (currentUser.UserId.HasValue)
            {
                db.UserTenantAccesses.Add(new UserTenantAccess
                {
                    UserId = currentUser.UserId.Value,
                    TenantId = created.Id,
                    AccessLevel = TenantAccessLevel.Full,
                    AssignedAt = DateTimeOffset.UtcNow
                });
            }

            // Automatsko nasljeđivanje zakonskog kontnog okvira jurisdikcije (Sloj 1 -> Sloj 2)
            var templates = await db.ChartOfAccountsTemplates
                .AsNoTracking()
                .Where(tpl => tpl.Jurisdiction == created.Jurisdiction)
                .OrderBy(tpl => tpl.AccountCode)
                .ToListAsync(ct);

            foreach (var tpl in templates)
            {
                db.CompanyAccounts.Add(new CompanyAccount
                {
                    TenantId = created.Id,
                    Code = tpl.AccountCode,
                    Name = tpl.Name,
                    ClassDigit = tpl.ClassDigit,
                    GroupCode = tpl.GroupCode,
                    ParentCode = tpl.AccountCode.Length > 2 ? tpl.AccountCode[..2] : null,
                    NaturalSide = tpl.NaturalSide,
                    Category = tpl.Category,
                    IsSynthetic = true,
                    IsFromTemplate = true,
                    IsActive = true,
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }

            // Podrazumijevani moduli za novu firmu
            foreach (var descriptor in moduleRegistry.All)
            {
                db.TenantModuleEntitlements.Add(new TenantModuleEntitlement
                {
                    TenantId = created.Id,
                    ModuleKey = descriptor.ModuleKey,
                    IsEnabled = descriptor.DefaultEnabledForNewTenants,
                    UpdatedAt = DateTimeOffset.UtcNow,
                    UpdatedByUserId = currentUser.UserId
                });
            }

            await db.SaveChangesAsync(ct);
        }

        await audit.WriteAsync(
            "core",
            "tenant.created",
            "Tenant",
            created.Id.ToString(),
            $"Kreirana firma '{created.Name}' ({created.Code}, {created.Jurisdiction}).",
            tenantId: created.Id,
            ct: ct);

        return MapDetail(created);
    }

    public async Task<TenantDetailDto> UpdateAsync(Guid tenantId, SaveTenantRequest request, CancellationToken ct = default)
    {
        await scopeService.EnsureCanWriteTenantAsync(tenantId, ct);
        ValidateTenantRequest(request);

        var tenant = await db.Tenants
            .Include(t => t.ModuleEntitlements)
            .FirstOrDefaultAsync(t => t.Id == tenantId, ct)
            ?? throw DomainException.NotFound("tenant.not_found", "Firma nije pronađena.");

        var code = request.Code.Trim().ToUpperInvariant();
        if (!string.Equals(tenant.Code, code, StringComparison.OrdinalIgnoreCase))
        {
            using (rlsBypass.BeginBypass())
            {
                var exists = await db.Tenants.AnyAsync(t => t.Code == code && t.Id != tenantId, ct);
                if (exists)
                    throw DomainException.Conflict("tenant.code_exists", $"Šifra firme '{code}' već postoji — izaberite drugu.");
            }
        }

        tenant.Code = code;
        tenant.Name = request.Name.Trim();
        tenant.TaxIdJib = request.TaxIdJib.Trim();
        tenant.Jurisdiction = request.Jurisdiction;
        tenant.SizeCategory = request.SizeCategory;
        tenant.IsVatPayer = request.IsVatPayer;
        tenant.Currency = string.IsNullOrWhiteSpace(request.Currency) ? "BAM" : request.Currency.Trim().ToUpperInvariant();
        tenant.Address = NormalizeOptional(request.Address);
        tenant.City = NormalizeOptional(request.City);
        tenant.RegistrationNumberMb = NormalizeOptional(request.RegistrationNumberMb);
        tenant.ActivityCodeKd = NormalizeOptional(request.ActivityCodeKd);
        tenant.Municipality = NormalizeOptional(request.Municipality);
        tenant.DirectorName = NormalizeOptional(request.DirectorName);
        tenant.AccountantName = NormalizeOptional(request.AccountantName);
        tenant.AccountantLicenseNumber = NormalizeOptional(request.AccountantLicenseNumber);
        tenant.BankAccountNumber = NormalizeOptional(request.BankAccountNumber);
        tenant.IsVip = request.IsVip;
        tenant.IsActive = request.IsActive;
        tenant.InternalNotes = NormalizeOptional(request.InternalNotes);

        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "core",
            "tenant.updated",
            "Tenant",
            tenant.Id.ToString(),
            $"Ažurirana firma '{tenant.Name}' ({tenant.Code}).",
            tenantId: tenant.Id,
            ct: ct);

        return MapDetail(tenant);
    }

    public async Task<IReadOnlyList<TenantModuleStatusDto>> GetModulesAsync(Guid tenantId, CancellationToken ct = default)
    {
        await scopeService.EnsureCanReadTenantAsync(tenantId, ct);

        var rows = await db.TenantModuleEntitlements
            .AsNoTracking()
            .Where(e => e.TenantId == tenantId)
            .ToListAsync(ct);

        return BuildModuleStatuses(rows);
    }

    public async Task<IReadOnlyList<TenantModuleStatusDto>> SetModuleEnabledAsync(
        Guid tenantId,
        UpdateTenantModuleRequest request,
        CancellationToken ct = default)
    {
        await scopeService.EnsureCanReadTenantAsync(tenantId, ct);

        var key = request.ModuleKey?.Trim().ToLowerInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key))
            throw DomainException.Validation("module.invalid_key", "Ključ modula je obavezan.");

        var entitlement = await db.TenantModuleEntitlements
            .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.ModuleKey == key, ct);

        if (entitlement is null)
        {
            entitlement = new TenantModuleEntitlement
            {
                TenantId = tenantId,
                ModuleKey = key,
                IsEnabled = request.IsEnabled,
                UpdatedAt = DateTimeOffset.UtcNow,
                UpdatedByUserId = currentUser.UserId
            };
            db.TenantModuleEntitlements.Add(entitlement);
        }
        else
        {
            entitlement.IsEnabled = request.IsEnabled;
            entitlement.UpdatedAt = DateTimeOffset.UtcNow;
            entitlement.UpdatedByUserId = currentUser.UserId;
        }

        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "core",
            request.IsEnabled ? "tenant.module_enabled" : "tenant.module_disabled",
            "TenantModuleEntitlement",
            key,
            $"Modul '{key}' je {(request.IsEnabled ? "uključen" : "isključen")} za firmu.",
            tenantId: tenantId,
            reason: request.Reason,
            ct: ct);

        return await GetModulesAsync(tenantId, ct);
    }

    private TenantDetailDto MapDetail(Tenant t) => new(
        t.Id,
        t.Code,
        t.Name,
        t.TaxIdJib,
        t.Jurisdiction,
        t.SizeCategory,
        t.IsVatPayer,
        t.Currency,
        t.Address,
        t.City,
        t.IsVip,
        t.IsActive,
        t.InternalNotes,
        t.CreatedAt,
        BuildModuleStatuses(t.ModuleEntitlements),
        t.RegistrationNumberMb,
        t.ActivityCodeKd,
        t.Municipality,
        t.DirectorName,
        t.AccountantName,
        t.AccountantLicenseNumber,
        t.BankAccountNumber);

    private IReadOnlyList<string> ResolveEnabledModuleKeys(IEnumerable<TenantModuleEntitlement> entitlements)
    {
        var map = entitlements.ToDictionary(e => e.ModuleKey, e => e.IsEnabled, StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var d in moduleRegistry.All)
        {
            if (map.TryGetValue(d.ModuleKey, out var explicitVal) ? explicitVal : d.DefaultEnabledForNewTenants)
                result.Add(d.ModuleKey);
        }
        foreach (var kv in map.Where(kv => kv.Value && !moduleRegistry.Exists(kv.Key)))
            result.Add(kv.Key);
        return result;
    }

    private IReadOnlyList<TenantModuleStatusDto> BuildModuleStatuses(IEnumerable<TenantModuleEntitlement> entitlements)
    {
        var map = entitlements.ToDictionary(e => e.ModuleKey, e => e.IsEnabled, StringComparer.OrdinalIgnoreCase);
        var list = new List<TenantModuleStatusDto>();

        foreach (var d in moduleRegistry.All)
        {
            var isEnabled = map.TryGetValue(d.ModuleKey, out var explicitVal)
                ? explicitVal
                : d.DefaultEnabledForNewTenants;
            list.Add(new TenantModuleStatusDto(d.ModuleKey, d.DisplayName, d.Description, d.IsPublicAvailable, isEnabled));
        }

        // Uključi i eventualne zapise za module koji se planiraju (npr. ako su postavljeni unaprijed u testovima)
        foreach (var kv in map.Where(kv => !moduleRegistry.Exists(kv.Key)))
        {
            list.Add(new TenantModuleStatusDto(kv.Key, kv.Key, "Registrovani modul entitlement", false, kv.Value));
        }

        return list;
    }

    private static void ValidateTenantRequest(SaveTenantRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Code) || r.Code.Trim().Length > 32)
            throw DomainException.Validation("tenant.invalid_code", "Šifra firme je obavezna (maksimalno 32 znaka).");

        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 200)
            throw DomainException.Validation("tenant.invalid_name", "Naziv firme je obavezan (maksimalno 200 znakova).");

        if (string.IsNullOrWhiteSpace(r.TaxIdJib) || r.TaxIdJib.Trim().Length > 20)
            throw DomainException.Validation("tenant.invalid_jib", "JIB firme je obavezan (maksimalno 20 znakova).");
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
