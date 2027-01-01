using BizTools.Core.Contracts.Accounts;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Events;
using BizTools.Core.Contracts.Partners;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Modules.Bilans.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Modules.Bilans.Application.Services;

public sealed record LedgerEntryDto(
    Guid Id,
    string AccountCode,
    DateOnly PostingDate,
    DateOnly? DocumentDate,
    DateOnly? DueDate,
    string DocumentNumber,
    string? PartnerId,
    string? PartnerName,
    string Description,
    decimal Debit,
    decimal Credit,
    decimal RunningBalance,
    string? CostCenter = null,
    string? ProfitCenter = null,
    string? ProjectCode = null,
    Guid? CorePartnerId = null);

public sealed record LedgerImportSummaryDto(
    Guid TenantId,
    Guid FiscalPeriodId,
    string FileName,
    int ImportedCount,
    decimal TotalDebit,
    decimal TotalCredit,
    int DistinctAccounts,
    int DistinctPartners,
    int GeneratedTrialBalancesCount = 0,
    IReadOnlyList<string>? GeneratedTrialBalancePeriods = null,
    int MatchedCorePartnersCount = 0);

public sealed record ImportLedgerRowsRequest(
    Guid TenantId,
    Guid FiscalPeriodId,
    string FileName,
    bool ReplaceExisting,
    IReadOnlyList<ParsedLedgerRow> Rows,
    bool IncludesOpeningBalance = false);

public sealed record AgingPartnerRowDto(
    string PartnerName,
    decimal Bucket0To30,
    decimal Bucket31To60,
    decimal Bucket61To90,
    decimal BucketOver90,
    decimal TotalOpen);

public sealed record AgingSummaryDto(
    string Side, // "Receivables" | "Payables"
    DateOnly AsOfDate,
    decimal Total0To30,
    decimal Total31To60,
    decimal Total61To90,
    decimal TotalOver90,
    decimal GrandTotal,
    IReadOnlyList<AgingPartnerRowDto> Partners);

public sealed record TopPartnerDto(
    string PartnerName,
    string? PartnerId,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal NetBalance,
    int TransactionCount);

/// <summary>
/// Uvoz analitičkih kartica konta i cijele glavne knjige, pretraga knjiženja, deterministički aging (0–30, 31–60, 61–90, 90+), Top 10 partnera i automatsko generisanje bruto bilansa.
/// </summary>
public sealed class LedgerService(
    IBilansDbContext db,
    IBilansTenantScope tenantScope,
    ILedgerFileParser fileParser,
    TrialBalanceService trialBalanceService,
    IPartnerResolver partnerResolver,
    IChartOfAccountsService chartOfAccounts,
    IEventBus eventBus,
    IBilansAudit audit)
{
    public async Task<LedgerImportSummaryDto> ImportFromFileAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Stream fileStream,
        string fileName,
        bool replaceExisting = true,
        bool includesOpeningBalance = false,
        CancellationToken ct = default)
    {
        var rows = fileParser.Parse(fileStream, fileName);
        return await ImportRowsAsync(new ImportLedgerRowsRequest(tenantId, fiscalPeriodId, fileName, replaceExisting, rows, includesOpeningBalance), ct);
    }

    public async Task<LedgerImportSummaryDto> ImportRowsAsync(ImportLedgerRowsRequest request, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var period = await db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == request.FiscalPeriodId && p.TenantId == request.TenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (period.Status == FiscalPeriodStatus.Locked)
            throw DomainException.PreconditionFailed("PERIOD_LOCKED",
                $"Fiskalni period {period.DisplayLabel} je zaključan. Otključajte period prije uvoza kartica konta.");

        if (request.Rows.Count == 0)
            throw DomainException.Validation("LEDGER_EMPTY", "Fajl kartice konta ne sadrži nijedno knjiženje.");

        if (request.ReplaceExisting)
        {
            var accountCodes = request.Rows.Select(r => r.AccountCode.Trim()).Distinct().ToList();
            var existing = await db.LedgerEntries
                .Where(e => e.TenantId == request.TenantId && e.FiscalPeriodId == request.FiscalPeriodId && accountCodes.Contains(e.AccountCode))
                .ToListAsync(ct);
            if (existing.Count > 0)
                db.LedgerEntries.RemoveRange(existing);
        }

        // Automatsko uparivanje i dodavanje partnera u centralni šifarnik core.partners (JIB -> ExternalErpCode -> Naziv)
        var partnerCache = new Dictionary<string, Guid?>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in request.Rows)
        {
            var pid = string.IsNullOrWhiteSpace(r.PartnerId) ? null : r.PartnerId.Trim();
            var pname = string.IsNullOrWhiteSpace(r.PartnerName) ? null : r.PartnerName.Trim();
            if (pid is null && pname is null)
                continue;

            var cacheKey = $"{pid ?? ""}|{pname ?? ""}";
            if (partnerCache.ContainsKey(cacheKey))
                continue;

            var looksLikeJib = pid is not null && pid.Length is >= 12 and <= 13 && pid.All(char.IsDigit);
            var acc = r.AccountCode.Trim();
            var resolved = await partnerResolver.ResolveAsync(
                request.TenantId,
                new ResolvePartnerRequest(
                    TaxIdJib: looksLikeJib ? pid : null,
                    ExternalErpCode: looksLikeJib ? null : pid,
                    Name: pname,
                    CreateIfMissing: true,
                    IsCustomer: acc.StartsWith("2", StringComparison.Ordinal),
                    IsSupplier: acc.StartsWith("4", StringComparison.Ordinal)),
                ct);

            partnerCache[cacheKey] = resolved?.Id;
        }

        // Prepoznati nazivi konta iz dokumenta (ako kolona Naziv konta ili "2110 - Naziv" postoji u fajlu)
        var importedAccountNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in request.Rows)
        {
            var code = r.AccountCode.Trim();
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(r.AccountName))
                continue;
            var candidate = r.AccountName.Trim();
            if (!importedAccountNames.ContainsKey(code) &&
                !candidate.Equals(code, StringComparison.OrdinalIgnoreCase) &&
                !candidate.Equals($"Konto {code}", StringComparison.OrdinalIgnoreCase))
            {
                importedAccountNames[code] = candidate;
            }
        }

        var now = DateTimeOffset.UtcNow;
        var entities = request.Rows.Select(r =>
        {
            var pid = string.IsNullOrWhiteSpace(r.PartnerId) ? null : r.PartnerId.Trim();
            var pname = string.IsNullOrWhiteSpace(r.PartnerName) ? null : r.PartnerName.Trim();
            Guid? corePartnerId = null;
            if (pid is not null || pname is not null)
                partnerCache.TryGetValue($"{pid ?? ""}|{pname ?? ""}", out corePartnerId);

            return new LedgerEntry
            {
                TenantId = request.TenantId,
                FiscalPeriodId = request.FiscalPeriodId,
                AccountCode = r.AccountCode.Trim(),
                PostingDate = r.PostingDate,
                DocumentDate = r.DocumentDate,
                DueDate = r.DueDate,
                DocumentNumber = r.DocumentNumber?.Trim() ?? string.Empty,
                PartnerId = pid,
                CorePartnerId = corePartnerId,
                PartnerName = pname,
                Description = r.Description?.Trim() ?? string.Empty,
                Debit = Math.Round(r.Debit, 2),
                Credit = Math.Round(r.Credit, 2),
                RunningBalance = Math.Round(r.RunningBalance, 2),
                CostCenter = string.IsNullOrWhiteSpace(r.CostCenter) ? null : r.CostCenter.Trim(),
                ProfitCenter = string.IsNullOrWhiteSpace(r.ProfitCenter) ? null : r.ProfitCenter.Trim(),
                ProjectCode = string.IsNullOrWhiteSpace(r.ProjectCode) ? null : r.ProjectCode.Trim(),
                ImportedAt = now
            };
        }).ToList();

        db.LedgerEntries.AddRange(entities);
        await db.SaveChangesAsync(ct);

        // Automatska registracija konta (sa prepoznatim nazivima iz dokumenta) u core.company_accounts
        var distinctAccounts = entities
            .Select(e => e.AccountCode)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(c => new RegisterImportedAccountItem(
                c,
                importedAccountNames.TryGetValue(c, out var accName) ? accName : $"Konto {c}"))
            .ToList();
        if (distinctAccounts.Count > 0)
        {
            await chartOfAccounts.EnsureAccountsExistAsync(request.TenantId, distinctAccounts, ct);
        }

        var generatedPeriods = new List<string>();
        if (request.IncludesOpeningBalance)
        {
            generatedPeriods = await GenerateTrialBalancesFromLedgerEntriesAsync(
                request.TenantId, request.FileName, entities, importedAccountNames, ct);
        }

        var matchedCorePartners = entities
            .Where(e => e.CorePartnerId.HasValue)
            .Select(e => e.CorePartnerId!.Value)
            .Distinct()
            .Count();

        await audit.LogAsync("LedgerEntries", request.FiscalPeriodId.ToString(), "Imported", request.TenantId,
            changes: new
            {
                request.FileName,
                count = entities.Count,
                request.ReplaceExisting,
                request.IncludesOpeningBalance,
                generatedTrialBalances = generatedPeriods.Count,
                matchedCorePartners
            }, ct: ct);

        await eventBus.PublishAsync(new LedgerImportedEvent(
            request.TenantId, request.FiscalPeriodId, entities.Count, matchedCorePartners, DateTimeOffset.UtcNow), ct);

        return new LedgerImportSummaryDto(
            request.TenantId,
            request.FiscalPeriodId,
            request.FileName,
            entities.Count,
            Math.Round(entities.Sum(e => e.Debit), 2),
            Math.Round(entities.Sum(e => e.Credit), 2),
            entities.Select(e => e.AccountCode).Distinct().Count(),
            entities.Where(e => !string.IsNullOrWhiteSpace(e.PartnerName)).Select(e => e.PartnerName!).Distinct().Count(),
            generatedPeriods.Count,
            generatedPeriods,
            matchedCorePartners);
    }

    /// <summary>
    /// Kada glavna knjiga sadrži početno stanje, automatski otvara nedostajuće mjesečne (1..N) i godišnji (0) period
    /// i deterministički generiše kumulativne bruto bilanse tako da svi zakonski i BI izvještaji rade bez dodatnog uvoza bilansa.
    /// </summary>
    private async Task<List<string>> GenerateTrialBalancesFromLedgerEntriesAsync(
        Guid tenantId,
        string sourceFileName,
        IReadOnlyList<LedgerEntry> entries,
        IReadOnlyDictionary<string, string> importedAccountNames,
        CancellationToken ct)
    {
        var generated = new List<string>();

        // Učitaj poznate nazive konta: prvo iz Kontnog plana firme, zatim iz postojećih bruto bilansa, a prioritet imaju nazivi iz novog fajla
        var knownNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var companyAccounts = await chartOfAccounts.ListAsync(tenantId, null, ct);
        foreach (var ca in companyAccounts)
        {
            if (!string.IsNullOrWhiteSpace(ca.Name))
                knownNames[ca.Code] = ca.Name;
        }

        var existingTbNames = await db.TrialBalanceLines.AsNoTracking()
            .Where(l => l.TenantId == tenantId)
            .GroupBy(l => l.AccountCode)
            .Select(g => new { Code = g.Key, Name = g.Select(x => x.AccountName).FirstOrDefault() })
            .ToListAsync(ct);
        foreach (var row in existingTbNames)
        {
            if (!string.IsNullOrWhiteSpace(row.Name) && !knownNames.ContainsKey(row.Code))
                knownNames[row.Code] = row.Name;
        }

        foreach (var kv in importedAccountNames)
            knownNames[kv.Key] = kv.Value;

        foreach (var yearGroup in entries.GroupBy(e => e.PostingDate.Year).OrderBy(g => g.Key))
        {
            var year = yearGroup.Key;
            var yearEntries = yearGroup.ToList();
            var monthsPresent = yearEntries.Select(e => e.PostingDate.Month).Distinct().OrderBy(m => m).ToList();

            // Ciljni periodi: svi prisutni mjeseci + godišnji (0)
            var targetMonths = monthsPresent.Append(0).Distinct().ToList();

            var existingPeriods = await db.FiscalPeriods
                .Where(p => p.TenantId == tenantId && p.Year == year)
                .ToDictionaryAsync(p => p.Month, ct);

            var periodEntities = new Dictionary<int, FiscalPeriod>(existingPeriods);
            var createdAnyPeriod = false;
            foreach (var m in targetMonths)
            {
                if (!periodEntities.ContainsKey(m))
                {
                    var fp = new FiscalPeriod
                    {
                        TenantId = tenantId,
                        Year = year,
                        Month = m,
                        Status = FiscalPeriodStatus.Open,
                        CreatedAt = DateTimeOffset.UtcNow
                    };
                    db.FiscalPeriods.Add(fp);
                    periodEntities[m] = fp;
                    createdAnyPeriod = true;
                }
            }
            if (createdAnyPeriod)
                await db.SaveChangesAsync(ct);

            foreach (var m in targetMonths)
            {
                var targetPeriod = periodEntities[m];
                if (targetPeriod.Status == FiscalPeriodStatus.Locked)
                    continue;

                var cutoffDate = m == 0
                    ? new DateOnly(year, 12, 31)
                    : new DateOnly(year, m, DateTime.DaysInMonth(year, m));

                var slice = yearEntries.Where(e => e.PostingDate <= cutoffDate).ToList();
                if (slice.Count == 0) continue;

                var tbRows = BuildTrialBalanceRowsFromLedger(slice, knownNames);
                if (tbRows.Count == 0) continue;

                await trialBalanceService.ImportRowsAsync(
                    new ImportTrialBalanceRowsRequest(
                        tenantId,
                        targetPeriod.Id,
                        $"GL_auto_{sourceFileName}",
                        TrialBalanceImportMode.Cumulative,
                        tbRows),
                    ct);

                generated.Add(targetPeriod.DisplayLabel);
            }
        }

        return generated;
    }

    private static List<ParsedTrialBalanceRow> BuildTrialBalanceRowsFromLedger(
        IReadOnlyList<LedgerEntry> entries,
        IReadOnlyDictionary<string, string> knownNames)
    {
        static bool IsOpeningEntry(LedgerEntry e)
        {
            if (e.PostingDate.Month != 1 || e.PostingDate.Day != 1) return false;
            var doc = (e.DocumentNumber ?? string.Empty).Trim();
            var desc = (e.Description ?? string.Empty).Trim();
            return doc == "0" ||
                   doc.StartsWith("PS", StringComparison.OrdinalIgnoreCase) ||
                   doc.StartsWith("OTV", StringComparison.OrdinalIgnoreCase) ||
                   desc.Contains("početn", StringComparison.OrdinalIgnoreCase) ||
                   desc.Contains("pocetn", StringComparison.OrdinalIgnoreCase) ||
                   desc.Contains("otvaranj", StringComparison.OrdinalIgnoreCase);
        }

        var rows = new List<ParsedTrialBalanceRow>();
        foreach (var grp in entries.GroupBy(e => e.AccountCode.Trim(), StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            decimal openD = 0m, openC = 0m, perD = 0m, perC = 0m;
            foreach (var e in grp)
            {
                if (IsOpeningEntry(e))
                {
                    openD += e.Debit;
                    openC += e.Credit;
                }
                else
                {
                    perD += e.Debit;
                    perC += e.Credit;
                }
            }

            openD = Math.Round(openD, 2);
            openC = Math.Round(openC, 2);
            perD = Math.Round(perD, 2);
            perC = Math.Round(perC, 2);

            var net = Math.Round((openD + perD) - (openC + perC), 2);
            var closeD = net > 0m ? net : 0m;
            var closeC = net < 0m ? -net : 0m;

            var name = knownNames.TryGetValue(grp.Key, out var kn) && !string.IsNullOrWhiteSpace(kn)
                ? kn
                : $"Konto {grp.Key}";

            rows.Add(new ParsedTrialBalanceRow(grp.Key, name, openD, openC, perD, perC, closeD, closeC));
        }

        return rows;
    }

    public async Task<IReadOnlyList<LedgerEntryDto>> QueryEntriesAsync(
        Guid tenantId,
        Guid? fiscalPeriodId = null,
        string? accountCode = null,
        DateOnly? dateFrom = null,
        DateOnly? dateTo = null,
        string? partner = null,
        int limit = 500,
        CancellationToken ct = default)
    {
        var (items, _) = await QueryEntriesWithTotalAsync(tenantId, fiscalPeriodId, accountCode, dateFrom, dateTo, partner, limit, ct);
        return items;
    }

    public async Task<(IReadOnlyList<LedgerEntryDto> Items, int TotalCount)> QueryEntriesWithTotalAsync(
        Guid tenantId,
        Guid? fiscalPeriodId = null,
        string? accountCode = null,
        DateOnly? dateFrom = null,
        DateOnly? dateTo = null,
        string? partner = null,
        int limit = 500,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        var clamped = Math.Clamp(limit, 1, 10000);
        var query = db.LedgerEntries.AsNoTracking().Where(e => e.TenantId == tenantId);

        if (allowedYear.HasValue)
        {
            var allowedPeriodIds = await db.FiscalPeriods.AsNoTracking()
                .Where(p => p.TenantId == tenantId && p.Year == allowedYear.Value)
                .Select(p => p.Id)
                .ToListAsync(ct);

            if (fiscalPeriodId.HasValue && !allowedPeriodIds.Contains(fiscalPeriodId.Value))
                throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

            query = query.Where(e => allowedPeriodIds.Contains(e.FiscalPeriodId));
        }

        if (fiscalPeriodId.HasValue)
            query = query.Where(e => e.FiscalPeriodId == fiscalPeriodId.Value);

        if (!string.IsNullOrWhiteSpace(accountCode))
        {
            var pref = accountCode.Trim();
            query = query.Where(e => e.AccountCode.StartsWith(pref));
        }

        if (dateFrom.HasValue)
            query = query.Where(e => e.PostingDate >= dateFrom.Value);

        if (dateTo.HasValue)
            query = query.Where(e => e.PostingDate <= dateTo.Value);

        if (!string.IsNullOrWhiteSpace(partner))
        {
            var term = partner.Trim().ToLower();
            query = query.Where(e =>
                (e.PartnerName != null && e.PartnerName.ToLower().Contains(term)) ||
                (e.PartnerId != null && e.PartnerId.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(e => e.PostingDate)
            .ThenBy(e => e.AccountCode)
            .Take(clamped)
            .Select(e => new LedgerEntryDto(
                e.Id, e.AccountCode, e.PostingDate, e.DocumentDate, e.DueDate,
                e.DocumentNumber, e.PartnerId, e.PartnerName, e.Description,
                e.Debit, e.Credit, e.RunningBalance, e.CostCenter, e.ProfitCenter, e.ProjectCode, e.CorePartnerId))
            .ToListAsync(ct);

        return (items, totalCount);
    }

    public async Task<AgingSummaryDto> ComputeAgingAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        string side = "Receivables",
        DateOnly? asOfDate = null,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var tenant = await tenantScope.GetTenantHeaderAsync(tenantId, ct);

        var period = await db.FiscalPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == fiscalPeriodId && p.TenantId == tenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        if (allowedYear.HasValue && period.Year != allowedYear.Value)
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var isReceivables = !string.Equals(side, "Payables", StringComparison.OrdinalIgnoreCase);
        var prefixes = GetPartnerAccountPrefixes(tenant.Jurisdiction, isReceivables);

        var entries = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.FiscalPeriodId == fiscalPeriodId)
            .ToListAsync(ct);

        var filtered = entries.Where(e => prefixes.Any(p => e.AccountCode.StartsWith(p, StringComparison.Ordinal))).ToList();
        var refDate = asOfDate ?? DefaultAsOfDate(period);

        return ComputeAgingPure(filtered, isReceivables, refDate);
    }

    public async Task<IReadOnlyList<TopPartnerDto>> GetTopPartnersAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        string side = "Customers",
        int top = 10,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var tenant = await tenantScope.GetTenantHeaderAsync(tenantId, ct);

        var period = await db.FiscalPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == fiscalPeriodId && p.TenantId == tenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        if (allowedYear.HasValue && period.Year != allowedYear.Value)
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var isCustomers = !string.Equals(side, "Suppliers", StringComparison.OrdinalIgnoreCase);
        var prefixes = GetPartnerAccountPrefixes(tenant.Jurisdiction, isCustomers);

        var entries = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.TenantId == tenantId && e.FiscalPeriodId == fiscalPeriodId)
            .ToListAsync(ct);

        var filtered = entries
            .Where(e => prefixes.Any(p => e.AccountCode.StartsWith(p, StringComparison.Ordinal)))
            .Where(e => !string.IsNullOrWhiteSpace(e.PartnerName));

        return filtered
            .GroupBy(e => e.PartnerName!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var td = Math.Round(g.Sum(x => x.Debit), 2);
                var tc = Math.Round(g.Sum(x => x.Credit), 2);
                var net = isCustomers ? Math.Round(td - tc, 2) : Math.Round(tc - td, 2);
                return new TopPartnerDto(g.Key, g.First().PartnerId, td, tc, net, g.Count());
            })
            .OrderByDescending(x => isCustomers ? x.TotalDebit : x.TotalCredit)
            .Take(Math.Clamp(top, 1, 50))
            .ToList();
    }

    public static AgingSummaryDto ComputeAgingPure(IReadOnlyList<LedgerEntry> entries, bool isReceivables, DateOnly asOfDate)
    {
        var partnerRows = new List<AgingPartnerRowDto>();

        foreach (var group in entries.GroupBy(e => string.IsNullOrWhiteSpace(e.PartnerName) ? "Nepoznat partner" : e.PartnerName.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            // FIFO raspored uplata na najstarije fakture za deterministički aging
            var invoices = group
                .Select(e => new { Amount = isReceivables ? e.Debit : e.Credit, RefDate = e.DueDate ?? e.PostingDate })
                .Where(x => x.Amount > 0m)
                .OrderBy(x => x.RefDate)
                .ToList();

            var totalPayments = group.Sum(e => isReceivables ? e.Credit : e.Debit);

            decimal b0 = 0m, b31 = 0m, b61 = 0m, b90 = 0m;
            var remainingPayment = totalPayments;

            foreach (var inv in invoices)
            {
                var open = inv.Amount;
                if (remainingPayment > 0m)
                {
                    var applied = Math.Min(open, remainingPayment);
                    open -= applied;
                    remainingPayment -= applied;
                }

                if (open <= 0m) continue;

                var ageDays = Math.Max(0, asOfDate.DayNumber - inv.RefDate.DayNumber);
                if (ageDays <= 30) b0 += open;
                else if (ageDays <= 60) b31 += open;
                else if (ageDays <= 90) b61 += open;
                else b90 += open;
            }

            var totalOpen = Math.Round(b0 + b31 + b61 + b90, 2);
            if (totalOpen > 0m)
            {
                partnerRows.Add(new AgingPartnerRowDto(
                    group.Key, Math.Round(b0, 2), Math.Round(b31, 2), Math.Round(b61, 2), Math.Round(b90, 2), totalOpen));
            }
        }

        partnerRows = partnerRows.OrderByDescending(p => p.TotalOpen).ToList();

        return new AgingSummaryDto(
            isReceivables ? "Receivables" : "Payables",
            asOfDate,
            Math.Round(partnerRows.Sum(p => p.Bucket0To30), 2),
            Math.Round(partnerRows.Sum(p => p.Bucket31To60), 2),
            Math.Round(partnerRows.Sum(p => p.Bucket61To90), 2),
            Math.Round(partnerRows.Sum(p => p.BucketOver90), 2),
            Math.Round(partnerRows.Sum(p => p.TotalOpen), 2),
            partnerRows);
    }

    internal static string[] GetPartnerAccountPrefixes(Jurisdiction jurisdiction, bool isReceivables)
    {
        if (!isReceivables)
            return ["43"]; // Dobavljači u FBiH (432*) i RS (43*)

        return jurisdiction == Jurisdiction.RS
            ? ["20"] // Kupci u RS
            : ["21"]; // Kupci u FBiH i Brčkom
    }

    internal static string[] GetCashAccountPrefixes(Jurisdiction jurisdiction) =>
        jurisdiction == Jurisdiction.RS ? ["24"] : ["20"];

    private static DateOnly DefaultAsOfDate(FiscalPeriod period) =>
        period.Month == 0
            ? new DateOnly(period.Year, 12, 31)
            : new DateOnly(period.Year, period.Month, DateTime.DaysInMonth(period.Year, period.Month));
}
