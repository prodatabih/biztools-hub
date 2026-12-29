using BizTools.Core.Contracts.Partners;
using BizTools.Core.Contracts.Security;
using BizTools.Core.Domain.Security;
using Microsoft.AspNetCore.Mvc;

namespace BizTools.Api.Controllers;

[ApiController]
[Route("api/v1/tenants/{tenantId:guid}/partners")]
public sealed class PartnersController(IPartnerService partnerService) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(CorePermissions.PartnersAssignedRead, CorePermissions.PartnersAllRead)]
    public async Task<ActionResult<IReadOnlyList<PartnerSummaryDto>>> List(
        Guid tenantId,
        [FromQuery] string? search = null,
        [FromQuery] bool? isCustomer = null,
        [FromQuery] bool? isSupplier = null,
        [FromQuery] bool? isBank = null,
        [FromQuery] bool? isInstitution = null,
        [FromQuery] bool includeInactive = false,
        CancellationToken ct = default) =>
        Ok(await partnerService.ListAsync(
            tenantId,
            new PartnerFilter(search, isCustomer, isSupplier, isBank, isInstitution, includeInactive),
            ct));

    [HttpGet("{partnerId:guid}")]
    [HasAnyPermission(CorePermissions.PartnersAssignedRead, CorePermissions.PartnersAllRead)]
    public async Task<ActionResult<PartnerDetailDto>> GetById(Guid tenantId, Guid partnerId, CancellationToken ct = default) =>
        Ok(await partnerService.GetByIdAsync(tenantId, partnerId, ct));

    [HttpGet("by-jib/{jib}")]
    [HasAnyPermission(CorePermissions.PartnersAssignedRead, CorePermissions.PartnersAllRead)]
    public async Task<ActionResult<PartnerSummaryDto?>> FindByJib(Guid tenantId, string jib, CancellationToken ct = default) =>
        Ok(await partnerService.FindByJibAsync(tenantId, jib, ct));

    [HttpPost]
    [HasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite)]
    public async Task<ActionResult<PartnerDetailDto>> Create(
        Guid tenantId,
        [FromBody] SavePartnerRequest request,
        CancellationToken ct = default)
    {
        var created = await partnerService.CreateAsync(tenantId, request, ct);
        return CreatedAtAction(nameof(GetById), new { tenantId, partnerId = created.Id }, created);
    }

    [HttpPut("{partnerId:guid}")]
    [HasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite)]
    public async Task<ActionResult<PartnerDetailDto>> Update(
        Guid tenantId,
        Guid partnerId,
        [FromBody] SavePartnerRequest request,
        CancellationToken ct = default) =>
        Ok(await partnerService.UpdateAsync(tenantId, partnerId, request, ct));

    [HttpDelete("{partnerId:guid}")]
    [HasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite)]
    public async Task<IActionResult> Deactivate(Guid tenantId, Guid partnerId, CancellationToken ct = default)
    {
        await partnerService.DeactivateAsync(tenantId, partnerId, ct);
        return NoContent();
    }

    [HttpPost("{partnerId:guid}/bank-accounts")]
    [HasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite)]
    public async Task<ActionResult<PartnerBankAccountDto>> AddBankAccount(
        Guid tenantId,
        Guid partnerId,
        [FromBody] SavePartnerBankAccountRequest request,
        CancellationToken ct = default) =>
        Ok(await partnerService.AddBankAccountAsync(tenantId, partnerId, request, ct));

    [HttpDelete("{partnerId:guid}/bank-accounts/{bankAccountId:guid}")]
    [HasAnyPermission(CorePermissions.PartnersAssignedWrite, CorePermissions.PartnersAllWrite)]
    public async Task<IActionResult> RemoveBankAccount(
        Guid tenantId,
        Guid partnerId,
        Guid bankAccountId,
        CancellationToken ct = default)
    {
        await partnerService.RemoveBankAccountAsync(tenantId, partnerId, bankAccountId, ct);
        return NoContent();
    }
}
