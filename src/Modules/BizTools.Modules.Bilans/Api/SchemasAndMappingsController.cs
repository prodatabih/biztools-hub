using BizTools.Modules.Bilans.Application.Services;
using BizTools.Core.Contracts.Common;
using BizTools.Modules.Bilans.Domain;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;

using Microsoft.AspNetCore.Mvc;

namespace BizTools.Modules.Bilans.Api;

[ApiController]
[RequiresModule(BilansPermissions.ModuleKey)]
[Route("api/v1/bilans/mappings")]
public sealed class SchemasAndMappingsController(SchemaAndMappingService service) : ControllerBase
{
    [HttpGet("schemas")]
    [HasPermission(BilansPermissions.SchemasAllRead)]
    public async Task<ActionResult<IReadOnlyList<ReportSchemaSummaryDto>>> ListSchemas(
        [FromQuery] Jurisdiction? jurisdiction = null,
        [FromQuery] StatementType? statementType = null,
        CancellationToken ct = default)
    {
        return Ok(await service.ListSchemasAsync(jurisdiction, statementType, ct));
    }

    [HttpGet("schemas/{schemaId:guid}")]
    [HasPermission(BilansPermissions.SchemasAllRead)]
    public async Task<ActionResult<ReportSchemaDetailDto>> GetSchema(Guid schemaId, CancellationToken ct = default)
    {
        return Ok(await service.GetSchemaAsync(schemaId, ct));
    }

    [HttpGet]
    [HasPermission(BilansPermissions.MappingsAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<AccountMappingDto>>> ListMappings(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid schemaId,
        CancellationToken ct = default)
    {
        return Ok(await service.ListMappingsAsync(tenantId, schemaId, ct));
    }

    [HttpGet("unmapped")]
    [HasPermission(BilansPermissions.MappingsAssignedRead)]
    public async Task<ActionResult<IReadOnlyList<UnmappedAccountDto>>> GetUnmapped(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        CancellationToken ct = default)
    {
        return Ok(await service.GetUnmappedAccountsAsync(tenantId, fiscalPeriodId, ct));
    }

    [HttpPost]
    [HasPermission(BilansPermissions.MappingsAssignedWrite)]
    public async Task<ActionResult<AccountMappingDto>> UpsertMapping(
        [FromBody] UpsertAccountMappingRequest request,
        CancellationToken ct = default)
    {
        return Ok(await service.UpsertMappingAsync(request, ct));
    }

    [HttpPost("{mappingId:guid}/approve")]
    [HasPermission(BilansPermissions.MappingsAssignedApprove)]
    public async Task<ActionResult<AccountMappingDto>> ApproveMapping(Guid mappingId, CancellationToken ct = default)
    {
        return Ok(await service.ApproveMappingAsync(mappingId, ct));
    }

    [HttpDelete("{mappingId:guid}")]
    [HasPermission(BilansPermissions.MappingsAssignedWrite)]
    public async Task<IActionResult> DeleteMapping(Guid mappingId, CancellationToken ct = default)
    {
        await service.DeleteMappingAsync(mappingId, ct);
        return NoContent();
    }

    [HttpPost("suggest")]
    [HasPermission(BilansPermissions.MappingsAssignedWrite)]
    public async Task<ActionResult<IReadOnlyList<AccountMappingDto>>> SuggestMappings(
        [FromQuery] Guid tenantId,
        [FromQuery] Guid fiscalPeriodId,
        CancellationToken ct = default)
    {
        return Ok(await service.SuggestMappingsAsync(tenantId, fiscalPeriodId, ct));
    }
}
