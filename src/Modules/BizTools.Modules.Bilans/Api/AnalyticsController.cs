using BizTools.Modules.Bilans.Application.Engine;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;
using BizTools.Modules.Bilans.Domain;

using Microsoft.AspNetCore.Mvc;

namespace BizTools.Modules.Bilans.Api;

/// <summary>
/// Ad-hoc AI analitika ("Pitaj podatke"), tipizirani read-only upiti i sačuvani analitički šabloni.
/// </summary>
[ApiController]
[RequiresModule(BilansPermissions.ModuleKey)]
[Route("api/v1/bilans/analytics")]
public sealed class AnalyticsController(AnalyticsService analytics) : ControllerBase
{
    [HttpGet("query")]
    [HasPermission(BilansPermissions.AnalyticsAssignedQuery)]
    public async Task<ActionResult<AnalyticalQueryResultDto>> Query(
        [FromQuery] Guid tenantId,
        [FromQuery] string dataset = "trial_balance",
        [FromQuery] Guid? fiscalPeriodId = null,
        [FromQuery] int? year = null,
        [FromQuery] string? accountPrefixes = null,
        [FromQuery] string? partnerContains = null,
        [FromQuery] string? descriptionContains = null,
        [FromQuery] DateOnly? dateFrom = null,
        [FromQuery] DateOnly? dateTo = null,
        [FromQuery] decimal? minAmount = null,
        [FromQuery] decimal? maxAmount = null,
        [FromQuery] string groupBy = "account",
        [FromQuery] string metric = "abs_balance",
        [FromQuery] string sortDirection = "desc",
        [FromQuery] int limit = 100,
        CancellationToken ct = default)
    {
        var prefixes = string.IsNullOrWhiteSpace(accountPrefixes)
            ? null
            : accountPrefixes.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var dsl = new AnalyticalQueryDsl(
            Dataset: dataset,
            FiscalPeriodId: fiscalPeriodId,
            Year: year,
            AccountPrefixes: prefixes,
            PartnerContains: partnerContains,
            DescriptionContains: descriptionContains,
            DateFrom: dateFrom,
            DateTo: dateTo,
            MinAmount: minAmount,
            MaxAmount: maxAmount,
            GroupBy: groupBy,
            Metric: metric,
            SortDirection: sortDirection,
            Limit: limit);

        return Ok(await analytics.ExecuteQueryAsync(tenantId, dsl, ct));
    }

    [HttpGet("ask")]
    [HasPermission(BilansPermissions.AnalyticsAssignedQuery)]
    public async Task<ActionResult<AnalyticalQueryResultDto>> Ask(
        [FromQuery] Guid tenantId,
        [FromQuery] string question,
        [FromQuery] Guid? fiscalPeriodId = null,
        CancellationToken ct = default) =>
        Ok(await analytics.AskNaturalLanguageAsync(tenantId, question, fiscalPeriodId, ct));

    [HttpGet("saved")]
    [HasPermission(BilansPermissions.AnalyticsAssignedQuery)]
    public async Task<ActionResult<IReadOnlyList<SavedAnalysisDto>>> ListSaved(
        [FromQuery] Guid tenantId,
        CancellationToken ct = default) =>
        Ok(await analytics.ListSavedAsync(tenantId, ct));

    [HttpGet("saved/{id:guid}/run")]
    [HasPermission(BilansPermissions.AnalyticsAssignedQuery)]
    public async Task<ActionResult<AnalyticalQueryResultDto>> RunSaved(
        Guid id,
        [FromQuery] Guid? fiscalPeriodId = null,
        CancellationToken ct = default) =>
        Ok(await analytics.RunSavedAsync(id, fiscalPeriodId, ct));

    [HttpPost("saved")]
    [HasPermission(BilansPermissions.AnalyticsAssignedSave)]
    public async Task<ActionResult<SavedAnalysisDto>> Save(
        [FromBody] SaveAnalysisRequest request,
        CancellationToken ct = default) =>
        Ok(await analytics.SaveAnalysisAsync(request, ct));

    [HttpDelete("saved/{id:guid}")]
    [HasPermission(BilansPermissions.AnalyticsAssignedSave)]
    public async Task<IActionResult> DeleteSaved(Guid id, CancellationToken ct = default)
    {
        await analytics.DeleteSavedAsync(id, ct);
        return NoContent();
    }
}
