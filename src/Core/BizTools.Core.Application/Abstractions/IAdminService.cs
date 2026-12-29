using BizTools.Core.Application.Dtos;

namespace BizTools.Core.Application.Abstractions;

/// <summary>
/// Administracija korisnika, dinamičkih uloga, pojedinačnih override permisija i dodjele firmi.
/// </summary>
public interface IAdminService
{
    Task<IReadOnlyList<AdminUserDto>> ListUsersAsync(CancellationToken ct = default);
    Task<AdminUserDto> CreateUserAsync(CreateAdminUserRequest request, CancellationToken ct = default);
    Task<AdminUserDto> UpdateUserAsync(Guid userId, UpdateAdminUserRequest request, CancellationToken ct = default);
    Task AssignTenantAsync(Guid userId, AssignUserTenantRequest request, CancellationToken ct = default);
    Task RemoveTenantAssignmentAsync(Guid userId, Guid tenantId, CancellationToken ct = default);

    Task<IReadOnlyList<RoleDto>> ListRolesAsync(CancellationToken ct = default);
    Task<RoleDto> CreateRoleAsync(SaveRoleRequest request, CancellationToken ct = default);
    Task<RoleDto> UpdateRoleAsync(Guid roleId, SaveRoleRequest request, CancellationToken ct = default);
    IReadOnlyList<string> ListAllRegisteredPermissions();
}
