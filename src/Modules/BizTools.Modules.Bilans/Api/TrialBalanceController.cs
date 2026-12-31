using Microsoft.AspNetCore.Http;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Core.Contracts.Common;
using BizTools.Modules.Bilans.Domain;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;

using Microsoft.AspNetCore.Mvc;

namespace BizTools.Modules.Bilans.Api;

[ApiController]
[RequiresModule(BilansPermissions.ModuleKey)]
[Route("api/v1/bilans/trial-balance")]
public sealed class TrialBalanceController(TrialBalanceService trialBalance, IPlatformFileInbox fileInbox) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(BilansPermissions.ImportsAssignedRead, BilansPermissions.ImportsAllRead)]
    public async Task<ActionResult<ActiveTrialBalanceDto>> GetActive(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] string? accountPrefix = null,
        [FromQuery] bool includeZeroBalances = true,
        CancellationToken ct = default)
    {
        return Ok(await trialBalance.GetActiveAsync(tenantId, fiscalPeriodId, accountPrefix, includeZeroBalances, ct));
    }

    [HttpGet("imports")]
    [HasAnyPermission(BilansPermissions.ImportsAssignedRead, BilansPermissions.ImportsAllRead)]
    public async Task<ActionResult<IReadOnlyList<TrialBalanceImportSummaryDto>>> ListImports(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        CancellationToken ct = default)
    {
        return Ok(await trialBalance.ListImportsAsync(tenantId, fiscalPeriodId, ct));
    }

    [HttpPost("rows")]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    public async Task<ActionResult<TrialBalanceImportSummaryDto>> ImportRows(
        [FromBody] ImportTrialBalanceRowsRequest request,
        CancellationToken ct = default)
    {
        var summary = await trialBalance.ImportRowsAsync(request, ct);
        return Created(string.Empty, summary);
    }

    [HttpPost("upload")]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    [NoMcp("Učitavanje binarnih XLSX/CSV/XML fajlova vrši se kroz aplikaciju; strukturirani unos dostupan je kroz alat uvezi_bruto_bilans.")]
    [RequestSizeLimit(25 * 1024 * 1024)]
    public async Task<ActionResult<TrialBalanceImportSummaryDto>> UploadFile(
        [FromForm] Guid tenantId,
        [FromForm] Guid fiscalPeriodId,
        [FromForm] IFormFile file,
        [FromForm] Guid? templateId = null,
        [FromForm] TrialBalanceImportMode importMode = TrialBalanceImportMode.Cumulative,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            throw DomainException.Validation("EMPTY_UPLOAD", "Odaberite XLSX, CSV ili XML fajl bruto bilansa.");

        await using var stream = file.OpenReadStream();
        var summary = await trialBalance.ImportFromFileAsync(
            tenantId, fiscalPeriodId, stream, file.FileName, templateId, importMode, ct);
        return Created(string.Empty, summary);
    }

    public sealed record UploadTrialBalanceBase64Request(
        Guid TenantId,
        Guid FiscalPeriodId,
        string FileName,
        string FileContentBase64,
        Guid? TemplateId = null,
        TrialBalanceImportMode ImportMode = TrialBalanceImportMode.Cumulative);

    [HttpPost("upload-base64")]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    [NoMcp("Učitavanje binarnih XLSX/CSV/XML fajlova vrši se kroz aplikaciju; strukturirani unos dostupan je kroz alat uvezi_bruto_bilans.")]
    [RequestSizeLimit(35 * 1024 * 1024)]
    public async Task<ActionResult<TrialBalanceImportSummaryDto>> UploadFileBase64(
        [FromBody] UploadTrialBalanceBase64Request request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.FileContentBase64) || string.IsNullOrWhiteSpace(request.FileName))
            throw DomainException.Validation("EMPTY_UPLOAD", "Odaberite XLSX, CSV ili XML fajl bruto bilansa.");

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
        var summary = await trialBalance.ImportFromFileAsync(
            request.TenantId, request.FiscalPeriodId, stream, request.FileName, request.TemplateId, request.ImportMode, ct);
        return Created(string.Empty, summary);
    }

    public sealed record ImportUploadedTrialBalanceRequest(
        Guid TenantId,
        Guid FiscalPeriodId,
        Guid FileId,
        Guid? TemplateId = null,
        TrialBalanceImportMode ImportMode = TrialBalanceImportMode.Cumulative);

    [HttpPost("import-uploaded")]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    public async Task<ActionResult<TrialBalanceImportSummaryDto>> ImportFromUploadedFile(
        [FromBody] ImportUploadedTrialBalanceRequest request,
        CancellationToken ct = default)
    {
        var file = await fileInbox.OpenReadAsync(request.FileId, request.TenantId, ct);
        await using var stream = new MemoryStream(file.Content, writable: false);
        var summary = await trialBalance.ImportFromFileAsync(
            request.TenantId, request.FiscalPeriodId, stream, file.Info.FileName, request.TemplateId, request.ImportMode, ct);
        await fileInbox.MarkProcessedAsync(request.FileId, $"Uvezen bruto bilans ({summary.PeriodLabel}, ravnoteža: {(summary.IsBalanced ? "DA" : "NE")}).", ct);
        return Created(string.Empty, summary);
    }
}
