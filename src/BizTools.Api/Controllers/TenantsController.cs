using BizTools.Core.Application.Dtos;
using BizTools.Core.Application.Services;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Contracts.Security;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Domain.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace BizTools.Api.Controllers;

[ApiController]
[Route("api/v1/tenants")]
public sealed class TenantsController(
    TenantService tenantService,
    ICurrentUser currentUser,
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(CorePermissions.TenantsAssignedRead, CorePermissions.TenantsAllRead)]
    public async Task<ActionResult<IReadOnlyList<TenantSummaryDto>>> List(
        [FromQuery] bool includeInactive = false,
        CancellationToken ct = default) =>
        Ok(await tenantService.ListAsync(includeInactive, ct));

    [HttpGet("{tenantId:guid}")]
    [HasAnyPermission(CorePermissions.TenantsAssignedRead, CorePermissions.TenantsAllRead)]
    public async Task<ActionResult<TenantDetailDto>> GetById(Guid tenantId, CancellationToken ct = default) =>
        Ok(await tenantService.GetByIdAsync(tenantId, ct));

    [HttpPost]
    [HasAnyPermission(CorePermissions.TenantsAssignedWrite, CorePermissions.TenantsAllWrite)]
    public async Task<ActionResult<TenantDetailDto>> Create([FromBody] SaveTenantRequest request, CancellationToken ct = default)
    {
        var maxTenants = 3;
        AppUser? user = null;
        if (currentUser.UserId.HasValue)
        {
            user = await userManager.FindByIdAsync(currentUser.UserId.Value.ToString());
            if (user is not null) maxTenants = user.MaxTenantsAllowed;
        }

        var created = await tenantService.CreateAsync(request, maxTenants, ct);

        // Osvježi cookie claimove kako bi nova firma odmah bila vidljiva u RLS-u bez ponovne prijave
        if (user is not null && !currentUser.IsMcpRequest)
            await signInManager.RefreshSignInAsync(user);

        return CreatedAtAction(nameof(GetById), new { tenantId = created.Id }, created);
    }

    [HttpPut("{tenantId:guid}")]
    [HasAnyPermission(CorePermissions.TenantsAssignedWrite, CorePermissions.TenantsAllWrite)]
    public async Task<ActionResult<TenantDetailDto>> Update(
        Guid tenantId,
        [FromBody] SaveTenantRequest request,
        CancellationToken ct = default) =>
        Ok(await tenantService.UpdateAsync(tenantId, request, ct));

    [HttpGet("{tenantId:guid}/modules")]
    [HasAnyPermission(CorePermissions.ModulesAssignedRead, CorePermissions.ModulesAllManage)]
    public async Task<ActionResult<IReadOnlyList<TenantModuleStatusDto>>> GetModules(
        Guid tenantId,
        CancellationToken ct = default) =>
        Ok(await tenantService.GetModulesAsync(tenantId, ct));

    [HttpPut("{tenantId:guid}/modules")]
    [HasPermission(CorePermissions.ModulesAllManage)]
    public async Task<ActionResult<IReadOnlyList<TenantModuleStatusDto>>> SetModuleEnabled(
        Guid tenantId,
        [FromBody] UpdateTenantModuleRequest request,
        CancellationToken ct = default) =>
        Ok(await tenantService.SetModuleEnabledAsync(tenantId, request, ct));
}
