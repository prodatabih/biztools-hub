using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;
using BizTools.Modules.Kamate.Application.Dtos;
using BizTools.Modules.Kamate.Application.Engine;
using BizTools.Modules.Kamate.Application.Services;
using BizTools.Modules.Kamate.Domain;
using BizTools.Modules.Kamate.Infrastructure.Exports;
using Microsoft.AspNetCore.Mvc;

namespace BizTools.Modules.Kamate.Api;

[ApiController]
[Route("api/v1/tenants/{tenantId:guid}/kamate/loans")]
[RequiresModule(KamatePermissions.ModuleKey)]
public sealed class LoanPlansController(
    LoanPlanService service,
    LoanPlanExporter exporter) : ControllerBase
{
    public sealed record CompareLoanPlansRequest(IReadOnlyList<Guid> PlanIds);

    [HttpGet]
    [HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead)]
    public async Task<ActionResult<IReadOnlyList<LoanPlanSummaryDto>>> List(Guid tenantId, CancellationToken ct = default) =>
        Ok(await service.ListPlansAsync(tenantId, ct));

    [HttpGet("{planId:guid}")]
    [HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead)]
    public async Task<ActionResult<LoanPlanDetailDto>> GetById(Guid tenantId, Guid planId, CancellationToken ct = default) =>
        Ok(await service.GetPlanAsync(tenantId, planId, ct));

    [HttpPost]
    [HasAnyPermission(KamatePermissions.LoansAssignedWrite, KamatePermissions.LoansAllWrite)]
    public async Task<ActionResult<LoanPlanDetailDto>> Create(
        Guid tenantId,
        [FromBody] SaveLoanPlanRequest request,
        CancellationToken ct = default)
    {
        var created = await service.CreatePlanAsync(tenantId, request, ct);
        return CreatedAtAction(nameof(GetById), new { tenantId, planId = created.Id }, created);
    }

    [HttpPut("{planId:guid}")]
    [HasAnyPermission(KamatePermissions.LoansAssignedWrite, KamatePermissions.LoansAllWrite)]
    public async Task<ActionResult<LoanPlanDetailDto>> Update(
        Guid tenantId,
        Guid planId,
        [FromBody] SaveLoanPlanRequest request,
        CancellationToken ct = default) =>
        Ok(await service.UpdatePlanAsync(tenantId, planId, request, ct));

    [HttpDelete("{planId:guid}")]
    [HasAnyPermission(KamatePermissions.LoansAssignedWrite, KamatePermissions.LoansAllWrite)]
    public async Task<IActionResult> Delete(Guid tenantId, Guid planId, CancellationToken ct = default)
    {
        await service.DeletePlanAsync(tenantId, planId, ct);
        return NoContent();
    }

    [HttpGet("{planId:guid}/calculate")]
    [HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead)]
    public async Task<ActionResult<LoanCalculationResult>> Calculate(Guid tenantId, Guid planId, CancellationToken ct = default) =>
        Ok(await service.CalculatePlanAsync(tenantId, planId, ct));

    [HttpPost("simulate")]
    [HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead)]
    public ActionResult<LoanCalculationResult> Simulate(Guid tenantId, [FromBody] SaveLoanPlanRequest request) =>
        Ok(service.Simulate(request));

    [HttpPost("reverse-solve")]
    [HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead)]
    public ActionResult<ReverseSolveResult> ReverseSolve(Guid tenantId, [FromBody] LoanReverseSolveRequest request) =>
        Ok(service.ReverseSolve(request));

    [HttpPost("compare")]
    [HasAnyPermission(KamatePermissions.LoansAssignedRead, KamatePermissions.LoansAllRead)]
    public async Task<ActionResult<LoanComparisonResultDto>> Compare(
        Guid tenantId,
        [FromBody] CompareLoanPlansRequest request,
        CancellationToken ct = default) =>
        Ok(await service.ComparePlansAsync(tenantId, request.PlanIds ?? [], ct));

    [HttpGet("{planId:guid}/export/pdf")]
    [HasAnyPermission(KamatePermissions.LoansAssignedExport, KamatePermissions.LoansAllRead)]
    [NoMcp("Binarni PDF izvoz otplatnog plana; strukturisani otplatni plan dostupan je kroz alat kredit_obracun.")]
    public async Task<IActionResult> ExportPdf(Guid tenantId, Guid planId, CancellationToken ct = default)
    {
        var result = await service.CalculatePlanAsync(tenantId, planId, ct);
        var bytes = exporter.ExportToPdf(result);
        return File(bytes, "application/pdf", $"otplatni_plan_{planId:N}.pdf");
    }

    [HttpGet("{planId:guid}/export/xlsx")]
    [HasAnyPermission(KamatePermissions.LoansAssignedExport, KamatePermissions.LoansAllRead)]
    [NoMcp("Binarni Excel izvoz otplatnog plana; strukturisani otplatni plan dostupan je kroz alat kredit_obracun.")]
    public async Task<IActionResult> ExportExcel(Guid tenantId, Guid planId, CancellationToken ct = default)
    {
        var result = await service.CalculatePlanAsync(tenantId, planId, ct);
        var bytes = exporter.ExportToExcel(result);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"otplatni_plan_{planId:N}.xlsx");
    }
}
