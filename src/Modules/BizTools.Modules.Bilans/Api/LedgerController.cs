using Microsoft.AspNetCore.Http;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;
using BizTools.Modules.Bilans.Domain;

using Microsoft.AspNetCore.Mvc;

namespace BizTools.Modules.Bilans.Api;

[ApiController]
[RequiresModule(BilansPermissions.ModuleKey)]
[Route("api/v1/bilans/ledger")]
public sealed class LedgerController(
    LedgerService ledger,
    IPlatformFileInbox fileInbox,
    BilansImportJobService importJobs) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(BilansPermissions.ImportsAssignedRead, BilansPermissions.ImportsAllRead)]
    public async Task<ActionResult<IReadOnlyList<LedgerEntryDto>>> Query(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid? fiscalPeriodId = null,
        [FromQuery] string? accountCode = null,
        [FromQuery] DateOnly? dateFrom = null,
        [FromQuery] DateOnly? dateTo = null,
        [FromQuery] string? partner = null,
        [FromQuery] int limit = 500,
        CancellationToken ct = default)
    {
        var (items, totalCount) = await ledger.QueryEntriesWithTotalAsync(tenantId, fiscalPeriodId, accountCode, dateFrom, dateTo, partner, limit, ct);
        Response.Headers["X-Total-Count"] = totalCount.ToString();
        return Ok(items);
    }

    [HttpGet("aging")]
    [HasPermission(BilansPermissions.ReportsAssignedRead)]
    public async Task<ActionResult<AgingSummaryDto>> Aging(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] string side = "Receivables",
        [FromQuery] DateOnly? asOfDate = null,
        CancellationToken ct = default)
    {
        return Ok(await ledger.ComputeAgingAsync(tenantId, fiscalPeriodId, side, asOfDate, ct));
    }

    [HttpGet("top-partners")]
    [HasPermission(BilansPermissions.ReportsAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<TopPartnerDto>>> TopPartners(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] string side = "Customers",
        [FromQuery] int top = 10,
        CancellationToken ct = default)
    {
        return Ok(await ledger.GetTopPartnersAsync(tenantId, fiscalPeriodId, side, top, ct));
    }

    [HttpPost("rows")]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    public async Task<ActionResult<LedgerImportSummaryDto>> ImportRows(
        [FromBody] ImportLedgerRowsRequest request,
        CancellationToken ct = default)
    {
        var summary = await ledger.ImportRowsAsync(request, ct);
        return Created(string.Empty, summary);
    }

    [HttpPost("upload")]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    [NoMcp("Učitavanje binarnih XLSX/CSV fajlova kartica vrši se kroz aplikaciju; za strukturirani unos postoji alat uvezi_karticu_konta.")]
    [RequestSizeLimit(105 * 1024 * 1024)]
    public async Task<ActionResult<LedgerImportSummaryDto>> UploadFile(
        [FromForm] Guid tenantId,
        [FromForm] Guid fiscalPeriodId,
        [FromForm] IFormFile file,
        [FromForm] bool replaceExisting = true,
        [FromForm] bool includesOpeningBalance = false,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            throw DomainException.Validation("EMPTY_UPLOAD", "Odaberite XLSX ili CSV fajl kartice konta.");

        await using var stream = file.OpenReadStream();
        var summary = await ledger.ImportFromFileAsync(tenantId, fiscalPeriodId, stream, file.FileName, replaceExisting, includesOpeningBalance, ct);
        return Created(string.Empty, summary);
    }

    [HttpPost("upload-async")]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    [NoMcp("Binarni multipart upload iz web aplikacije; chat koristi kreiraj_link_za_ucitavanje_fajla, uvezi_ucitanu_karticu_konta i status_uvoza.")]
    [RequestSizeLimit(105 * 1024 * 1024)]
    public async Task<ActionResult<ImportJobStatusDto>> UploadFileAsync(
        [FromForm] Guid tenantId,
        [FromForm] Guid fiscalPeriodId,
        [FromForm] IFormFile file,
        [FromForm] bool replaceExisting = true,
        [FromForm] bool includesOpeningBalance = false,
        [FromForm] int waitSeconds = 2,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            throw DomainException.Validation("EMPTY_UPLOAD", "Odaberite XLSX ili CSV fajl kartice konta.");

        await using var stream = file.OpenReadStream();
        var saved = await fileInbox.SaveFileAsync(tenantId, null, file.FileName, file.ContentType, stream, ct);
        var job = await importJobs.EnqueueUploadedLedgerImportAsync(
            tenantId, fiscalPeriodId, saved.Id, replaceExisting, includesOpeningBalance, waitSeconds, ct);

        return job.Status is "Queued" or "Running"
            ? Accepted(job)
            : Ok(job);
    }

    public sealed record UploadLedgerBase64Request(
        Guid TenantId,
        Guid FiscalPeriodId,
        string FileName,
        string FileContentBase64,
        bool ReplaceExisting = true,
        bool IncludesOpeningBalance = false);

    [HttpPost("upload-base64")]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    [NoMcp("Učitavanje binarnih XLSX/CSV fajlova kartica vrši se kroz aplikaciju; za strukturirani unos postoji alat uvezi_karticu_konta.")]
    [RequestSizeLimit(40 * 1024 * 1024)]
    public async Task<ActionResult<LedgerImportSummaryDto>> UploadFileBase64(
        [FromBody] UploadLedgerBase64Request request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.FileContentBase64) || string.IsNullOrWhiteSpace(request.FileName))
            throw DomainException.Validation("EMPTY_UPLOAD", "Odaberite XLSX ili CSV fajl kartice konta.");

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(request.FileContentBase64);
        }
        catch (FormatException)
        {
            throw DomainException.Validation("INVALID_UPLOAD", "Sadržaj fajla nije ispravno kodiran.");
        }

        if (bytes.Length == 0)
            throw DomainException.Validation("EMPTY_UPLOAD", "Odabrani fajl je prazan.");

        await using var stream = new MemoryStream(bytes, writable: false);
        var summary = await ledger.ImportFromFileAsync(request.TenantId, request.FiscalPeriodId, stream, request.FileName, request.ReplaceExisting, request.IncludesOpeningBalance, ct);
        return Created(string.Empty, summary);
    }

    public sealed record ImportUploadedLedgerRequest(
        Guid TenantId,
        Guid FiscalPeriodId,
        Guid FileId,
        bool ReplaceExisting = true,
        bool IncludesOpeningBalance = false,
        int WaitSeconds = 12);

    [HttpPost("import-uploaded")]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    public async Task<ActionResult<ImportJobStatusDto>> ImportFromUploadedFile(
        [FromBody] ImportUploadedLedgerRequest request,
        CancellationToken ct = default)
    {
        var job = await importJobs.EnqueueUploadedLedgerImportAsync(
            request.TenantId,
            request.FiscalPeriodId,
            request.FileId,
            request.ReplaceExisting,
            request.IncludesOpeningBalance,
            request.WaitSeconds,
            ct);

        return job.Status is "Queued" or "Running"
            ? Accepted(job)
            : Ok(job);
    }
}
