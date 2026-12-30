using Microsoft.AspNetCore.Identity;

namespace BizTools.Core.Domain.Entities;

/// <summary>
/// Korisnik BizTools OS platforme (jedinstvena prijava za sve module).
/// </summary>
public sealed class AppUser : IdentityUser<Guid>
{
    public string FullName { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public bool IsLinkedToProfile { get; set; } = true;
    public int MaxTenantsAllowed { get; set; } = 3;
    public bool EmailNotificationsEnabled { get; set; } = true;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<UserTenantAccess> TenantAccesses { get; set; } = new List<UserTenantAccess>();
    public ICollection<UserPermissionOverride> PermissionOverrides { get; set; } = new List<UserPermissionOverride>();
    public ICollection<McpToken> McpTokens { get; set; } = new List<McpToken>();
}

/// <summary>
/// Imenovana uloga (skup permisija). Kod nikada ne provjerava naziv uloge, isključivo permisije.
/// </summary>
public sealed class AppRole : IdentityRole<Guid>
{
    public string Description { get; set; } = string.Empty;
    public bool IsSystem { get; set; }

    public ICollection<RolePermission> RolePermissions { get; set; } = new List<RolePermission>();
}

/// <summary>
/// Permisija pridružena ulozi.
/// </summary>
public sealed class RolePermission
{
    public Guid RoleId { get; set; }
    public AppRole Role { get; set; } = null!;
    public string Permission { get; set; } = string.Empty;
}

/// <summary>
/// Pojedinačna dodjela (IsGranted = true) ili oduzimanje (IsGranted = false) permisije korisniku.
/// Oduzimanje uvijek pobjeđuje ulogu.
/// </summary>
public sealed class UserPermissionOverride
{
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public string Permission { get; set; } = string.Empty;
    public bool IsGranted { get; set; }
}
