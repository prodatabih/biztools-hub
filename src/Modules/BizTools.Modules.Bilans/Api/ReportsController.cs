using BizTools.Core.Contracts.Mcp;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Core.Contracts.Common;
using BizTools.Modules.Bilans.Domain;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;

using Microsoft.AspNetCore.Mvc;

namespace BizTools.Modules.Bilans.Api;

[ApiController]
[RequiresModule(BilansPermissions.ModuleKey)]
[Route("api/v1/bilans/reports")]
public sealed class ReportsController(AccountingEngineService engine) : ControllerBase
{
    [HttpGet("statement")]
    [HasPermission(BilansPermissions.ReportsAssignedRead)]
    public async Task<ActionResult<FinancialStatementResult>> Compute(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] StatementType statementType,
        [FromQuery] Guid? compareFiscalPeriodId = null,
        [FromQuery] bool? reclassifyOverdraft = null,
        CancellationToken ct = default)
    {
        return Ok(await engine.ComputeStatementAsync(tenantId, fiscalPeriodId, statementType, compareFiscalPeriodId, reclassifyOverdraft, ct));
    }

    [HttpGet("snapshots")]
    [HasPermission(BilansPermissions.ReportsAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<ReportSnapshotDto>>> ListSnapshots(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid? fiscalPeriodId = null,
        CancellationToken ct = default)
    {
        return Ok(await engine.ListSnapshotsAsync(tenantId, fiscalPeriodId, ct));
    }

    [HttpPost("snapshots")]
    [HasPermission(BilansPermissions.ReportsAssignedGenerate)]
    public async Task<ActionResult<ReportSnapshotDto>> GenerateDraft(
        [FromBody] GenerateSnapshotRequest request,
        CancellationToken ct = default)
    {
        var snapshot = await engine.CreateDraftSnapshotAsync(request, ct);
        return Created(string.Empty, snapshot);
    }

    [HttpDelete("snapshots/{snapshotId:guid}")]
    [HasPermission(BilansPermissions.ReportsAssignedGenerate)]
    public async Task<ActionResult<DeleteReportSnapshotResultDto>> DeleteSnapshot(Guid snapshotId, CancellationToken ct = default)
    {
        return Ok(await engine.DeleteSnapshotAsync(snapshotId, ct));
    }

    [HttpPost("snapshots/{snapshotId:guid}/finalize")]
    [HasPermission(BilansPermissions.ReportsAssignedApprove)]
    public async Task<ActionResult<ReportSnapshotDto>> Finalize(Guid snapshotId, CancellationToken ct = default)
    {
        return Ok(await engine.FinalizeSnapshotAsync(snapshotId, ct));
    }

    [HttpGet("snapshots/{snapshotId:guid}/export/xlsx")]
    [HasPermission(BilansPermissions.ReportsAssignedExport)]
    [NoMcp("Preuzimanje binarnog XLSX fajla vrši se kroz aplikaciju; svi izračunati iznosi dostupni su kroz alat finansijski_izvjestaj.")]
    public async Task<IActionResult> ExportXlsx(Guid snapshotId, CancellationToken ct = default)
    {
        var (bytes, fileName, contentType) = await engine.ExportSnapshotAsync(snapshotId, "xlsx", ct);
        return File(bytes, contentType, fileName);
    }

    [HttpGet("snapshots/{snapshotId:guid}/export/pdf")]
    [HasPermission(BilansPermissions.ReportsAssignedExport)]
    [NoMcp("Preuzimanje binarnog PDF fajla vrši se kroz aplikaciju; svi izračunati iznosi dostupni su kroz alat finansijski_izvjestaj.")]
    public async Task<IActionResult> ExportPdf(Guid snapshotId, CancellationToken ct = default)
    {
        var (bytes, fileName, contentType) = await engine.ExportSnapshotAsync(snapshotId, "pdf", ct);
        return File(bytes, contentType, fileName);
    }

    [HttpGet("snapshots/{snapshotId:guid}/export/xml")]
    [HasPermission(BilansPermissions.ReportsAssignedExport)]
    [NoMcp("Preuzimanje strukturiranog FIA/APIF XML fajla vrši se kroz aplikaciju; podaci su dostupni kroz alat finansijski_izvjestaj.")]
    public async Task<IActionResult> ExportXml(Guid snapshotId, CancellationToken ct = default)
    {
        var (bytes, fileName, contentType) = await engine.ExportSnapshotAsync(snapshotId, "xml", ct);
        return File(bytes, contentType, fileName);
    }

    [HttpGet("snapshots/{snapshotId:guid}/export/json")]
    [HasPermission(BilansPermissions.ReportsAssignedExport)]
    [NoMcp("Preuzimanje strukturiranog FIA/APIF JSON fajla vrši se kroz aplikaciju; podaci su dostupni kroz alat finansijski_izvjestaj.")]
    public async Task<IActionResult> ExportJson(Guid snapshotId, CancellationToken ct = default)
    {
        var (bytes, fileName, contentType) = await engine.ExportSnapshotAsync(snapshotId, "json", ct);
        return File(bytes, contentType, fileName);
    }
}
