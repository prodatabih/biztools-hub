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
    ILedgerBulkStore bulkStore,
    IBilansTenantScope tenantScope,
    ILedgerFileParser fileParser,
    TrialBalanceService trialBalanceService,
    IPartnerResolver partnerResolver,
    IChartOfAccountsService chartOfAccounts,
    IEventBus eventBus,
    IBilansAudit audit)
{
    public Task<LedgerImportSummaryDto> ImportFromFileAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Stream fileStream,
        string fileName,
        bool replaceExisting = true,
        bool includesOpeningBalance = false,
        CancellationToken ct = default) =>
        ImportFromFileAsync(tenantId, fiscalPeriodId, fileStream, fileName, replaceExisting, includesOpeningBalance, null, ct);

    public async Task<LedgerImportSummaryDto> ImportFromFileAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Stream fileStream,
        string fileName,
        bool replaceExisting,
        bool includesOpeningBalance,
        Func<string, int, int, int, Task>? onProgress,
        CancellationToken ct = default)
    {
        if (onProgress is not null)
            await onProgress("Čitanje i parsiranje fajla…", 5, 0, 0);

        var rows = fileParser.Parse(fileStream, fileName);

        if (onProgress is not null)
            await onProgress($"Parsirano {rows.Count:N0} stavki. Priprema upisa…", 20, 0, rows.Count);

        return await ImportRowsAsync(
            new ImportLedgerRowsRequest(tenantId, fiscalPeriodId, fileName, replaceExisting, rows, includesOpeningBalance),
            onProgress,
            ct);
    }

    public Task<LedgerImportSummaryDto> ImportRowsAsync(ImportLedgerRowsRequest request, CancellationToken ct = default) =>
        ImportRowsAsync(request, null, ct);

    public async Task<LedgerImportSummaryDto> ImportRowsAsync(
        ImportLedgerRowsRequest request,
        Func<string, int, int, int, Task>? onProgress,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var period = await db.FiscalPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == request.FiscalPeriodId && p.TenantId == request.TenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (period.Status == FiscalPeriodStatus.Locked)
            throw DomainException.PreconditionFailed("PERIOD_LOCKED",
                $"Fiskalni period {period.DisplayLabel} je zaključan. Otključajte period prije uvoza kartica konta.");

        if (request.Rows.Count == 0)
            throw DomainException.Validation("LEDGER_EMPTY", "Fajl kartice konta ne sadrži nijedno knjiženje.");

        var totalRows = request.Rows.Count;

        // 1. Batch uparivanje i kreiranje partnera u 2 SQL upita (nula N+1!)
        if (onProgress is not null)
            await onProgress("Uparivanje i registracija partnera…", 25, 0, totalRows);

        var batchItems = new List<ResolvePartnerBatchItem>();
        var seenPartnerKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in request.Rows)
        {
            var pid = string.IsNullOrWhiteSpace(r.PartnerId) ? null : r.PartnerId.Trim();
            var pname = string.IsNullOrWhiteSpace(r.PartnerName) ? null : r.PartnerName.Trim();
            if (pid is null && pname is null)
                continue;

            var cacheKey = $"{pid ?? ""}|{pname ?? ""}";
            if (!seenPartnerKeys.Add(cacheKey))
                continue;

            var looksLikeJib = pid is not null && pid.Length is >= 12 and <= 13 && pid.All(char.IsDigit);
            var acc = r.AccountCode.Trim();
            batchItems.Add(new ResolvePartnerBatchItem(
                Key: cacheKey,
                TaxIdJib: looksLikeJib ? pid : null,
                ExternalErpCode: looksLikeJib ? null : pid,
                Name: pname,
                CreateIfMissing: true,
                IsCustomer: acc.StartsWith("2", StringComparison.Ordinal),
                IsSupplier: acc.StartsWith("4", StringComparison.Ordinal)));
        }

        var resolvedPartners = batchItems.Count > 0
            ? await partnerResolver.ResolveBatchAsync(request.TenantId, batchItems, ct)
            : new Dictionary<string, BizTools.Core.Contracts.Partners.PartnerSummaryDto>(StringComparer.OrdinalIgnoreCase);

        // 2. Priprema entiteta, naziva konta i determinističkog kumulativnog RunningBalance u jednom O(N) prolazu
        var importedAccountNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var distinctAccountSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var distinctPartnerNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var matchedCorePartnerIds = new HashSet<Guid>();
        var anyNonZeroRunningBalance = false;
        decimal totalDebit = 0m, totalCredit = 0m;

        var now = DateTimeOffset.UtcNow;
        var entities = new List<LedgerEntry>(totalRows);

        foreach (var r in request.Rows)
        {
            var code = r.AccountCode.Trim();
            if (code.Length > 32) code = code[..32];
            distinctAccountSet.Add(code);

            if (!string.IsNullOrWhiteSpace(r.AccountName))
            {
                var candidate = r.AccountName.Trim();
                if (!importedAccountNames.ContainsKey(code) &&
                    !candidate.Equals(code, StringComparison.OrdinalIgnoreCase) &&
                    !candidate.Equals($"Konto {code}", StringComparison.OrdinalIgnoreCase))
                {
                    importedAccountNames[code] = candidate;
                }
            }

            var pid = string.IsNullOrWhiteSpace(r.PartnerId) ? null : r.PartnerId.Trim();
            var pname = string.IsNullOrWhiteSpace(r.PartnerName) ? null : r.PartnerName.Trim();
            if (pname is not null) distinctPartnerNames.Add(pname);

            Guid? corePartnerId = null;
            if ((pid is not null || pname is not null) &&
                resolvedPartners.TryGetValue($"{pid ?? ""}|{pname ?? ""}", out var rp))
            {
                corePartnerId = rp.Id;
                matchedCorePartnerIds.Add(rp.Id);
            }

            var debit = Math.Round(r.Debit, 2);
            var credit = Math.Round(r.Credit, 2);
            var runningBal = Math.Round(r.RunningBalance, 2);
            if (runningBal != 0m) anyNonZeroRunningBalance = true;

            totalDebit += debit;
            totalCredit += credit;

            var docNum = r.DocumentNumber?.Trim() ?? string.Empty;
            if (docNum.Length > 80) docNum = docNum[..80];
            var desc = r.Description?.Trim() ?? string.Empty;
            if (desc.Length > 500) desc = desc[..500];

            entities.Add(new LedgerEntry
            {
                TenantId = request.TenantId,
                FiscalPeriodId = request.FiscalPeriodId,
                AccountCode = code,
                PostingDate = r.PostingDate,
                DocumentDate = r.DocumentDate,
                DueDate = r.DueDate,
                DocumentNumber = docNum,
                PartnerId = pid is not null && pid.Length > 64 ? pid[..64] : pid,
                CorePartnerId = corePartnerId,
                PartnerName = pname is not null && pname.Length > 200 ? pname[..200] : pname,
                Description = desc,
                Debit = debit,
                Credit = credit,
                RunningBalance = runningBal,
                CostCenter = string.IsNullOrWhiteSpace(r.CostCenter) ? null : TruncateMax(r.CostCenter, 64),
                ProfitCenter = string.IsNullOrWhiteSpace(r.ProfitCenter) ? null : TruncateMax(r.ProfitCenter, 64),
                ProjectCode = string.IsNullOrWhiteSpace(r.ProjectCode) ? null : TruncateMax(r.ProjectCode, 64),
                ImportedAt = now
            });
        }

        // Ako fajl nije imao kolonu Saldo, deterministički izračunaj kumulativni RunningBalance po kontu hronološki (početno stanje prvo)
        if (!anyNonZeroRunningBalance)
        {
            ComputeCumulativeRunningBalances(entities);
        }

        // 3. Registracija konta sa prepoznatim nazivima u Kontnom planu firme (1 batch)
        if (onProgress is not null)
            await onProgress("Ažuriranje Kontnog plana…", 35, 0, totalRows);

        var distinctAccounts = distinctAccountSet
            .Select(c => new RegisterImportedAccountItem(
                c,
                importedAccountNames.TryGetValue(c, out var accName) ? accName : $"Konto {c}"))
            .ToList();
        if (distinctAccounts.Count > 0)
        {
            await chartOfAccounts.EnsureAccountsExistAsync(request.TenantId, distinctAccounts, ct);
        }

        // 4. Atomska transakcija: ExecuteDelete starih stavki + PostgreSQL UNNEST bulk insert + 1-pass generisanje Bruto bilansa
        if (onProgress is not null)
            await onProgress($"Masovni upis {totalRows:N0} stavki u bazu…", 40, 0, totalRows);

        var accountCodesList = distinctAccountSet.ToList();

        var generatedPeriods = await bulkStore.ExecuteInTransactionAsync(async innerCt =>
        {
            await bulkStore.ReplaceAndBulkInsertAsync(
                request.TenantId,
                request.FiscalPeriodId,
                request.ReplaceExisting,
                accountCodesList,
                entities,
                onBatchInserted: inserted =>
                {
                    if (onProgress is null) return;
                    var pct = 40 + (int)Math.Round(35.0 * inserted / Math.Max(1, totalRows));
                    onProgress($"Upisano {inserted:N0} / {totalRows:N0} stavki…", Math.Min(75, pct), inserted, totalRows)
                        .GetAwaiter().GetResult();
                },
                ct: innerCt);

            if (!request.IncludesOpeningBalance)
                return new List<string>();

            if (onProgress is not null)
                await onProgress("Generisanje mjesečnih i godišnjeg bruto bilansa…", 80, totalRows, totalRows);

            return await GenerateTrialBalancesFromLedgerEntriesAsync(
                request.TenantId, request.FileName, entities, importedAccountNames, innerCt);
        }, ct);

        if (onProgress is not null)
            await onProgress("Završna obrada i revizijski zapis…", 95, totalRows, totalRows);

        var matchedCorePartners = matchedCorePartnerIds.Count;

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
            Math.Round(totalDebit, 2),
            Math.Round(totalCredit, 2),
            distinctAccountSet.Count,
            distinctPartnerNames.Count,
            generatedPeriods.Count,
            generatedPeriods,
            matchedCorePartners);
    }

    private static void ComputeCumulativeRunningBalances(List<LedgerEntry> entries)
    {
        // Indeksirano sortiranje po kontu, datumu i početnom stanju bez alokacije novih LedgerEntry kopija
        var indices = new int[entries.Count];
        for (var i = 0; i < indices.Length; i++) indices[i] = i;

        Array.Sort(indices, (a, b) =>
        {
            var ea = entries[a];
            var eb = entries[b];
            var cmp = StringComparer.OrdinalIgnoreCase.Compare(ea.AccountCode, eb.AccountCode);
            if (cmp != 0) return cmp;
            cmp = ea.PostingDate.CompareTo(eb.PostingDate);
            if (cmp != 0) return cmp;
            var oa = IsOpeningEntry(ea) ? 0 : 1;
            var ob = IsOpeningEntry(eb) ? 0 : 1;
            if (oa != ob) return oa.CompareTo(ob);
            return a.CompareTo(b);
        });

        string? currentAcc = null;
        decimal running = 0m;
        for (var i = 0; i < indices.Length; i++)
        {
            var e = entries[indices[i]];
            if (!string.Equals(currentAcc, e.AccountCode, StringComparison.OrdinalIgnoreCase))
            {
                currentAcc = e.AccountCode;
                running = 0m;
            }
            running = Math.Round(running + e.Debit - e.Credit, 2);
            e.RunningBalance = running;
        }
    }

    private static string TruncateMax(string s, int maxLen)
    {
        var t = s.Trim();
        return t.Length > maxLen ? t[..maxLen] : t;
    }

    private static bool IsOpeningEntry(LedgerEntry e)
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

    private sealed class AccountBucket
    {
        public decimal OpenD;
        public decimal OpenC;
        public decimal PerD;
        public decimal PerC;
    }

    /// <summary>
    /// Jednoprolazni O(N) generator kumulativnih mjesečnih (1..12) i godišnjeg (0) bruto bilansa za milionske glavne knjige.
    /// </summary>
    private async Task<List<string>> GenerateTrialBalancesFromLedgerEntriesAsync(
        Guid tenantId,
        string sourceFileName,
        IReadOnlyList<LedgerEntry> entries,
        IReadOnlyDictionary<string, string> importedAccountNames,
        CancellationToken ct)
    {
        var generated = new List<string>();

        // Učitaj poznate nazive konta: prvo Kontni plan firme, zatim postojeći bruto bilansi, a prioritet imaju nazivi iz novog fajla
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

        // 1 prolaz O(N): grupiši po (Godina -> Mjesec -> Konto)
        var byYearMonth = new SortedDictionary<int, Dictionary<int, Dictionary<string, AccountBucket>>>();
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var year = e.PostingDate.Year;
            var month = e.PostingDate.Month;

            if (!byYearMonth.TryGetValue(year, out var monthsMap))
            {
                monthsMap = new Dictionary<int, Dictionary<string, AccountBucket>>();
                byYearMonth[year] = monthsMap;
            }
            if (!monthsMap.TryGetValue(month, out var accMap))
            {
                accMap = new Dictionary<string, AccountBucket>(StringComparer.OrdinalIgnoreCase);
                monthsMap[month] = accMap;
            }
            if (!accMap.TryGetValue(e.AccountCode, out var bucket))
            {
                bucket = new AccountBucket();
                accMap[e.AccountCode] = bucket;
            }

            if (IsOpeningEntry(e))
            {
                bucket.OpenD += e.Debit;
                bucket.OpenC += e.Credit;
            }
            else
            {
                bucket.PerD += e.Debit;
                bucket.PerC += e.Credit;
            }
        }

        foreach (var (year, monthsMap) in byYearMonth)
        {
            var monthsPresent = monthsMap.Keys.OrderBy(m => m).ToList();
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

            // Kumulativno sabiranje kroz mjesece u O(Konta * 12) bez ponovnog čitanja entries liste!
            var cumulative = new Dictionary<string, AccountBucket>(StringComparer.OrdinalIgnoreCase);

            foreach (var m in monthsPresent)
            {
                foreach (var (code, delta) in monthsMap[m])
                {
                    if (!cumulative.TryGetValue(code, out var acc))
                    {
                        acc = new AccountBucket();
                        cumulative[code] = acc;
                    }
                    acc.OpenD += delta.OpenD;
                    acc.OpenC += delta.OpenC;
                    acc.PerD += delta.PerD;
                    acc.PerC += delta.PerC;
                }

                var targetPeriod = periodEntities[m];
                if (targetPeriod.Status == FiscalPeriodStatus.Locked)
                    continue;

                var tbRows = BuildTrialBalanceRowsFromBuckets(cumulative, knownNames);
                if (tbRows.Count == 0) continue;

                await trialBalanceService.ImportRowsAsync(
                    new ImportTrialBalanceRowsRequest(
                        tenantId,
                        targetPeriod.Id,
                        $"GL_auto_{sourceFileName}",
                        TrialBalanceImportMode.Cumulative,
                        tbRows),
                    skipAccountRegistration: true,
                    suppressEvents: true,
                    ct: ct);

                generated.Add(targetPeriod.DisplayLabel);
            }

            // Godišnji period (Month == 0) koristi konačno kumulativno stanje godine i objavljuje 1 događaj
            var annualPeriod = periodEntities[0];
            if (annualPeriod.Status != FiscalPeriodStatus.Locked && cumulative.Count > 0)
            {
                var annualRows = BuildTrialBalanceRowsFromBuckets(cumulative, knownNames);
                if (annualRows.Count > 0)
                {
                    await trialBalanceService.ImportRowsAsync(
                        new ImportTrialBalanceRowsRequest(
                            tenantId,
                            annualPeriod.Id,
                            $"GL_auto_{sourceFileName}",
                            TrialBalanceImportMode.Cumulative,
                            annualRows),
                        skipAccountRegistration: true,
                        suppressEvents: false,
                        ct: ct);

                    generated.Add(annualPeriod.DisplayLabel);
                }
            }
        }

        return generated;
    }

    private static List<ParsedTrialBalanceRow> BuildTrialBalanceRowsFromBuckets(
        Dictionary<string, AccountBucket> buckets,
        IReadOnlyDictionary<string, string> knownNames)
    {
        var rows = new List<ParsedTrialBalanceRow>(buckets.Count);
        foreach (var (code, b) in buckets.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            var openD = Math.Round(b.OpenD, 2);
            var openC = Math.Round(b.OpenC, 2);
            var perD = Math.Round(b.PerD, 2);
            var perC = Math.Round(b.PerC, 2);

            var net = Math.Round((openD + perD) - (openC + perC), 2);
            var closeD = net > 0m ? net : 0m;
            var closeC = net < 0m ? -net : 0m;

            var name = knownNames.TryGetValue(code, out var kn) && !string.IsNullOrWhiteSpace(kn)
                ? kn
                : $"Konto {code}";

            rows.Add(new ParsedTrialBalanceRow(code, name, openD, openC, perD, perC, closeD, closeC));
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
