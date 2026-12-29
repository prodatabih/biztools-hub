using BizTools.Core.Application.Dtos;
using BizTools.Core.Application.Platform;
using BizTools.Core.Application.Services;
using BizTools.Core.Contracts.Accounts;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;
using BizTools.Core.Domain.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BizTools.Api.Controllers;

[ApiController]
public sealed class RegulatoryController(
    RegulatoryService regulatoryService,
    ModuleRegistry moduleRegistry) : ControllerBase
{
    [HttpGet("/api/v1/regulatory/rates")]
    [HasPermission(CorePermissions.RegulatoryAllRead)]
    public async Task<ActionResult<IReadOnlyList<RegulatoryRateDto>>> ListRates(
        [FromQuery] Jurisdiction? jurisdiction = null,
        [FromQuery] RegulatoryRateCategory? category = null,
        CancellationToken ct = default) =>
        Ok(await regulatoryService.ListRatesAsync(jurisdiction, category, ct));

    [HttpPost("/api/v1/regulatory/rates")]
    [HasPermission(CorePermissions.RegulatoryAllWrite)]
    public async Task<ActionResult<RegulatoryRateDto>> CreateRate(
        [FromBody] SaveRegulatoryRateRequest request,
        CancellationToken ct = default) =>
        Ok(await regulatoryService.CreateRateAsync(request, ct));

    [HttpGet("/api/v1/regulatory/holidays")]
    [HasPermission(CorePermissions.RegulatoryAllRead)]
    public async Task<ActionResult<IReadOnlyList<PublicHolidayDto>>> ListHolidays(
        [FromQuery] int? year = null,
        [FromQuery] Jurisdiction? jurisdiction = null,
        CancellationToken ct = default) =>
        Ok(await regulatoryService.ListHolidaysAsync(year, jurisdiction, ct));

    [HttpPost("/api/v1/regulatory/holidays")]
    [HasPermission(CorePermissions.RegulatoryAllWrite)]
    public async Task<ActionResult<PublicHolidayDto>> CreateHoliday(
        [FromBody] SavePublicHolidayRequest request,
        CancellationToken ct = default) =>
        Ok(await regulatoryService.CreateHolidayAsync(request, ct));

    [HttpGet("/api/v1/regulatory/chart-templates")]
    [HasPermission(CorePermissions.RegulatoryAllRead)]
    public async Task<ActionResult<IReadOnlyList<ChartOfAccountsTemplateDto>>> ListChartTemplates(
        [FromQuery] Jurisdiction? jurisdiction = null,
        CancellationToken ct = default) =>
        Ok(await regulatoryService.ListChartTemplatesAsync(jurisdiction, ct));

    [HttpGet("/api/v1/public/holidays")]
    [AllowAnonymous]
    [NoMcp("Javni kalendar neradnih dana BiH za centralni DateInput; autentifikovani klijenti koriste alat praznici.")]
    public async Task<ActionResult<IReadOnlyList<PublicHolidayDto>>> ListPublicHolidays(
        [FromQuery] int? year = null,
        [FromQuery] Jurisdiction? jurisdiction = null,
        CancellationToken ct = default) =>
        Ok(await regulatoryService.ListHolidaysAsync(year, jurisdiction, ct));

    [HttpGet("/api/v1/public/modules")]
    [AllowAnonymous]
    [NoMcp("Javni katalog dostupnih modula za početnu stranicu biztools.ba.")]
    public ActionResult<IReadOnlyList<ModuleDescriptor>> ListPublicModules() =>
        Ok(moduleRegistry.All);
}
