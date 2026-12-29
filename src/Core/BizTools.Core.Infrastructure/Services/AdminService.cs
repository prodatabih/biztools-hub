using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Dtos;
using BizTools.Core.Application.Platform;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Core.Infrastructure.Services;

public sealed class AdminService(
    CoreDbContext db,
    UserManager<AppUser> userManager,
    RoleManager<AppRole> roleManager,
    PermissionRegistry permissionRegistry,
    IRlsBypassAccessor rlsBypass,
    IAuditWriter audit) : IAdminService
{
    public async Task<IReadOnlyList<AdminUserDto>> ListUsersAsync(CancellationToken ct = default)
    {
        List<AppUser> users;
        using (rlsBypass.BeginBypass())
        {
            users = await db.Users
                .AsNoTracking()
                .Include(u => u.PermissionOverrides)
                .Include(u => u.TenantAccesses).ThenInclude(a => a.Tenant)
                .OrderBy(u => u.Email)
                .ToListAsync(ct);
        }

        var result = new List<AdminUserDto>(users.Count);
        foreach (var u in users)
        {
            var roles = await userManager.GetRolesAsync(u);
            result.Add(MapUser(u, roles));
        }

        return result;
    }

    public async Task<AdminUserDto> CreateUserAsync(CreateAdminUserRequest request, CancellationToken ct = default)
    {
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            throw DomainException.Validation("user.invalid_email", "Unesite ispravnu e-mail adresu.");

        if (string.IsNullOrWhiteSpace(request.FullName))
            throw DomainException.Validation("user.invalid_name", "Ime i prezime korisnika je obavezno.");

        if (string.IsNullOrWhiteSpace(request.TemporaryPassword) || request.TemporaryPassword.Length < 8)
            throw DomainException.Validation("user.weak_password", "Privremena lozinka mora imati najmanje 8 znakova.");

        var existing = await userManager.FindByEmailAsync(email);
        if (existing is not null)
            throw DomainException.Conflict("user.email_exists", $"Korisnik sa e-mail adresom '{email}' već postoji.");

        foreach (var roleName in request.Roles)
        {
            if (!await roleManager.RoleExistsAsync(roleName))
                throw DomainException.Validation("role.not_found", $"Uloga '{roleName}' ne postoji.");
        }

        var user = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = request.FullName.Trim(),
            IsActive = true,
            MustChangePassword = true,
            IsLinkedToProfile = true,
            MaxTenantsAllowed = Math.Clamp(request.MaxTenantsAllowed, 1, 500),
            CreatedAt = DateTimeOffset.UtcNow
        };

        var createResult = await userManager.CreateAsync(user, request.TemporaryPassword);
        if (!createResult.Succeeded)
            throw DomainException.Validation("user.create_failed", string.Join(" ", createResult.Errors.Select(e => e.Description)));

        if (request.Roles.Count > 0)
        {
            var roleResult = await userManager.AddToRolesAsync(user, request.Roles);
            if (!roleResult.Succeeded)
                throw DomainException.Validation("user.role_assign_failed", string.Join(" ", roleResult.Errors.Select(e => e.Description)));
        }

        await audit.WriteAsync(
            "core",
            "user.created",
            "AppUser",
            user.Id.ToString(),
            $"Kreiran korisnik '{user.Email}' sa ulogama: {string.Join(", ", request.Roles)}.",
            ct: ct);

        return await GetUserDtoAsync(user.Id, ct);
    }

    public async Task<AdminUserDto> UpdateUserAsync(Guid userId, UpdateAdminUserRequest request, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId.ToString())
            ?? throw DomainException.NotFound("user.not_found", "Korisnik nije pronađen.");

        if (string.IsNullOrWhiteSpace(request.FullName))
            throw DomainException.Validation("user.invalid_name", "Ime i prezime korisnika je obavezno.");

        foreach (var roleName in request.Roles)
        {
            if (!await roleManager.RoleExistsAsync(roleName))
                throw DomainException.Validation("role.not_found", $"Uloga '{roleName}' ne postoji.");
        }

        foreach (var ov in request.PermissionOverrides)
        {
            if (!permissionRegistry.Exists(ov.Permission))
                throw DomainException.Validation("permission.unknown", $"Nepoznata permisija '{ov.Permission}'.");
        }

        user.FullName = request.FullName.Trim();
        user.IsActive = request.IsActive;
        user.MustChangePassword = request.MustChangePassword;
        user.MaxTenantsAllowed = Math.Clamp(request.MaxTenantsAllowed, 1, 500);

        var updateRes = await userManager.UpdateAsync(user);
        if (!updateRes.Succeeded)
            throw DomainException.Validation("user.update_failed", string.Join(" ", updateRes.Errors.Select(e => e.Description)));

        var currentRoles = await userManager.GetRolesAsync(user);
        var toRemove = currentRoles.Except(request.Roles, StringComparer.OrdinalIgnoreCase).ToList();
        var toAdd = request.Roles.Except(currentRoles, StringComparer.OrdinalIgnoreCase).ToList();

        if (toRemove.Count > 0) await userManager.RemoveFromRolesAsync(user, toRemove);
        if (toAdd.Count > 0) await userManager.AddToRolesAsync(user, toAdd);

        var existingOverrides = await db.UserPermissionOverrides
            .Where(o => o.UserId == userId)
            .ToListAsync(ct);
        db.UserPermissionOverrides.RemoveRange(existingOverrides);

        foreach (var ov in request.PermissionOverrides.DistinctBy(x => x.Permission, StringComparer.Ordinal))
        {
            db.UserPermissionOverrides.Add(new UserPermissionOverride
            {
                UserId = userId,
                Permission = ov.Permission,
                IsGranted = ov.IsGranted
            });
        }

        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "core",
            "user.updated",
            "AppUser",
            user.Id.ToString(),
            $"Ažuriran korisnik '{user.Email}' (aktivan: {user.IsActive}, uloge: {string.Join(", ", request.Roles)}).",
            ct: ct);

        return await GetUserDtoAsync(user.Id, ct);
    }

    public async Task AssignTenantAsync(Guid userId, AssignUserTenantRequest request, CancellationToken ct = default)
    {
        using (rlsBypass.BeginBypass())
        {
            var userExists = await db.Users.AnyAsync(u => u.Id == userId, ct);
            if (!userExists)
                throw DomainException.NotFound("user.not_found", "Korisnik nije pronađen.");

            var tenantExists = await db.Tenants.AnyAsync(t => t.Id == request.TenantId, ct);
            if (!tenantExists)
                throw DomainException.NotFound("tenant.not_found", "Firma nije pronađena.");

            var existing = await db.UserTenantAccesses
                .FirstOrDefaultAsync(x => x.UserId == userId && x.TenantId == request.TenantId, ct);

            if (existing is null)
            {
                db.UserTenantAccesses.Add(new UserTenantAccess
                {
                    UserId = userId,
                    TenantId = request.TenantId,
                    AccessLevel = request.AccessLevel,
                    AllowedFiscalYear = request.AllowedFiscalYear,
                    AssignedAt = DateTimeOffset.UtcNow
                });
            }
            else
            {
                existing.AccessLevel = request.AccessLevel;
                existing.AllowedFiscalYear = request.AllowedFiscalYear;
            }

            await db.SaveChangesAsync(ct);
        }

        await audit.WriteAsync(
            "core",
            "user.tenant_assigned",
            "UserTenantAccess",
            $"{userId}:{request.TenantId}",
            $"Korisniku dodijeljen pristup firmi (nivo: {request.AccessLevel}, godina: {request.AllowedFiscalYear?.ToString() ?? "sve"}).",
            tenantId: request.TenantId,
            ct: ct);
    }

    public async Task RemoveTenantAssignmentAsync(Guid userId, Guid tenantId, CancellationToken ct = default)
    {
        using (rlsBypass.BeginBypass())
        {
            var existing = await db.UserTenantAccesses
                .FirstOrDefaultAsync(x => x.UserId == userId && x.TenantId == tenantId, ct)
                ?? throw DomainException.NotFound("assignment.not_found", "Dodjela firme korisniku nije pronađena.");

            db.UserTenantAccesses.Remove(existing);
            await db.SaveChangesAsync(ct);
        }

        await audit.WriteAsync(
            "core",
            "user.tenant_removed",
            "UserTenantAccess",
            $"{userId}:{tenantId}",
            "Uklonjen pristup korisnika firmi.",
            tenantId: tenantId,
            ct: ct);
    }

    public async Task<IReadOnlyList<RoleDto>> ListRolesAsync(CancellationToken ct = default)
    {
        var roles = await db.Roles
            .AsNoTracking()
            .Include(r => r.RolePermissions)
            .OrderBy(r => r.Name)
            .ToListAsync(ct);

        return roles.Select(r => new RoleDto(
            r.Id,
            r.Name ?? string.Empty,
            r.Description,
            r.IsSystem,
            r.RolePermissions.Select(p => p.Permission).OrderBy(p => p, StringComparer.Ordinal).ToList()))
            .ToList();
    }

    public async Task<RoleDto> CreateRoleAsync(SaveRoleRequest request, CancellationToken ct = default)
    {
        ValidateRoleRequest(request);

        var name = request.Name.Trim();
        if (await roleManager.RoleExistsAsync(name))
            throw DomainException.Conflict("role.exists", $"Uloga '{name}' već postoji.");

        var role = new AppRole
        {
            Name = name,
            Description = request.Description.Trim(),
            IsSystem = false
        };

        var res = await roleManager.CreateAsync(role);
        if (!res.Succeeded)
            throw DomainException.Validation("role.create_failed", string.Join(" ", res.Errors.Select(e => e.Description)));

        foreach (var perm in request.Permissions.Distinct(StringComparer.Ordinal))
            db.RolePermissions.Add(new RolePermission { RoleId = role.Id, Permission = perm });

        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "core",
            "role.created",
            "AppRole",
            role.Id.ToString(),
            $"Kreirana uloga '{role.Name}' sa {request.Permissions.Count} permisija.",
            ct: ct);

        return new RoleDto(role.Id, role.Name!, role.Description, role.IsSystem, request.Permissions.Distinct().OrderBy(x => x).ToList());
    }

    public async Task<RoleDto> UpdateRoleAsync(Guid roleId, SaveRoleRequest request, CancellationToken ct = default)
    {
        ValidateRoleRequest(request);

        var role = await db.Roles
            .Include(r => r.RolePermissions)
            .FirstOrDefaultAsync(r => r.Id == roleId, ct)
            ?? throw DomainException.NotFound("role.not_found", "Uloga nije pronađena.");

        if (!role.IsSystem)
        {
            role.Name = request.Name.Trim();
            role.NormalizedName = role.Name.ToUpperInvariant();
        }
        role.Description = request.Description.Trim();

        db.RolePermissions.RemoveRange(role.RolePermissions);
        var distinctPerms = request.Permissions.Distinct(StringComparer.Ordinal).OrderBy(x => x).ToList();
        foreach (var perm in distinctPerms)
            db.RolePermissions.Add(new RolePermission { RoleId = role.Id, Permission = perm });

        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "core",
            "role.updated",
            "AppRole",
            role.Id.ToString(),
            $"Ažurirana uloga '{role.Name}' ({distinctPerms.Count} permisija).",
            ct: ct);

        return new RoleDto(role.Id, role.Name ?? string.Empty, role.Description, role.IsSystem, distinctPerms);
    }

    public IReadOnlyList<string> ListAllRegisteredPermissions() =>
        permissionRegistry.All.OrderBy(p => p, StringComparer.Ordinal).ToList();

    private void ValidateRoleRequest(SaveRoleRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 100)
            throw DomainException.Validation("role.invalid_name", "Naziv uloge je obavezan (maksimalno 100 znakova).");

        foreach (var perm in request.Permissions)
        {
            if (!permissionRegistry.Exists(perm))
                throw DomainException.Validation("permission.unknown", $"Nepoznata permisija '{perm}'.");
        }
    }

    private async Task<AdminUserDto> GetUserDtoAsync(Guid userId, CancellationToken ct)
    {
        AppUser user;
        using (rlsBypass.BeginBypass())
        {
            user = await db.Users
                .AsNoTracking()
                .Include(u => u.PermissionOverrides)
                .Include(u => u.TenantAccesses).ThenInclude(a => a.Tenant)
                .FirstAsync(u => u.Id == userId, ct);
        }

        var roles = await userManager.GetRolesAsync(user);
        return MapUser(user, roles);
    }

    private static AdminUserDto MapUser(AppUser u, IList<string> roles) => new(
        u.Id,
        u.Email ?? string.Empty,
        u.FullName,
        u.IsActive,
        u.MustChangePassword,
        u.IsLinkedToProfile,
        u.MaxTenantsAllowed,
        u.EmailNotificationsEnabled,
        u.CreatedAt,
        roles.OrderBy(r => r).ToList(),
        u.PermissionOverrides.Select(o => new UserPermissionOverrideDto(o.Permission, o.IsGranted)).OrderBy(o => o.Permission).ToList(),
        u.TenantAccesses.Select(a => new UserTenantAssignmentDto(
            a.TenantId,
            a.Tenant?.Code ?? string.Empty,
            a.Tenant?.Name ?? string.Empty,
            a.AccessLevel,
            a.AllowedFiscalYear)).OrderBy(a => a.TenantCode).ToList());
}
