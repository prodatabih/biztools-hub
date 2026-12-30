using System.Globalization;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Modules.Bilans.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Modules.Bilans.Application.Services;

public sealed class BilansDashboardWidgetProvider(
    IBilansDbContext db,
    ControllingService controllingService,
    ICurrentUser currentUser) : IDashboardWidgetProvider
{
    private static readonly CultureInfo BsCulture = new("bs-Latn-BA");

    public string ModuleKey => BilansPermissions.ModuleKey;

    public async Task<IReadOnlyList<DashboardWidgetDto>> GetWidgetsAsync(Guid tenantId, CancellationToken ct = default)
    {
        var widgets = new List<DashboardWidgetDto>();

        var latestPeriod = await db.FiscalPeriods.AsNoTracking()
            .Where(p => p.TenantId == tenantId)
            .OrderByDescending(p => p.Year)
            .ThenByDescending(p => p.Month)
            .FirstOrDefaultAsync(ct);

        if (currentUser.HasAnyPermission(BilansPermissions.ReportsAssignedRead, BilansPermissions.ControllingAssignedRead))
        {
            var periodCount = await db.FiscalPeriods.AsNoTracking().CountAsync(p => p.TenantId == tenantId, ct);
            var snapshotCount = await db.ReportSnapshots.AsNoTracking().CountAsync(s => s.TenantId == tenantId, ct);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var openPastPeriods = await db.FiscalPeriods.AsNoTracking()
                .CountAsync(p => p.TenantId == tenantId
                    && p.Status == FiscalPeriodStatus.Open
                    && (p.Year < today.Year || (p.Year == today.Year && p.Month < today.Month)), ct);

            var metrics = new List<DashboardWidgetMetricDto>
            {
                new("Fiskalni periodi", periodCount.ToString(), periodCount > 0 ? "accent" : "neutral"),
                new("Snimci izvještaja", snapshotCount.ToString(), snapshotCount > 0 ? "good" : "neutral")
            };

            if (openPastPeriods > 0)
            {
                metrics.Add(new("Nezaključani prošli periodi", openPastPeriods.ToString(), "warn"));
            }

            string subtitle = latestPeriod is null
                ? "Otvorite fiskalni period i uvezite bruto bilans"
                : openPastPeriods > 0
                    ? $"Posljednji period: {latestPeriod.DisplayLabel} · {openPastPeriods} prošlih perioda čeka zaključavanje"
                    : $"Posljednji period: {latestPeriod.DisplayLabel}";

            if (latestPeriod is not null && currentUser.HasPermission(BilansPermissions.ControllingAssignedRead))
            {
                try
                {
                    var hasTb = await db.TrialBalanceImports.AsNoTracking()
                        .AnyAsync(i => i.TenantId == tenantId && i.FiscalPeriodId == latestPeriod.Id && i.IsActiveVersion, ct);

                    if (hasTb)
                    {
                        var exec = await controllingService.GetExecutiveKpisAsync(tenantId, latestPeriod.Id, null, ct);
                        var greenCount = exec.Cards.Count(c => c.TrafficLight == "good");
                        var yellowCount = exec.Cards.Count(c => c.TrafficLight == "warn");
                        var redCount = exec.Cards.Count(c => c.TrafficLight == "bad");
                        var kpiTone = redCount > 0 ? "bad" : yellowCount > 0 ? "warn" : "good";
                        metrics =
                        [
                            new("Obrtni kapital (NWC)", $"{exec.NetWorkingCapital.ToString("#,##0.00", BsCulture)} {exec.Currency}", exec.NetWorkingCapital >= 0 ? "good" : "bad"),
                            new("Neto dug", $"{exec.NetDebt.ToString("#,##0.00", BsCulture)} {exec.Currency}", "neutral"),
                            new("KPI semafor", $"{greenCount} zel. / {yellowCount} žut. / {redCount} crv.", kpiTone)
                        ];

                        var anomalies = await controllingService.GetRollingAnomaliesAsync(tenantId, latestPeriod.Id, 6, ct);
                        var openAnomalies = anomalies.Count(a => string.Equals(a.ReviewStatus, "Open", StringComparison.OrdinalIgnoreCase));
                        var criticalOpen = anomalies.Count(a => string.Equals(a.ReviewStatus, "Open", StringComparison.OrdinalIgnoreCase) && string.Equals(a.Severity, "Critical", StringComparison.OrdinalIgnoreCase));

                        widgets.Add(new DashboardWidgetDto(
                            ModuleKey: BilansPermissions.ModuleKey,
                            WidgetKey: "bilans-anomalies",
                            Title: "Anomalije knjiženja",
                            Subtitle: $"Period {latestPeriod.DisplayLabel} — detektovana odstupanja",
                            SortOrder: 11,
                            LinkUrl: "/bilans/kontroling",
                            LinkLabel: "Pregledaj anomalije →",
                            Metrics:
                            [
                                new("Otvorene anomalije", openAnomalies.ToString(), openAnomalies == 0 ? "good" : "warn"),
                                new("Kritične", criticalOpen.ToString(), criticalOpen == 0 ? "good" : "bad")
                            ]));
                    }
                }
                catch
                {
                    // Ako nema mapiranih podataka za executive KPI, prikaži osnovni sažetak
                }
            }

            widgets.Insert(0, new DashboardWidgetDto(
                ModuleKey: BilansPermissions.ModuleKey,
                WidgetKey: "bilans-executive",
                Title: "Analiza bilansa i KPI",
                Subtitle: subtitle,
                SortOrder: 10,
                LinkUrl: "/bilans/kontroling",
                LinkLabel: "Otvori BI i kontroling →",
                Metrics: metrics));
        }

        return widgets;
    }
}

public sealed class BilansSearchProvider(
    IBilansDbContext db,
    ICurrentUser currentUser) : ISearchProvider
{
    public string ModuleKey => BilansPermissions.ModuleKey;

    public async Task<IReadOnlyList<SearchHitDto>> SearchAsync(
        Guid? tenantId,
        string query,
        int maxResults,
        CancellationToken ct = default)
    {
        var term = query.Trim().ToLowerInvariant();
        var hits = new List<SearchHitDto>();

        if (currentUser.HasPermission(BilansPermissions.PeriodsAssignedRead))
        {
            var periodQ = db.FiscalPeriods.AsNoTracking();
            if (tenantId.HasValue)
                periodQ = periodQ.Where(p => p.TenantId == tenantId.Value);

            var periods = await periodQ
                .OrderByDescending(p => p.Year)
                .ThenByDescending(p => p.Month)
                .Take(50)
                .ToListAsync(ct);

            hits.AddRange(periods
                .Where(p => p.DisplayLabel.ToLowerInvariant().Contains(term) || p.Year.ToString().Contains(term))
                .Take(5)
                .Select(p => new SearchHitDto(
                    BilansPermissions.ModuleKey,
                    "Fiskalni period",
                    p.Id.ToString(),
                    p.DisplayLabel,
                    p.Status == FiscalPeriodStatus.Locked ? "Zaključan" : "Otvoren",
                    "/bilans/periodi")));
        }

        if (currentUser.HasPermission(BilansPermissions.AnalyticsAssignedQuery))
        {
            var analQ = db.SavedAnalyses.AsNoTracking()
                .Where(a => a.Name.ToLower().Contains(term) || (a.Description != null && a.Description.ToLower().Contains(term)));
            if (tenantId.HasValue)
                analQ = analQ.Where(a => a.TenantId == tenantId.Value);

            var analyses = await analQ
                .OrderByDescending(a => a.CreatedAt)
                .Take(5)
                .Select(a => new SearchHitDto(
                    BilansPermissions.ModuleKey,
                    "Sačuvana analiza",
                    a.Id.ToString(),
                    a.Name,
                    a.Description ?? a.NaturalLanguagePrompt,
                    "/bilans/analitika"))
                .ToListAsync(ct);
            hits.AddRange(analyses);
        }

        if (currentUser.HasPermission(BilansPermissions.ControllingAssignedRead))
        {
            var budQ = db.BudgetVersions.AsNoTracking().Where(b => b.Name.ToLower().Contains(term));
            if (tenantId.HasValue)
                budQ = budQ.Where(b => b.TenantId == tenantId.Value);

            var budgets = await budQ
                .OrderByDescending(b => b.FiscalYear)
                .Take(5)
                .Select(b => new SearchHitDto(
                    BilansPermissions.ModuleKey,
                    "Budžet",
                    b.Id.ToString(),
                    $"{b.Name} ({b.FiscalYear})",
                    b.Status == BudgetStatus.Approved ? "Odobren" : "Nacrt",
                    "/bilans/budzet"))
                .ToListAsync(ct);
            hits.AddRange(budgets);
        }

        return hits.Take(maxResults).ToList();
    }
}
