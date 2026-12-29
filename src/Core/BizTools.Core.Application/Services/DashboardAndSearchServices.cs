using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Dtos;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Security;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Core.Application.Services;

/// <summary>
/// Dinamička Komandna tabla (Dashboard) koja agregira widgete registrovanih i aktivnih modula za firmu.
/// </summary>
public sealed class DashboardService(
    ICoreDbContext db,
    ICurrentUser currentUser,
    TenantScopeService scopeService,
    IModuleEntitlementService entitlementService,
    IEnumerable<IDashboardWidgetProvider> widgetProviders)
{
    public async Task<DashboardSummaryDto> GetSummaryAsync(Guid? tenantId, CancellationToken ct = default)
    {
        var tenantQuery = db.Tenants.AsNoTracking().Where(t => t.IsActive);
        if (!currentUser.HasAllTenantsAccess())
        {
            var allowed = currentUser.AllowedTenantIds;
            tenantQuery = tenantQuery.Where(t => allowed.Contains(t.Id));
        }

        var totalTenants = await tenantQuery.CountAsync(ct);

        Guid? effectiveTenantId = tenantId;
        string? tenantName = null;

        if (effectiveTenantId.HasValue)
        {
            await scopeService.EnsureCanReadTenantAsync(effectiveTenantId.Value, ct);
            tenantName = await db.Tenants.AsNoTracking()
                .Where(t => t.Id == effectiveTenantId.Value)
                .Select(t => t.Name)
                .FirstOrDefaultAsync(ct);
        }
        else
        {
            var first = await tenantQuery.OrderBy(t => t.Code).Select(t => new { t.Id, t.Name }).FirstOrDefaultAsync(ct);
            if (first is not null)
            {
                effectiveTenantId = first.Id;
                tenantName = first.Name;
            }
        }

        var activePartners = 0;
        var accountsCount = 0;
        var enabledModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var widgets = new List<DashboardWidgetDto>();

        if (effectiveTenantId.HasValue)
        {
            activePartners = await db.Partners.AsNoTracking()
                .CountAsync(p => p.TenantId == effectiveTenantId.Value && p.IsActive, ct);

            accountsCount = await db.CompanyAccounts.AsNoTracking()
                .CountAsync(a => a.TenantId == effectiveTenantId.Value && a.IsActive, ct);

            var enabledSet = await entitlementService.GetEnabledModuleKeysAsync(effectiveTenantId.Value, ct);
            foreach (var k in enabledSet) enabledModules.Add(k);

            foreach (var provider in widgetProviders)
            {
                if (!enabledModules.Contains(provider.ModuleKey))
                    continue;

                var providerWidgets = await provider.GetWidgetsAsync(effectiveTenantId.Value, ct);
                widgets.AddRange(providerWidgets);
            }
        }

        var unreadNotifications = currentUser.UserId.HasValue
            ? await db.Notifications.AsNoTracking().CountAsync(n => n.UserId == currentUser.UserId.Value && !n.IsRead, ct)
            : 0;

        var quickActions = new List<QuickActionDto>();
        if (currentUser.HasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite))
        {
            quickActions.Add(new QuickActionDto(
                "new-partner", "Novi partner", "Dodaj kupca, dobavljača ili banku u centralni šifarnik", "/partneri?akcija=novi", "core"));
        }
        if (currentUser.HasAnyPermission(CorePermissions.AccountsAssignedRead, CorePermissions.AccountsAllRead))
        {
            quickActions.Add(new QuickActionDto(
                "chart-of-accounts", "Kontni plan", "Pregled i dopuna analitičkih konta firme", "/kontni-plan", "core"));
        }
        if (currentUser.HasAnyPermission(CorePermissions.TenantsAssignedWrite, CorePermissions.TenantsAllWrite))
        {
            quickActions.Add(new QuickActionDto(
                "manage-tenants", "Firme i moduli", "Upravljanje firmama i aktivacija modula", "/firme", "core"));
        }
        if (currentUser.HasPermission(CorePermissions.McpUse))
        {
            quickActions.Add(new QuickActionDto(
                "mcp-access", "Pristup iz chata", "Generiši token za Claude / AI klijenta", "/mcp-pristup", "core"));
        }

        return new DashboardSummaryDto(
            effectiveTenantId,
            tenantName,
            totalTenants,
            activePartners,
            accountsCount,
            unreadNotifications,
            enabledModules.OrderBy(x => x).ToList(),
            widgets.OrderBy(w => w.SortOrder).ThenBy(w => w.Title).ToList(),
            quickActions);
    }
}

/// <summary>
/// Centralna univerzalna pretraga na nivou cijele platforme (Jezgra + svi aktivni moduli).
/// </summary>
public sealed class SearchService(
    ICoreDbContext db,
    ICurrentUser currentUser,
    TenantScopeService scopeService,
    IModuleEntitlementService entitlementService,
    IEnumerable<ISearchProvider> searchProviders)
{
    public async Task<IReadOnlyList<SearchHitDto>> SearchAsync(
        Guid? tenantId,
        string query,
        int maxResults = 30,
        CancellationToken ct = default)
    {
        var term = query?.Trim() ?? string.Empty;
        if (term.Length < 2)
            return [];

        var lowered = term.ToLowerInvariant();
        var take = Math.Clamp(maxResults, 1, 100);
        var hits = new List<SearchHitDto>();

        // 1. Pretraga firmi
        var tenantsQuery = db.Tenants.AsNoTracking().Where(t =>
            t.Name.ToLower().Contains(lowered) ||
            t.Code.ToLower().Contains(lowered) ||
            t.TaxIdJib.ToLower().Contains(lowered));

        if (!currentUser.HasAllTenantsAccess())
        {
            var allowed = currentUser.AllowedTenantIds;
            tenantsQuery = tenantsQuery.Where(t => allowed.Contains(t.Id));
        }

        var matchedTenants = await tenantsQuery
            .OrderBy(t => t.Name)
            .Take(10)
            .Select(t => new SearchHitDto(
                "core", "Firma", t.Id.ToString(), t.Name, $"{t.Code} · JIB {t.TaxIdJib}", $"/firme"))
            .ToListAsync(ct);
        hits.AddRange(matchedTenants);

        // 2. Pretraga partnera i konta (u aktivnoj firmi ili svim dostupnim firmama)
        if (tenantId.HasValue)
        {
            await scopeService.EnsureCanReadTenantAsync(tenantId.Value, ct);
        }

        if (currentUser.HasAnyPermission(CorePermissions.PartnersAssignedRead, CorePermissions.PartnersAllRead))
        {
            var partnerQuery = db.Partners.AsNoTracking().Where(p =>
                p.Name.ToLower().Contains(lowered) ||
                p.Code.ToLower().Contains(lowered) ||
                (p.TaxIdJib != null && p.TaxIdJib.ToLower().Contains(lowered)));

            if (tenantId.HasValue)
                partnerQuery = partnerQuery.Where(p => p.TenantId == tenantId.Value);
            else if (!currentUser.HasAllTenantsAccess())
            {
                var allowed = currentUser.AllowedTenantIds;
                partnerQuery = partnerQuery.Where(p => allowed.Contains(p.TenantId));
            }

            var matchedPartners = await partnerQuery
                .OrderBy(p => p.Name)
                .Take(10)
                .Select(p => new SearchHitDto(
                    "core", "Partner", p.Id.ToString(), p.Name,
                    p.TaxIdJib != null ? $"{p.Code} · JIB {p.TaxIdJib}" : p.Code,
                    $"/partneri/{p.Id}"))
                .ToListAsync(ct);
            hits.AddRange(matchedPartners);
        }

        if (currentUser.HasAnyPermission(CorePermissions.AccountsAssignedRead, CorePermissions.AccountsAllRead))
        {
            var accQuery = db.CompanyAccounts.AsNoTracking().Where(a =>
                a.Code.ToLower().Contains(lowered) ||
                a.Name.ToLower().Contains(lowered));

            if (tenantId.HasValue)
                accQuery = accQuery.Where(a => a.TenantId == tenantId.Value);
            else if (!currentUser.HasAllTenantsAccess())
            {
                var allowed = currentUser.AllowedTenantIds;
                accQuery = accQuery.Where(a => allowed.Contains(a.TenantId));
            }

            var matchedAccounts = await accQuery
                .OrderBy(a => a.Code)
                .Take(10)
                .Select(a => new SearchHitDto(
                    "core", "Konto", a.Id.ToString(), $"{a.Code} — {a.Name}",
                    $"Klasa {a.ClassDigit}", "/kontni-plan"))
                .ToListAsync(ct);
            hits.AddRange(matchedAccounts);
        }

        // 3. Pretraga registrovanih i uključenih modula
        IReadOnlySet<string>? enabledForTenant = tenantId.HasValue
            ? await entitlementService.GetEnabledModuleKeysAsync(tenantId.Value, ct)
            : null;

        foreach (var provider in searchProviders)
        {
            if (enabledForTenant is not null && !enabledForTenant.Contains(provider.ModuleKey))
                continue;

            var modHits = await provider.SearchAsync(tenantId, term, 10, ct);
            hits.AddRange(modHits);
        }

        return hits.Take(take).ToList();
    }
}
