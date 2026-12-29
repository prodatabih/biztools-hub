using BizTools.Modules.Bilans.Application.Services;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;
using BizTools.Modules.Bilans.Domain;

using Microsoft.AspNetCore.Mvc;

namespace BizTools.Modules.Bilans.Api;

[ApiController]
[RequiresModule(BilansPermissions.ModuleKey)]
[Route("api/v1/bilans/import-templates")]
public sealed class ImportTemplatesController(ImportTemplateService templates) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(BilansPermissions.ImportsAssignedRead, BilansPermissions.ImportsAllRead)]
    public async Task<ActionResult<IReadOnlyList<ImportTemplateDto>>> List(
        [FromQuery] Guid? tenantId = null,
        CancellationToken ct = default)
    {
        return Ok(await templates.ListAsync(tenantId, ct));
    }

    [HttpPost]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    public async Task<ActionResult<ImportTemplateDto>> Create(
        [FromBody] CreateImportTemplateRequest request,
        CancellationToken ct = default)
    {
        var created = await templates.CreateAsync(request, ct);
        return Created(string.Empty, created);
    }

    [HttpDelete("{id:guid}")]
    [HasAnyPermission(BilansPermissions.ImportsAssignedWrite, BilansPermissions.ImportsAllWrite)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct = default)
    {
        await templates.DeleteAsync(id, ct);
        return NoContent();
    }
}
