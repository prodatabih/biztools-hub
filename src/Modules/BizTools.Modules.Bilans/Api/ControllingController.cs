using BizTools.Core.Contracts.Mcp;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Modules.Bilans.Application.Engine;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Core.Contracts.Common;
using BizTools.Modules.Bilans.Domain;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;

using Microsoft.AspNetCore.Mvc;

namespace BizTools.Modules.Bilans.Api;

[ApiController]
[RequiresModule(BilansPermissions.ModuleKey)]
[Route("api/v1/bilans/controlling")]
public sealed class ControllingController(
    ControllingService controlling,
    IBoardPackExporter boardPackExporter) : ControllerBase
{
    [HttpGet("management-pnl")]
    [HasPermission(BilansPermissions.ControllingAssignedRead)]
    public async Task<ActionResult<ManagementPnlResultDto>> GetManagementPnl(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] string mode = "Period",
        [FromQuery] int? month = null,
        [FromQuery] string? profitCenter = null,
        [FromQuery] string? costCenter = null,
        [FromQuery] string? projectCode = null,
        CancellationToken ct = default) =>
        Ok(await controlling.GetManagementPnlAsync(tenantId, fiscalPeriodId, mode, month, profitCenter, costCenter, projectCode, ct));

    [HttpGet("cost-waterfall")]
    [HasPermission(BilansPermissions.ControllingAssignedRead)]
    public async Task<ActionResult<CostWaterfallResultDto>> GetCostWaterfall(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] string mode = "Period",
        [FromQuery] int? month = null,
        CancellationToken ct = default) =>
        Ok(await controlling.GetCostWaterfallAsync(tenantId, fiscalPeriodId, mode, month, ct));

    [HttpGet("monthly-trend")]
    [HasPermission(BilansPermissions.ControllingAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<MonthlyPnlPointDto>>> GetMonthlyTrend(
        [FromQuery] Guid tenantId,
        [FromQuery] int fiscalYear,
        CancellationToken ct = default) =>
        Ok(await controlling.GetMonthlyTrendAsync(tenantId, fiscalYear, ct));

    [HttpGet("drilldown")]
    [HasPermission(BilansPermissions.ControllingAssignedRead)]
    public async Task<ActionResult<DrillDownResultDto>> DrillDown(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] string? pnlCategory = null,
        [FromQuery] string? aopCode = null,
        [FromQuery] string? accountPrefixes = null,
        [FromQuery] int? month = null,
        [FromQuery] string? profitCenter = null,
        [FromQuery] string? costCenter = null,
        [FromQuery] string? projectCode = null,
        [FromQuery] int limit = 500,
        CancellationToken ct = default) =>
        Ok(await controlling.DrillDownAsync(tenantId, fiscalPeriodId, pnlCategory, aopCode, accountPrefixes, month, profitCenter, costCenter, projectCode, limit, ct));

    [HttpGet("pnl-rules")]
    [HasPermission(BilansPermissions.ControllingAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<PnlRuleDefinition>>> GetPnlRules(
        [FromQuery] Guid tenantId,
        CancellationToken ct = default) =>
        Ok(await controlling.GetPnlRulesAsync(tenantId, ct));

    [HttpPut("pnl-rules")]
    [HasPermission(BilansPermissions.ControllingAssignedWrite)]
    public async Task<ActionResult<IReadOnlyList<PnlRuleDefinition>>> SavePnlRules(
        [FromBody] SavePnlRulesRequest request,
        CancellationToken ct = default) =>
        Ok(await controlling.SavePnlRulesAsync(request, ct));

    [HttpGet("anomalies")]
    [HasPermission(BilansPermissions.ControllingAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<EnhancedAnomalyDto>>> GetRollingAnomalies(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] decimal thresholdPct = 20m,
        CancellationToken ct = default) =>
        Ok(await controlling.GetRollingAnomaliesAsync(tenantId, fiscalPeriodId, thresholdPct, ct));

    [HttpPost("anomalies/review")]
    [HasPermission(BilansPermissions.ControllingAssignedWrite)]
    public async Task<ActionResult<AnomalyReview>> ReviewAnomaly(
        [FromBody] ReviewAnomalyRequest request,
        CancellationToken ct = default) =>
        Ok(await controlling.ReviewAnomalyAsync(request, ct));

    [HttpGet("executive-kpis")]
    [HasPermission(BilansPermissions.ControllingAssignedRead)]
    public async Task<ActionResult<ExecutiveKpiDashboardDto>> GetExecutiveKpis(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default) =>
        Ok(await controlling.GetExecutiveKpisAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, ct));

    [HttpGet("kpi-thresholds")]
    [HasPermission(BilansPermissions.ControllingAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<KpiThresholdDto>>> GetKpiThresholds(
        [FromQuery] Guid tenantId,
        CancellationToken ct = default) =>
        Ok(await controlling.GetKpiThresholdsAsync(tenantId, ct));

    [HttpPut("kpi-thresholds")]
    [HasPermission(BilansPermissions.ControllingAssignedWrite)]
    public async Task<ActionResult<IReadOnlyList<KpiThresholdDto>>> SaveKpiThresholds(
        [FromBody] SaveKpiThresholdsRequest request,
        CancellationToken ct = default) =>
        Ok(await controlling.SaveKpiThresholdsAsync(request, ct));

    [HttpGet("working-capital")]
    [HasPermission(BilansPermissions.ControllingAssignedRead)]
    public async Task<ActionResult<WorkingCapitalDto>> GetWorkingCapital(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        CancellationToken ct = default) =>
        Ok(await controlling.GetWorkingCapitalAsync(tenantId, fiscalPeriodId, ct));

    [HttpGet("board-pack/pdf")]
    [HasPermission(BilansPermissions.ReportsAssignedExport)]
    [NoMcp("Preuzimanje binarnog Board Pack PDF fajla vrši se kroz aplikaciju; svi podaci dostupni su kroz alate executive_kpi_semafori, upravljacki_bilans_uspjeha i obrtni_kapital_ccc.")]
    public async Task<IActionResult> ExportBoardPackPdf(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        var pack = await controlling.BuildBoardPackDataAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, ct);
        var bytes = boardPackExporter.ExportBoardPackPdf(pack);
        return File(bytes, "application/pdf", $"BoardPack_{pack.ExecutiveKpis.PeriodLabel.Replace(" ", "_")}.pdf");
    }

    [HttpGet("board-pack/xlsx")]
    [HasPermission(BilansPermissions.ReportsAssignedExport)]
    [NoMcp("Preuzimanje binarnog Board Pack XLSX fajla vrši se kroz aplikaciju; svi podaci dostupni su kroz alate executive_kpi_semafori, upravljacki_bilans_uspjeha i obrtni_kapital_ccc.")]
    public async Task<IActionResult> ExportBoardPackXlsx(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] Guid? compareFiscalPeriodId = null,
        CancellationToken ct = default)
    {
        var pack = await controlling.BuildBoardPackDataAsync(tenantId, fiscalPeriodId, compareFiscalPeriodId, ct);
        var bytes = boardPackExporter.ExportBoardPackXlsx(pack);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"BoardPack_{pack.ExecutiveKpis.PeriodLabel.Replace(" ", "_")}.xlsx");
    }

    [HttpGet("dimensions")]
    [HasPermission(BilansPermissions.ControllingAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<ControllingDimensionDto>>> ListDimensions(
        [FromQuery] Guid tenantId,
        [FromQuery] DimensionType? dimensionType = null,
        CancellationToken ct = default) =>
        Ok(await controlling.ListDimensionsAsync(tenantId, dimensionType, ct));

    [HttpPost("dimensions")]
    [HasPermission(BilansPermissions.ControllingAssignedWrite)]
    public async Task<ActionResult<ControllingDimensionDto>> UpsertDimension(
        [FromBody] UpsertDimensionRequest request,
        CancellationToken ct = default) =>
        Ok(await controlling.UpsertDimensionAsync(request, ct));

    [HttpDelete("dimensions/{dimensionId:guid}")]
    [HasPermission(BilansPermissions.ControllingAssignedWrite)]
    public async Task<IActionResult> DeleteDimension(Guid dimensionId, CancellationToken ct = default)
    {
        await controlling.DeleteDimensionAsync(dimensionId, ct);
        return NoContent();
    }

    [HttpGet("allocation-rules")]
    [HasPermission(BilansPermissions.ControllingAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<OverheadAllocationRuleDto>>> ListAllocationRules(
        [FromQuery] Guid tenantId,
        CancellationToken ct = default) =>
        Ok(await controlling.ListAllocationRulesAsync(tenantId, ct));

    [HttpPost("allocation-rules")]
    [HasPermission(BilansPermissions.ControllingAssignedWrite)]
    public async Task<ActionResult<OverheadAllocationRuleDto>> UpsertAllocationRule(
        [FromBody] UpsertAllocationRuleRequest request,
        CancellationToken ct = default) =>
        Ok(await controlling.UpsertAllocationRuleAsync(request, ct));

    [HttpDelete("allocation-rules/{ruleId:guid}")]
    [HasPermission(BilansPermissions.ControllingAssignedWrite)]
    public async Task<IActionResult> DeleteAllocationRule(Guid ruleId, CancellationToken ct = default)
    {
        await controlling.DeleteAllocationRuleAsync(ruleId, ct);
        return NoContent();
    }

    [HttpGet("pnl-by-dimension")]
    [HasPermission(BilansPermissions.ControllingAssignedRead)]
    public async Task<ActionResult<DimensionPnlMatrixDto>> GetPnlByDimension(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        [FromQuery] DimensionType dimensionType = DimensionType.ProfitCenter,
        [FromQuery] bool applyOverheadAllocation = true,
        [FromQuery] int? month = null,
        CancellationToken ct = default) =>
        Ok(await controlling.GetPnlByDimensionAsync(tenantId, fiscalPeriodId, dimensionType, applyOverheadAllocation, month, ct));
}
