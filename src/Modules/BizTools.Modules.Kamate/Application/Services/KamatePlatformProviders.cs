using System.Globalization;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Kamate.Domain;
using BizTools.Modules.Kamate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Modules.Kamate.Application.Services;

public sealed class KamateDashboardWidgetProvider(
    KamateDbContext db,
    ICurrentUser currentUser) : IDashboardWidgetProvider
{
    private static readonly CultureInfo BsCulture = new("bs-Latn-BA");

    public string ModuleKey => KamatePermissions.ModuleKey;

    public async Task<IReadOnlyList<DashboardWidgetDto>> GetWidgetsAsync(Guid tenantId, CancellationToken ct = default)
    {
        var widgets = new List<DashboardWidgetDto>();

        if (currentUser.HasAnyPermission(KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead))
        {
            var caseCount = await db.InterestCases.AsNoTracking().CountAsync(c => c.TenantId == tenantId, ct);
            var totalInvoiced = await db.InterestInvoices.AsNoTracking()
                .Where(i => i.TenantId == tenantId)
                .SumAsync(i => (decimal?)i.Amount, ct) ?? 0m;

            widgets.Add(new DashboardWidgetDto(
                ModuleKey: KamatePermissions.ModuleKey,
                WidgetKey: "kamate-summary",
                Title: "Kamatni listovi",
                Subtitle: "Aktivni predmeti zatezne i ugovorne kamate",
                SortOrder: 20,
                LinkUrl: "/kamate/predmeti",
                LinkLabel: "Otvori kamatne listove →",
                Metrics:
                [
                    new DashboardWidgetMetricDto("Predmeti", caseCount.ToString(), caseCount > 0 ? "accent" : "neutral"),
                    new DashboardWidgetMetricDto("Ukupno fakturisano", $"{totalInvoiced.ToString("#,##0.00", BsCulture)} BAM", "neutral")
                ]));
        }

        if (currentUser.HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead))
        {
            var loanCount = await db.LoanPlans.AsNoTracking().CountAsync(p => p.TenantId == tenantId, ct);
            var totalPrincipal = await db.LoanPlans.AsNoTracking()
                .Where(p => p.TenantId == tenantId)
                .SumAsync(p => (decimal?)p.PrincipalAmount, ct) ?? 0m;

            widgets.Add(new DashboardWidgetDto(
                ModuleKey: KamatePermissions.ModuleKey,
                WidgetKey: "krediti-summary",
                Title: "Planer kredita i EKS",
                Subtitle: "Sačuvani kreditni planovi i ponude banaka",
                SortOrder: 21,
                LinkUrl: "/kamate/krediti",
                LinkLabel: "Otvori planer kredita →",
                Metrics:
                [
                    new DashboardWidgetMetricDto("Kreditni planovi", loanCount.ToString(), loanCount > 0 ? "good" : "neutral"),
                    new DashboardWidgetMetricDto("Ukupna glavnica", $"{totalPrincipal.ToString("#,##0.00", BsCulture)} BAM", "neutral")
                ]));
        }

        return widgets;
    }
}

public sealed class KamateSearchProvider(
    KamateDbContext db,
    ICurrentUser currentUser) : ISearchProvider
{
    public string ModuleKey => KamatePermissions.ModuleKey;

    public async Task<IReadOnlyList<SearchHitDto>> SearchAsync(
        Guid? tenantId,
        string query,
        int maxResults,
        CancellationToken ct = default)
    {
        var term = query.Trim().ToLowerInvariant();
        var hits = new List<SearchHitDto>();

        if (currentUser.HasAnyPermission(KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead))
        {
            var caseQuery = db.InterestCases.AsNoTracking().Where(c =>
                c.CaseNumber.ToLower().Contains(term) ||
                c.Title.ToLower().Contains(term) ||
                c.PartnerName.ToLower().Contains(term));

            if (tenantId.HasValue)
                caseQuery = caseQuery.Where(c => c.TenantId == tenantId.Value);

            var cases = await caseQuery
                .OrderByDescending(c => c.UpdatedAt)
                .Take(5)
                .Select(c => new SearchHitDto(
                    KamatePermissions.ModuleKey, "Kamatni list", c.Id.ToString(),
                    $"{c.CaseNumber} · {c.Title}", c.PartnerName, "/kamate/predmeti"))
                .ToListAsync(ct);
            hits.AddRange(cases);

            var invQuery = db.InterestInvoices.AsNoTracking().Where(i => i.InvoiceNumber.ToLower().Contains(term));
            if (tenantId.HasValue)
                invQuery = invQuery.Where(i => i.TenantId == tenantId.Value);

            var invs = await invQuery
                .Take(5)
                .Select(i => new SearchHitDto(
                    KamatePermissions.ModuleKey, "Račun (kamate)", i.Id.ToString(),
                    i.InvoiceNumber, $"Dospijeće {i.DueDate:dd.MM.yyyy} · {i.Amount:N2}", "/kamate/predmeti"))
                .ToListAsync(ct);
            hits.AddRange(invs);
        }

        if (currentUser.HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead))
        {
            var loanQuery = db.LoanPlans.AsNoTracking().Where(p =>
                p.Name.ToLower().Contains(term) ||
                p.BankName.ToLower().Contains(term));

            if (tenantId.HasValue)
                loanQuery = loanQuery.Where(p => p.TenantId == tenantId.Value);

            var loans = await loanQuery
                .OrderByDescending(p => p.UpdatedAt)
                .Take(5)
                .Select(p => new SearchHitDto(
                    KamatePermissions.ModuleKey, "Kreditni plan", p.Id.ToString(),
                    p.Name, $"{p.BankName} · {p.PrincipalAmount:N2} {p.Currency}", "/kamate/krediti"))
                .ToListAsync(ct);
            hits.AddRange(loans);
        }

        return hits.Take(maxResults).ToList();
    }
}
