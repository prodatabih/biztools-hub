using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Dtos;
using BizTools.Core.Contracts.Security;
using BizTools.Core.Domain.Security;
using Microsoft.AspNetCore.Mvc;

namespace BizTools.Api.Controllers;

[ApiController]
[Route("api/v1/admin")]
public sealed class AdminController(IAdminService adminService) : ControllerBase
{
    [HttpGet("users")]
    [HasAnyPermission(CorePermissions.AdminUsersRead, CorePermissions.AdminOwnUsersRead)]
    public async Task<ActionResult<IReadOnlyList<AdminUserDto>>> ListUsers(CancellationToken ct = default) =>
        Ok(await adminService.ListUsersAsync(ct));

    [HttpPost("users")]
    [HasAnyPermission(CorePermissions.AdminUsersWrite, CorePermissions.AdminOwnUsersWrite)]
    public async Task<ActionResult<AdminUserDto>> CreateUser(
        [FromBody] CreateAdminUserRequest request,
        CancellationToken ct = default) =>
        Ok(await adminService.CreateUserAsync(request, ct));

    [HttpPut("users/{userId:guid}")]
    [HasAnyPermission(CorePermissions.AdminUsersWrite, CorePermissions.AdminOwnUsersWrite)]
    public async Task<ActionResult<AdminUserDto>> UpdateUser(
        Guid userId,
        [FromBody] UpdateAdminUserRequest request,
        CancellationToken ct = default) =>
        Ok(await adminService.UpdateUserAsync(userId, request, ct));

    [HttpPost("users/{userId:guid}/tenants")]
    [HasAnyPermission(CorePermissions.AdminUsersWrite, CorePermissions.AdminOwnUsersWrite)]
    public async Task<IActionResult> AssignTenant(
        Guid userId,
        [FromBody] AssignUserTenantRequest request,
        CancellationToken ct = default)
    {
        await adminService.AssignTenantAsync(userId, request, ct);
        return NoContent();
    }

    [HttpDelete("users/{userId:guid}/tenants/{tenantId:guid}")]
    [HasAnyPermission(CorePermissions.AdminUsersWrite, CorePermissions.AdminOwnUsersWrite)]
    public async Task<IActionResult> RemoveTenantAssignment(
        Guid userId,
        Guid tenantId,
        CancellationToken ct = default)
    {
        await adminService.RemoveTenantAssignmentAsync(userId, tenantId, ct);
        return NoContent();
    }

    [HttpGet("roles")]
    [HasPermission(CorePermissions.AdminRolesRead)]
    public async Task<ActionResult<IReadOnlyList<RoleDto>>> ListRoles(CancellationToken ct = default) =>
        Ok(await adminService.ListRolesAsync(ct));

    [HttpPost("roles")]
    [HasPermission(CorePermissions.AdminRolesWrite)]
    public async Task<ActionResult<RoleDto>> CreateRole(
        [FromBody] SaveRoleRequest request,
        CancellationToken ct = default) =>
        Ok(await adminService.CreateRoleAsync(request, ct));

    [HttpPut("roles/{roleId:guid}")]
    [HasPermission(CorePermissions.AdminRolesWrite)]
    public async Task<ActionResult<RoleDto>> UpdateRole(
        Guid roleId,
        [FromBody] SaveRoleRequest request,
        CancellationToken ct = default) =>
        Ok(await adminService.UpdateRoleAsync(roleId, request, ct));

    [HttpGet("permissions")]
    [HasPermission(CorePermissions.AdminRolesRead)]
    public ActionResult<IReadOnlyList<string>> ListPermissions() =>
        Ok(adminService.ListAllRegisteredPermissions());
}
