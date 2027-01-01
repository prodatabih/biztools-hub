using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Modules.Bilans.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BizTools.Modules.Bilans.Application.Services;

public sealed record ImportJobStatusDto(
    Guid JobId,
    Guid TenantId,
    Guid FiscalPeriodId,
    Guid FileId,
    string FileName,
    string JobType,
    string Status,
    string Stage,
    int ProgressPct,
    int TotalRows,
    int ProcessedRows,
    JsonElement? Summary,
    string? ErrorMessage,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt);

public sealed record LedgerImportJobOptions(
    bool ReplaceExisting,
    bool IncludesOpeningBalance);

public sealed record TrialBalanceImportJobOptions(
    Guid? TemplateId,
    TrialBalanceImportMode ImportMode);

public sealed record ImportJobWorkItem(
    Guid JobId,
    Guid UserId,
    string Email,
    string FullName,
    IReadOnlySet<string> Permissions,
    IReadOnlySet<Guid> AllowedTenantIds,
    string CorrelationId);

/// <summary>
/// In-process red čekanja za asinhrone poslove uvoza glavne knjige i bruto bilansa sa trenutnim signaliziranjem završetka (0ms polling delay).
/// </summary>
public sealed class BilansImportJobQueue
{
    private readonly Channel<ImportJobWorkItem> _channel = Channel.CreateUnbounded<ImportJobWorkItem>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    private readonly ConcurrentDictionary<Guid, TaskCompletionSource<bool>> _waiters = new();

    public ChannelReader<ImportJobWorkItem> Reader => _channel.Reader;

    public void Enqueue(ImportJobWorkItem item)
    {
        _waiters.TryAdd(item.JobId, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        _channel.Writer.TryWrite(item);
    }

    public async Task WaitForCompletionAsync(Guid jobId, TimeSpan maxWait, CancellationToken ct)
    {
        if (maxWait <= TimeSpan.Zero)
            return;

        if (!_waiters.TryGetValue(jobId, out var tcs))
            return;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(maxWait);

        try
        {
            await tcs.Task.WaitAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            // Istekao hibridni prozor čekanja — posao sigurno nastavlja u pozadini
        }
    }

    public void SignalCompleted(Guid jobId)
    {
        if (_waiters.TryRemove(jobId, out var tcs))
            tcs.TrySetResult(true);
    }
}

/// <summary>
/// Aplikacijski servis za pokretanje, idempotentno praćenje i provjeru statusa asinhronih poslova uvoza.
/// Podržava hibridni način: čeka do waitSeconds (podrazumijevano 12s) — brzi fajlovi odmah vrate Completed,
/// a višemilionski fajlovi vrate Running + jobId bez ikakvog HTTP/MCP DEADLINE_EXCEEDED timeout-a.
/// </summary>
public sealed class BilansImportJobService(
    IBilansDbContext db,
    IBilansTenantScope tenantScope,
    IPlatformFileInbox fileInbox,
    ICurrentUser currentUser,
    BilansImportJobQueue queue)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public async Task<ImportJobStatusDto> EnqueueUploadedLedgerImportAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Guid fileId,
        bool replaceExisting = true,
        bool includesOpeningBalance = false,
        int waitSeconds = 12,
        CancellationToken ct = default)
    {
        var fileInfo = await ValidateJobPreconditionsAsync(tenantId, fiscalPeriodId, fileId, ct);
        var optionsJson = JsonSerializer.Serialize(new LedgerImportJobOptions(replaceExisting, includesOpeningBalance), JsonOpts);

        return await EnqueueOrAttachAsync(tenantId, fiscalPeriodId, fileInfo, "Ledger", optionsJson, waitSeconds, ct);
    }

    public async Task<ImportJobStatusDto> EnqueueUploadedTrialBalanceImportAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Guid fileId,
        Guid? templateId = null,
        TrialBalanceImportMode importMode = TrialBalanceImportMode.Cumulative,
        int waitSeconds = 12,
        CancellationToken ct = default)
    {
        var fileInfo = await ValidateJobPreconditionsAsync(tenantId, fiscalPeriodId, fileId, ct);
        var optionsJson = JsonSerializer.Serialize(new TrialBalanceImportJobOptions(templateId, importMode), JsonOpts);

        return await EnqueueOrAttachAsync(tenantId, fiscalPeriodId, fileInfo, "TrialBalance", optionsJson, waitSeconds, ct);
    }

    public async Task<ImportJobStatusDto> GetJobAsync(Guid jobId, CancellationToken ct = default)
    {
        var job = await db.ImportJobs.AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == jobId, ct)
            ?? throw DomainException.NotFound("IMPORT_JOB_NOT_FOUND", "Posao uvoza nije pronađen.");

        if (!await tenantScope.CanAccessTenantAsync(job.TenantId, ct))
            throw DomainException.NotFound("IMPORT_JOB_NOT_FOUND", "Posao uvoza nije pronađen.");

        return MapDto(job);
    }

    public async Task<IReadOnlyList<ImportJobStatusDto>> ListJobsAsync(Guid tenantId, int limit = 20, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var take = Math.Clamp(limit, 1, 100);
        var jobs = await db.ImportJobs.AsNoTracking()
            .Where(j => j.TenantId == tenantId)
            .OrderByDescending(j => j.CreatedAt)
            .Take(take)
            .ToListAsync(ct);

        return jobs.Select(MapDto).ToList();
    }

    private async Task<ChatUploadedFileInfo> ValidateJobPreconditionsAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Guid fileId,
        CancellationToken ct)
    {
        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var period = await db.FiscalPeriods.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == fiscalPeriodId && p.TenantId == tenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        if (period.Status == FiscalPeriodStatus.Locked)
            throw DomainException.PreconditionFailed("PERIOD_LOCKED",
                $"Fiskalni period {period.DisplayLabel} je zaključan. Otključajte period prije novog uvoza.");

        // Provjeri postojanje i vlasništvo fajla prije stavljanja u red
        var file = await fileInbox.OpenReadAsync(fileId, tenantId, ct);
        return file.Info;
    }

    private async Task<ImportJobStatusDto> EnqueueOrAttachAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        ChatUploadedFileInfo fileInfo,
        string jobType,
        string optionsJson,
        int waitSeconds,
        CancellationToken ct)
    {
        var userId = currentUser.UserId
            ?? throw DomainException.Forbidden("AUTH_REQUIRED", "Prijava je obavezna.");

        // Idempotentnost: ako već postoji aktivan (Queued/Running) posao za isti fajl i period, poveži se na njega!
        var existingActive = await db.ImportJobs.AsNoTracking()
            .Where(j => j.TenantId == tenantId &&
                        j.FiscalPeriodId == fiscalPeriodId &&
                        j.FileId == fileInfo.Id &&
                        j.JobType == jobType &&
                        (j.Status == "Queued" || j.Status == "Running"))
            .OrderByDescending(j => j.CreatedAt)
            .FirstOrDefaultAsync(ct);

        Guid jobId;
        if (existingActive is not null)
        {
            jobId = existingActive.Id;
        }
        else
        {
            var job = new ImportJob
            {
                TenantId = tenantId,
                FiscalPeriodId = fiscalPeriodId,
                FileId = fileInfo.Id,
                FileName = fileInfo.FileName,
                JobType = jobType,
                Status = "Queued",
                Stage = "U redu za obradu…",
                ProgressPct = 0,
                OptionsJson = optionsJson,
                CreatedByUserId = userId,
                CreatedByEmail = currentUser.Email ?? string.Empty,
                CreatedAt = DateTimeOffset.UtcNow
            };

            db.ImportJobs.Add(job);
            await db.SaveChangesAsync(ct);
            jobId = job.Id;

            queue.Enqueue(new ImportJobWorkItem(
                JobId: jobId,
                UserId: userId,
                Email: currentUser.Email ?? string.Empty,
                FullName: currentUser.FullName ?? currentUser.Email ?? string.Empty,
                Permissions: new HashSet<string>(currentUser.Permissions, StringComparer.Ordinal),
                AllowedTenantIds: new HashSet<Guid>(currentUser.AllowedTenantIds),
                CorrelationId: currentUser.CorrelationId));
        }

        var clampedWait = Math.Clamp(waitSeconds, 0, 15);
        if (clampedWait > 0)
        {
            await queue.WaitForCompletionAsync(jobId, TimeSpan.FromSeconds(clampedWait), ct);
        }

        // Učitaj svjež status posla iz baze (nezavisno od change trackera)
        var latest = await db.ImportJobs.AsNoTracking()
            .FirstAsync(j => j.Id == jobId, ct);

        return MapDto(latest);
    }

    internal static ImportJobStatusDto MapDto(ImportJob j)
    {
        JsonElement? summary = null;
        if (!string.IsNullOrWhiteSpace(j.ResultJson))
        {
            try { summary = JsonSerializer.Deserialize<JsonElement>(j.ResultJson); }
            catch { }
        }

        return new ImportJobStatusDto(
            j.Id,
            j.TenantId,
            j.FiscalPeriodId,
            j.FileId,
            j.FileName,
            j.JobType,
            j.Status,
            j.Stage,
            j.ProgressPct,
            j.TotalRows,
            j.ProcessedRows,
            summary,
            j.ErrorMessage,
            j.CreatedAt,
            j.StartedAt,
            j.CompletedAt);
    }
}

/// <summary>
/// Pozadinski BackgroundService worker koji izvršava poslove uvoza potpuno nezavisno od životnog vijeka HTTP/MCP konekcije.
/// </summary>
public sealed class BilansImportJobWorker(
    BilansImportJobQueue queue,
    IServiceScopeFactory scopeFactory,
    IBackgroundExecutionContext backgroundContext,
    ILogger<BilansImportJobWorker> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var item in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await ProcessWorkItemAsync(item, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Neočekivana greška u BilansImportJobWorker za posao {JobId}.", item.JobId);
            }
            finally
            {
                queue.SignalCompleted(item.JobId);
            }
        }
    }

    private async Task ProcessWorkItemAsync(ImportJobWorkItem item, CancellationToken stoppingToken)
    {
        using var userScope = backgroundContext.BeginScope(
            item.UserId,
            item.Email,
            item.FullName,
            item.Permissions,
            item.AllowedTenantIds,
            item.CorrelationId);

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IBilansDbContext>();
        var fileInbox = scope.ServiceProvider.GetRequiredService<IPlatformFileInbox>();
        var ledgerService = scope.ServiceProvider.GetRequiredService<LedgerService>();
        var trialBalanceService = scope.ServiceProvider.GetRequiredService<TrialBalanceService>();

        var job = await db.ImportJobs.AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == item.JobId, stoppingToken);
        if (job is null || job.Status is "Completed" or "Failed")
            return;

        await UpdateJobProgressAsync(item.JobId, "Running", "Otvaranje učitanog fajla…", 2, 0, 0, stoppingToken);

        var lastProgressUpdate = DateTimeOffset.MinValue;
        var lastStage = string.Empty;

        async Task ReportProgressAsync(string stage, int pct, int processed, int total)
        {
            var now = DateTimeOffset.UtcNow;
            if (stage == lastStage && (now - lastProgressUpdate).TotalMilliseconds < 500)
                return;
            lastStage = stage;
            lastProgressUpdate = now;
            await UpdateJobProgressAsync(item.JobId, "Running", stage, pct, processed, total, stoppingToken);
        }

        try
        {
            var file = await fileInbox.OpenReadAsync(job.FileId, job.TenantId, stoppingToken);
            await using var stream = new MemoryStream(file.Content, writable: false);

            string resultJson;
            string processedSummary;
            int finalRows;

            if (string.Equals(job.JobType, "TrialBalance", StringComparison.OrdinalIgnoreCase))
            {
                var opts = JsonSerializer.Deserialize<TrialBalanceImportJobOptions>(job.OptionsJson, JsonOpts)
                    ?? new TrialBalanceImportJobOptions(null, TrialBalanceImportMode.Cumulative);

                await ReportProgressAsync("Parsiranje i uvoz bruto bilansa…", 30, 0, 0);
                var summary = await trialBalanceService.ImportFromFileAsync(
                    job.TenantId, job.FiscalPeriodId, stream, file.Info.FileName, opts.TemplateId, opts.ImportMode, stoppingToken);

                resultJson = JsonSerializer.Serialize(summary, JsonOpts);
                processedSummary = $"Uvezen bruto bilans ({summary.PeriodLabel}, ravnoteža: {(summary.IsBalanced ? "DA" : "NE")}).";
                finalRows = summary.LineCount;
            }
            else
            {
                var opts = JsonSerializer.Deserialize<LedgerImportJobOptions>(job.OptionsJson, JsonOpts)
                    ?? new LedgerImportJobOptions(true, false);

                var summary = await ledgerService.ImportFromFileAsync(
                    job.TenantId,
                    job.FiscalPeriodId,
                    stream,
                    file.Info.FileName,
                    opts.ReplaceExisting,
                    opts.IncludesOpeningBalance,
                    ReportProgressAsync,
                    stoppingToken);

                resultJson = JsonSerializer.Serialize(summary, JsonOpts);
                processedSummary = $"Uvezena kartica konta ({summary.ImportedCount:N0} stavki, {summary.DistinctAccounts} konta, {summary.MatchedCorePartnersCount} partnera).";
                finalRows = summary.ImportedCount;
            }

            // Garantovano ažuriranje processedAt na učitanom fajlu nezavisno od HTTP/MCP klijenta!
            await fileInbox.MarkProcessedAsync(job.FileId, processedSummary, stoppingToken);

            await CompleteJobAsync(item.JobId, "Completed", "Završeno", 100, finalRows, finalRows, resultJson, null, stoppingToken);
        }
        catch (DomainException dex)
        {
            logger.LogWarning("Posao uvoza {JobId} odbijen poslovnom validacijom: {Code} — {Message}", item.JobId, dex.Code, dex.Message);
            await CompleteJobAsync(item.JobId, "Failed", "Greška validacije", 100, 0, 0, null, dex.Message, stoppingToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Greška pri izvršavanju posla uvoza {JobId}.", item.JobId);
            var safeMsg = ex.Message.Length > 900 ? ex.Message[..900] : ex.Message;
            await CompleteJobAsync(item.JobId, "Failed", "Obrada nije uspjela", 100, 0, 0, null, safeMsg, stoppingToken);
        }
    }

    private async Task UpdateJobProgressAsync(
        Guid jobId,
        string status,
        string stage,
        int pct,
        int processedRows,
        int totalRows,
        CancellationToken ct)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<IBilansDbContext>();
            var now = DateTimeOffset.UtcNow;

            await db.ImportJobs
                .Where(j => j.Id == jobId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(j => j.Status, status)
                    .SetProperty(j => j.Stage, stage)
                    .SetProperty(j => j.ProgressPct, pct)
                    .SetProperty(j => j.ProcessedRows, processedRows)
                    .SetProperty(j => j.TotalRows, totalRows)
                    .SetProperty(j => j.StartedAt, j => j.StartedAt ?? now), ct);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Preskočeno ažuriranje napretka za posao {JobId}.", jobId);
        }
    }

    private async Task CompleteJobAsync(
        Guid jobId,
        string status,
        string stage,
        int pct,
        int processedRows,
        int totalRows,
        string? resultJson,
        string? errorMessage,
        CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IBilansDbContext>();
        var now = DateTimeOffset.UtcNow;

        await db.ImportJobs
            .Where(j => j.Id == jobId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(j => j.Status, status)
                .SetProperty(j => j.Stage, stage)
                .SetProperty(j => j.ProgressPct, pct)
                .SetProperty(j => j.ProcessedRows, processedRows)
                .SetProperty(j => j.TotalRows, totalRows)
                .SetProperty(j => j.ResultJson, resultJson)
                .SetProperty(j => j.ErrorMessage, errorMessage)
                .SetProperty(j => j.CompletedAt, now), ct);
    }
}
