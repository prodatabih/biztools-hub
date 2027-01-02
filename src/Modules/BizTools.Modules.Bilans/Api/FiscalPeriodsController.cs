using BizTools.Modules.Bilans.Application.Services;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;
using BizTools.Modules.Bilans.Domain;

using Microsoft.AspNetCore.Mvc;

namespace BizTools.Modules.Bilans.Api;

[ApiController]
[RequiresModule(BilansPermissions.ModuleKey)]
[Route("api/v1/bilans/periods")]
public sealed class FiscalPeriodsController(FiscalPeriodService periods) : ControllerBase
{
    [HttpGet]
    [HasPermission(BilansPermissions.PeriodsAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<FiscalPeriodDto>>> List(
        [FromQuery] Guid tenantId,
        [FromQuery] int? year = null,
        CancellationToken ct = default)
    {
        return Ok(await periods.ListAsync(tenantId, year, ct));
    }

    [HttpPost]
    [HasPermission(BilansPermissions.PeriodsAssignedLock)]
    public async Task<ActionResult<FiscalPeriodDto>> Create(
        [FromBody] CreateFiscalPeriodRequest request,
        CancellationToken ct = default)
    {
        var created = await periods.CreateAsync(request, ct);
        return Created(string.Empty, created);
    }

    [HttpPost("bulk")]
    [HasPermission(BilansPermissions.PeriodsAssignedLock)]
    public async Task<ActionResult<BulkCreatePeriodsResultDto>> CreateBulk(
        [FromBody] CreateBulkFiscalPeriodsRequest request,
        CancellationToken ct = default)
    {
        var result = await periods.CreateBulkAsync(request, ct);
        return Ok(result);
    }

    [HttpPost("{id:guid}/lock")]
    [HasPermission(BilansPermissions.PeriodsAssignedLock)]
    public async Task<ActionResult<FiscalPeriodDto>> Lock(Guid id, CancellationToken ct = default)
    {
        return Ok(await periods.LockAsync(id, ct));
    }

    [HttpPost("{id:guid}/unlock")]
    [HasPermission(BilansPermissions.PeriodsAllUnlock)]
    public async Task<ActionResult<FiscalPeriodDto>> Unlock(
        Guid id,
        [FromBody] UnlockFiscalPeriodRequest request,
        CancellationToken ct = default)
    {
        return Ok(await periods.UnlockAsync(id, request.Reason, ct));
    }

    [HttpDelete("{id:guid}")]
    [HasPermission(BilansPermissions.PeriodsAssignedLock)]
    public async Task<ActionResult<DeleteFiscalPeriodResultDto>> Delete(
        Guid id,
        [FromQuery] bool force = false,
        [FromQuery] string? reason = null,
        CancellationToken ct = default)
    {
        return Ok(await periods.DeleteAsync(id, force, reason, ct));
    }

    [HttpPost("bulk-delete")]
    [HasPermission(BilansPermissions.PeriodsAssignedLock)]
    public async Task<ActionResult<BulkDeleteFiscalPeriodsResultDto>> DeleteBulk(
        [FromBody] BulkDeleteFiscalPeriodsRequest request,
        CancellationToken ct = default)
    {
        return Ok(await periods.DeleteBulkAsync(request, ct));
    }
}
