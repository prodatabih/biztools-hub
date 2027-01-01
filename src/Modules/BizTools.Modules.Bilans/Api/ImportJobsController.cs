using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Modules.Bilans.Domain;
using Microsoft.AspNetCore.Mvc;

namespace BizTools.Modules.Bilans.Api;

[ApiController]
[RequiresModule(BilansPermissions.ModuleKey)]
[Route("api/v1/bilans/import-jobs")]
public sealed class ImportJobsController(BilansImportJobService importJobs) : ControllerBase
{
    [HttpGet("{jobId:guid}")]
    [HasAnyPermission(BilansPermissions.ImportsAssignedRead, BilansPermissions.ImportsAllRead)]
    public async Task<ActionResult<ImportJobStatusDto>> GetStatus(
        Guid jobId,
        CancellationToken ct = default) =>
        Ok(await importJobs.GetJobAsync(jobId, ct));

    [HttpGet]
    [HasAnyPermission(BilansPermissions.ImportsAssignedRead, BilansPermissions.ImportsAllRead)]
    public async Task<ActionResult<IReadOnlyList<ImportJobStatusDto>>> List(
        [FromQuery] Guid tenantId,
        [FromQuery] int limit = 20,
        CancellationToken ct = default) =>
        Ok(await importJobs.ListJobsAsync(tenantId, limit, ct));
}
