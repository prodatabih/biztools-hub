using BizTools.Core.Contracts.Accounts;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Events;
using BizTools.Core.Contracts.Partners;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Modules.Bilans.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Modules.Bilans.Application.Services;

public sealed record FiscalPeriodDto(
    Guid Id,
    Guid TenantId,
    int Year,
    int Month,
    string Label,
    FiscalPeriodStatus Status,
    DateTimeOffset? LockedAt,
    DateTimeOffset CreatedAt);

public sealed record CreateFiscalPeriodRequest(Guid TenantId, int Year, int Month);
public sealed record CreateBulkFiscalPeriodsRequest(
    Guid TenantId,
    int StartYear,
    string Frequency, // "Annual" | "Monthly" | "Quarterly"
    int Count = 1,
    int StartPeriod = 1,
    bool IncludeAnnual = false);
public sealed record BulkCreatePeriodsResultDto(
    int CreatedCount,
    int SkippedExistingCount,
    IReadOnlyList<FiscalPeriodDto> CreatedPeriods);
public sealed record UnlockFiscalPeriodRequest(string Reason);
public sealed record DeleteFiscalPeriodResultDto(
    Guid Id,
    Guid TenantId,
    string Label,
    int DeletedTrialBalanceImports,
    int DeletedLedgerEntries,
    int DeletedSnapshots);
public sealed record BulkDeleteFiscalPeriodsRequest(
    Guid TenantId,
    IReadOnlyList<Guid> PeriodIds,
    bool Force = false,
    string? Reason = null);
public sealed record BulkDeleteFiscalPeriodsResultDto(
    int DeletedCount,
    int SkippedLockedCount,
    int SkippedBlockedCount,
    IReadOnlyList<DeleteFiscalPeriodResultDto> DeletedPeriods,
    IReadOnlyList<string> SkippedMessages);

/// <summary>
/// Upravljanje fiskalnim periodima klijenata (otvaranje, zaključavanje i otključavanje uz obavezno obrazloženje).
/// </summary>
public sealed class FiscalPeriodService(
    IBilansDbContext db,
    ICurrentUser currentUser,
    IBilansTenantScope tenantScope,
    IEventBus eventBus,
    IBilansAudit audit)
{
    public async Task<IReadOnlyList<FiscalPeriodDto>> ListAsync(Guid tenantId, int? year = null, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);

        var query = db.FiscalPeriods.AsNoTracking().Where(p => p.TenantId == tenantId);
        if (allowedYear.HasValue)
            query = query.Where(p => p.Year == allowedYear.Value);
        if (year.HasValue)
            query = query.Where(p => p.Year == year.Value);

        var items = await query
            .OrderByDescending(p => p.Year)
            .ThenByDescending(p => p.Month)
            .ToListAsync(ct);

        return items.Select(ToDto).ToList();
    }

    public async Task<FiscalPeriodDto> CreateAsync(CreateFiscalPeriodRequest request, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        if (request.Year is < 2000 or > 2100)
            throw DomainException.Validation("PERIOD_YEAR_INVALID", "Fiskalna godina mora biti između 2000 i 2100.");

        if (request.Month is < 0 or > 12)
            throw DomainException.Validation("PERIOD_MONTH_INVALID", "Mjesec mora biti 0 (godišnji period) ili između 1 i 12.");

        var exists = await db.FiscalPeriods.AnyAsync(
            p => p.TenantId == request.TenantId && p.Year == request.Year && p.Month == request.Month, ct);

        if (exists)
            throw DomainException.Conflict("PERIOD_EXISTS", "Odabrani fiskalni period već postoji za ovu firmu.");

        var period = new FiscalPeriod
        {
            TenantId = request.TenantId,
            Year = request.Year,
            Month = request.Month,
            Status = FiscalPeriodStatus.Open,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.FiscalPeriods.Add(period);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("FiscalPeriod", period.Id.ToString(), "Created", period.TenantId,
            changes: new { period.Year, period.Month }, ct: ct);

        return ToDto(period);
    }

    public async Task<BulkCreatePeriodsResultDto> CreateBulkAsync(CreateBulkFiscalPeriodsRequest request, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        if (request.StartYear is < 2000 or > 2100)
            throw DomainException.Validation("PERIOD_YEAR_INVALID", "Fiskalna godina mora biti između 2000 i 2100.");

        var freq = (request.Frequency ?? "Monthly").Trim().ToLowerInvariant();
        var targets = new List<(int Year, int Month)>();

        if (freq is "annual" or "godisnji" or "godišnji")
        {
            var count = Math.Clamp(request.Count, 1, 10);
            for (var i = 0; i < count; i++)
            {
                var y = request.StartYear + i;
                if (y <= 2100) targets.Add((y, 0));
            }
        }
        else if (freq is "quarterly" or "kvartalni")
        {
            var count = Math.Clamp(request.Count, 1, 12);
            var startQ = Math.Clamp(request.StartPeriod, 1, 4);
            var curYear = request.StartYear;
            var curQ = startQ;
            for (var i = 0; i < count; i++)
            {
                if (curYear <= 2100) targets.Add((curYear, curQ * 3));
                curQ++;
                if (curQ > 4) { curQ = 1; curYear++; }
            }
        }
        else // Monthly
        {
            var count = Math.Clamp(request.Count, 1, 24);
            var startM = Math.Clamp(request.StartPeriod, 1, 12);
            var curYear = request.StartYear;
            var curM = startM;
            for (var i = 0; i < count; i++)
            {
                if (curYear <= 2100) targets.Add((curYear, curM));
                curM++;
                if (curM > 12) { curM = 1; curYear++; }
            }
        }

        if (request.IncludeAnnual)
        {
            foreach (var y in targets.Select(t => t.Year).Distinct().ToList())
                targets.Add((y, 0));
        }

        var distinctTargets = targets.Distinct().OrderBy(t => t.Year).ThenBy(t => t.Month).ToList();
        var years = distinctTargets.Select(t => t.Year).Distinct().ToList();

        var existingKeys = (await db.FiscalPeriods.AsNoTracking()
            .Where(p => p.TenantId == request.TenantId && years.Contains(p.Year))
            .Select(p => new { p.Year, p.Month })
            .ToListAsync(ct))
            .Select(x => (x.Year, x.Month))
            .ToHashSet();

        var created = new List<FiscalPeriod>();
        var skipped = 0;
        var now = DateTimeOffset.UtcNow;

        foreach (var (y, m) in distinctTargets)
        {
            if (existingKeys.Contains((y, m)))
            {
                skipped++;
                continue;
            }

            var entity = new FiscalPeriod
            {
                TenantId = request.TenantId,
                Year = y,
                Month = m,
                Status = FiscalPeriodStatus.Open,
                CreatedAt = now
            };
            db.FiscalPeriods.Add(entity);
            created.Add(entity);
        }

        if (created.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            await audit.LogAsync("FiscalPeriod", request.TenantId.ToString(), "BulkCreated", request.TenantId,
                changes: new { frequency = freq, created = created.Count, skipped, labels = created.Select(p => p.DisplayLabel).ToList() }, ct: ct);
        }

        return new BulkCreatePeriodsResultDto(created.Count, skipped, created.Select(ToDto).ToList());
    }

    public async Task<FiscalPeriodDto> LockAsync(Guid periodId, CancellationToken ct = default)
    {
        var period = await db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == periodId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (!await tenantScope.CanAccessTenantAsync(period.TenantId, ct))
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (period.Status == FiscalPeriodStatus.Locked)
            return ToDto(period);

        period.Status = FiscalPeriodStatus.Locked;
        period.LockedByUserId = currentUser.UserId;
        period.LockedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("FiscalPeriod", period.Id.ToString(), "Locked", period.TenantId,
            changes: new { period.DisplayLabel }, ct: ct);

        await eventBus.PublishAsync(new FiscalPeriodLockedEvent(
            period.TenantId, period.Id, period.Year, period.Month, DateTimeOffset.UtcNow), ct);

        return ToDto(period);
    }

    public async Task<FiscalPeriodDto> UnlockAsync(Guid periodId, string reason, CancellationToken ct = default)
    {
        var cleanReason = reason?.Trim() ?? string.Empty;
        if (cleanReason.Length < 5)
            throw DomainException.Validation("UNLOCK_REASON_REQUIRED", "Za otključavanje perioda obavezno je obrazloženje od najmanje 5 znakova.");

        var period = await db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == periodId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (!await tenantScope.CanAccessTenantAsync(period.TenantId, ct))
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (period.Status == FiscalPeriodStatus.Open)
            return ToDto(period);

        period.Status = FiscalPeriodStatus.Open;
        period.LockedByUserId = null;
        period.LockedAt = null;

        await db.SaveChangesAsync(ct);

        await audit.LogAsync("FiscalPeriod", period.Id.ToString(), "Unlocked", period.TenantId,
            reason: cleanReason,
            changes: new { period.DisplayLabel }, ct: ct);

        return ToDto(period);
    }

    public async Task<DeleteFiscalPeriodResultDto> DeleteAsync(
        Guid periodId,
        bool force = false,
        string? reason = null,
        CancellationToken ct = default)
    {
        var period = await db.FiscalPeriods.FirstOrDefaultAsync(p => p.Id == periodId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (!await tenantScope.CanAccessTenantAsync(period.TenantId, ct))
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (period.Status == FiscalPeriodStatus.Locked)
            throw DomainException.PreconditionFailed("PERIOD_LOCKED",
                $"Fiskalni period „{period.DisplayLabel}“ je zaključan i ne može se obrisati. Prvo ga otključajte.");

        var hasActiveJob = await db.ImportJobs.AsNoTracking()
            .AnyAsync(j => j.TenantId == period.TenantId &&
                           j.FiscalPeriodId == period.Id &&
                           (j.Status == "Queued" || j.Status == "Running"), ct);
        if (hasActiveJob)
            throw DomainException.Conflict("PERIOD_IMPORT_IN_PROGRESS",
                $"Za period „{period.DisplayLabel}“ je trenutno u toku obrada uvoza. Sačekajte završetak obrade.");

        var hasFinalizedSnapshots = await db.ReportSnapshots.AsNoTracking()
            .AnyAsync(s => s.TenantId == period.TenantId &&
                           s.FiscalPeriodId == period.Id &&
                           s.Status == ReportSnapshotStatus.Finalized, ct);
        if (hasFinalizedSnapshots)
            throw DomainException.PreconditionFailed("PERIOD_HAS_FINALIZED_REPORTS",
                $"Period „{period.DisplayLabel}“ sadrži finalizovane zakonske izvještaje i ne može se obrisati.");

        var tbCount = await db.TrialBalanceImports.AsNoTracking()
            .CountAsync(i => i.TenantId == period.TenantId && i.FiscalPeriodId == period.Id, ct);
        var ledgerCount = await db.LedgerEntries.AsNoTracking()
            .CountAsync(e => e.TenantId == period.TenantId && e.FiscalPeriodId == period.Id, ct);
        var snapshotCount = await db.ReportSnapshots.AsNoTracking()
            .CountAsync(s => s.TenantId == period.TenantId && s.FiscalPeriodId == period.Id, ct);
        var notesCount = await db.FinancialNotes.AsNoTracking()
            .CountAsync(n => n.TenantId == period.TenantId && n.FiscalPeriodId == period.Id, ct);

        var hasData = tbCount > 0 || ledgerCount > 0 || snapshotCount > 0 || notesCount > 0;
        var cleanReason = reason?.Trim();

        if (hasData)
        {
            var parts = new List<string>();
            if (ledgerCount > 0) parts.Add($"{ledgerCount:N0} knjiženja");
            if (tbCount > 0) parts.Add($"{tbCount} uvoza bruto bilansa");
            if (snapshotCount > 0) parts.Add($"{snapshotCount} nacrta izvještaja");
            if (notesCount > 0) parts.Add($"{notesCount} nacrta bilješki");
            var dataSummary = string.Join(", ", parts);

            if (!force)
            {
                throw DomainException.Conflict("PERIOD_HAS_DATA",
                    $"Period „{period.DisplayLabel}“ sadrži podatke ({dataSummary}). Da biste ga ipak obrisali zajedno sa svim podacima, potvrdite brisanje uz obrazloženje.");
            }

            if (string.IsNullOrWhiteSpace(cleanReason) || cleanReason.Length < 5)
            {
                throw DomainException.Validation("DELETE_REASON_REQUIRED",
                    "Za brisanje perioda koji sadrži podatke obavezno je obrazloženje (najmanje 5 znakova).");
            }
        }

        // Očisti pomoćne reference (ImportJobs nema FK kaskadu; uporedni period na drugim snimcima postavi na null)
        await db.ImportJobs
            .Where(j => j.TenantId == period.TenantId && j.FiscalPeriodId == period.Id)
            .ExecuteDeleteAsync(ct);

        await db.ReportSnapshots
            .Where(s => s.TenantId == period.TenantId && s.CompareFiscalPeriodId == period.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.CompareFiscalPeriodId, (Guid?)null), ct);

        if (ledgerCount > 0)
        {
            await db.LedgerEntries
                .Where(e => e.TenantId == period.TenantId && e.FiscalPeriodId == period.Id)
                .ExecuteDeleteAsync(ct);
        }

        var label = period.DisplayLabel;
        var tenantId = period.TenantId;
        db.FiscalPeriods.Remove(period);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("FiscalPeriod", periodId.ToString(), "Deleted", tenantId,
            reason: string.IsNullOrWhiteSpace(cleanReason) ? null : cleanReason,
            changes: new { label, force, tbCount, ledgerCount, snapshotCount, notesCount }, ct: ct);

        return new DeleteFiscalPeriodResultDto(periodId, tenantId, label, tbCount, ledgerCount, snapshotCount);
    }

    public async Task<BulkDeleteFiscalPeriodsResultDto> DeleteBulkAsync(
        BulkDeleteFiscalPeriodsRequest request,
        CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(request.TenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var distinctIds = request.PeriodIds?
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList() ?? [];

        if (distinctIds.Count == 0)
            throw DomainException.Validation("PERIOD_IDS_REQUIRED", "Odaberite najmanje jedan fiskalni period za brisanje.");

        if (distinctIds.Count > 60)
            throw DomainException.Validation("PERIOD_BULK_LIMIT", "Istovremeno je moguće obrisati najviše 60 fiskalnih perioda.");

        var periods = await db.FiscalPeriods
            .Where(p => p.TenantId == request.TenantId && distinctIds.Contains(p.Id))
            .OrderByDescending(p => p.Year)
            .ThenByDescending(p => p.Month)
            .ToListAsync(ct);

        if (periods.Count == 0)
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Odabrani fiskalni periodi nisu pronađeni.");

        var foundIds = periods.Select(p => p.Id).ToList();

        var activeJobPeriodIds = (await db.ImportJobs.AsNoTracking()
            .Where(j => j.TenantId == request.TenantId &&
                        foundIds.Contains(j.FiscalPeriodId) &&
                        (j.Status == "Queued" || j.Status == "Running"))
            .Select(j => j.FiscalPeriodId)
            .Distinct()
            .ToListAsync(ct))
            .ToHashSet();

        var finalizedSnapshotPeriodIds = (await db.ReportSnapshots.AsNoTracking()
            .Where(s => s.TenantId == request.TenantId &&
                        foundIds.Contains(s.FiscalPeriodId) &&
                        s.Status == ReportSnapshotStatus.Finalized)
            .Select(s => s.FiscalPeriodId)
            .Distinct()
            .ToListAsync(ct))
            .ToHashSet();

        var deletable = new List<FiscalPeriod>();
        var skippedMessages = new List<string>();
        var skippedLocked = 0;
        var skippedBlocked = 0;

        foreach (var p in periods)
        {
            if (p.Status == FiscalPeriodStatus.Locked)
            {
                skippedLocked++;
                skippedMessages.Add($"Period „{p.DisplayLabel}“ je zaključan i preskočen je.");
                continue;
            }
            if (activeJobPeriodIds.Contains(p.Id))
            {
                skippedBlocked++;
                skippedMessages.Add($"Za period „{p.DisplayLabel}“ je u toku uvoz podataka i preskočen je.");
                continue;
            }
            if (finalizedSnapshotPeriodIds.Contains(p.Id))
            {
                skippedBlocked++;
                skippedMessages.Add($"Period „{p.DisplayLabel}“ sadrži finalizovane zakonske izvještaje i ne može se obrisati.");
                continue;
            }
            deletable.Add(p);
        }

        if (deletable.Count == 0)
        {
            throw DomainException.PreconditionFailed("PERIODS_CANNOT_BE_DELETED",
                string.Join(" ", skippedMessages));
        }

        var deletableIds = deletable.Select(p => p.Id).ToList();

        var tbCounts = await db.TrialBalanceImports.AsNoTracking()
            .Where(i => i.TenantId == request.TenantId && deletableIds.Contains(i.FiscalPeriodId))
            .GroupBy(i => i.FiscalPeriodId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var ledgerCounts = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.TenantId == request.TenantId && deletableIds.Contains(e.FiscalPeriodId))
            .GroupBy(e => e.FiscalPeriodId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var snapshotCounts = await db.ReportSnapshots.AsNoTracking()
            .Where(s => s.TenantId == request.TenantId && deletableIds.Contains(s.FiscalPeriodId))
            .GroupBy(s => s.FiscalPeriodId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var notesCounts = await db.FinancialNotes.AsNoTracking()
            .Where(n => n.TenantId == request.TenantId && deletableIds.Contains(n.FiscalPeriodId))
            .GroupBy(n => n.FiscalPeriodId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var totalTb = tbCounts.Values.Sum();
        var totalLedger = ledgerCounts.Values.Sum();
        var totalSnapshots = snapshotCounts.Values.Sum();
        var totalNotes = notesCounts.Values.Sum();
        var hasData = totalTb > 0 || totalLedger > 0 || totalSnapshots > 0 || totalNotes > 0;
        var cleanReason = request.Reason?.Trim();

        if (hasData)
        {
            var dataLabels = deletable
                .Where(p => tbCounts.GetValueOrDefault(p.Id) > 0 ||
                            ledgerCounts.GetValueOrDefault(p.Id) > 0 ||
                            snapshotCounts.GetValueOrDefault(p.Id) > 0 ||
                            notesCounts.GetValueOrDefault(p.Id) > 0)
                .Select(p => p.DisplayLabel)
                .ToList();

            var parts = new List<string>();
            if (totalLedger > 0) parts.Add($"{totalLedger:N0} knjiženja");
            if (totalTb > 0) parts.Add($"{totalTb} uvoza bruto bilansa");
            if (totalSnapshots > 0) parts.Add($"{totalSnapshots} nacrta izvještaja");
            if (totalNotes > 0) parts.Add($"{totalNotes} nacrta bilješki");
            var dataSummary = string.Join(", ", parts);

            if (!request.Force)
            {
                throw DomainException.Conflict("PERIODS_HAVE_DATA",
                    $"Odabrani periodi ({string.Join(", ", dataLabels)}) sadrže podatke ({dataSummary}). Da biste ih obrisali zajedno sa svim podacima, potvrdite brisanje uz obrazloženje.");
            }

            if (string.IsNullOrWhiteSpace(cleanReason) || cleanReason.Length < 5)
            {
                throw DomainException.Validation("DELETE_REASON_REQUIRED",
                    "Za brisanje perioda koji sadrže podatke obavezno je obrazloženje (najmanje 5 znakova).");
            }
        }

        // Set-based čišćenje pomoćnih tabela (skalabilno za milione knjiženja)
        await db.ImportJobs
            .Where(j => j.TenantId == request.TenantId && deletableIds.Contains(j.FiscalPeriodId))
            .ExecuteDeleteAsync(ct);

        await db.ReportSnapshots
            .Where(s => s.TenantId == request.TenantId &&
                        s.CompareFiscalPeriodId.HasValue &&
                        deletableIds.Contains(s.CompareFiscalPeriodId.Value))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.CompareFiscalPeriodId, (Guid?)null), ct);

        if (totalLedger > 0)
        {
            await db.LedgerEntries
                .Where(e => e.TenantId == request.TenantId && deletableIds.Contains(e.FiscalPeriodId))
                .ExecuteDeleteAsync(ct);
        }

        var deletedResults = deletable.Select(p => new DeleteFiscalPeriodResultDto(
            p.Id,
            p.TenantId,
            p.DisplayLabel,
            tbCounts.GetValueOrDefault(p.Id),
            ledgerCounts.GetValueOrDefault(p.Id),
            snapshotCounts.GetValueOrDefault(p.Id))).ToList();

        db.FiscalPeriods.RemoveRange(deletable);
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("FiscalPeriod", request.TenantId.ToString(), "BulkDeleted", request.TenantId,
            reason: string.IsNullOrWhiteSpace(cleanReason) ? null : cleanReason,
            changes: new
            {
                deletedCount = deletedResults.Count,
                skippedLocked,
                skippedBlocked,
                labels = deletedResults.Select(x => x.Label).ToList(),
                force = request.Force,
                totalTb,
                totalLedger,
                totalSnapshots,
                totalNotes
            }, ct: ct);

        return new BulkDeleteFiscalPeriodsResultDto(
            deletedResults.Count,
            skippedLocked,
            skippedBlocked,
            deletedResults,
            skippedMessages);
    }

    private static FiscalPeriodDto ToDto(FiscalPeriod p) => new(
        p.Id, p.TenantId, p.Year, p.Month, p.DisplayLabel, p.Status, p.LockedAt, p.CreatedAt);
}
