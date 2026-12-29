using System.Security.Claims;
using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Platform;
using BizTools.Core.Contracts.Security;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Domain.Security;
using BizTools.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BizTools.Core.Infrastructure.Security;

/// <summary>
/// Jedna fabrika claimova za prijavu lozinkom (cookie) i za prijavu MCP tokenom.
/// Efektivne permisije = (permisije uloga UNION pojedinačne dodjele) EXCEPT (pojedinačna oduzimanja).
/// Oduzimanje uvijek pobjeđuje ulogu.
/// </summary>
public sealed class AppUserClaimsPrincipalFactory(
    UserManager<AppUser> userManager,
    RoleManager<AppRole> roleManager,
    IOptions<IdentityOptions> optionsAccessor,
    CoreDbContext db,
    IRlsBypassAccessor rlsBypass)
    : UserClaimsPrincipalFactory<AppUser, AppRole>(userManager, roleManager, optionsAccessor)
{
    public const string FullNameClaimType = "full_name";
    public const string MustChangePasswordClaimType = "must_change_password";
    public const string IsLinkedClaimType = "is_linked";

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);

        identity.AddClaim(new Claim(FullNameClaimType, user.FullName));
        identity.AddClaim(new Claim(MustChangePasswordClaimType, user.MustChangePassword ? "true" : "false"));
        identity.AddClaim(new Claim(IsLinkedClaimType, user.IsLinkedToProfile ? "true" : "false"));

        List<string> rolePerms;
        List<UserPermissionOverride> overrides;
        List<Guid> allowedTenants;

        using (rlsBypass.BeginBypass())
        {
            var roleNames = await UserManager.GetRolesAsync(user);
            var roleIds = await db.Roles
                .AsNoTracking()
                .Where(r => r.Name != null && roleNames.Contains(r.Name))
                .Select(r => r.Id)
                .ToListAsync();

            rolePerms = await db.RolePermissions
                .AsNoTracking()
                .Where(rp => roleIds.Contains(rp.RoleId))
                .Select(rp => rp.Permission)
                .Distinct()
                .ToListAsync();

            overrides = await db.UserPermissionOverrides
                .AsNoTracking()
                .Where(o => o.UserId == user.Id)
                .ToListAsync();

            allowedTenants = await db.UserTenantAccesses
                .AsNoTracking()
                .Where(x => x.UserId == user.Id)
                .Select(x => x.TenantId)
                .Distinct()
                .ToListAsync();
        }

        var effective = new HashSet<string>(rolePerms, StringComparer.Ordinal);
        foreach (var ov in overrides.Where(o => o.IsGranted))
            effective.Add(ov.Permission);
        foreach (var ov in overrides.Where(o => !o.IsGranted))
            effective.Remove(ov.Permission);

        foreach (var perm in effective.OrderBy(p => p, StringComparer.Ordinal))
            identity.AddClaim(new Claim(CorePermissions.ClaimType, perm));

        foreach (var tenantId in allowedTenants)
            identity.AddClaim(new Claim(CorePermissions.AllowedTenantClaimType, tenantId.ToString()));

        return identity;
    }
}

public sealed record PermissionRequirement(IReadOnlyList<string> AnyOfPermissions) : IAuthorizationRequirement;

/// <summary>
/// Dinamički gradi authorization policy iz naziva permisije koristeći centralni PermissionRegistry.
/// Nepoznato ime permisije vraća null (ne pravi policy), da tipfeler ne otvori niti tiho zatvori vrata.
/// </summary>
public sealed class PermissionPolicyProvider(
    IOptions<AuthorizationOptions> options,
    PermissionRegistry permissionRegistry)
    : DefaultAuthorizationPolicyProvider(options)
{
    public override Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(HasPermissionAttribute.PolicyPrefix, StringComparison.Ordinal))
        {
            var perm = policyName[HasPermissionAttribute.PolicyPrefix.Length..];
            if (!permissionRegistry.Exists(perm))
                return Task.FromResult<AuthorizationPolicy?>(null);

            var policy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement([perm]))
                .Build();
            return Task.FromResult<AuthorizationPolicy?>(policy);
        }

        if (policyName.StartsWith(HasAnyPermissionAttribute.PolicyPrefix, StringComparison.Ordinal))
        {
            var raw = policyName[HasAnyPermissionAttribute.PolicyPrefix.Length..];
            var perms = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (perms.Length == 0 || perms.Any(p => !permissionRegistry.Exists(p)))
                return Task.FromResult<AuthorizationPolicy?>(null);

            var policy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(perms))
                .Build();
            return Task.FromResult<AuthorizationPolicy?>(policy);
        }

        return base.GetPolicyAsync(policyName);
    }
}

public sealed class PermissionAuthorizationHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        if (context.User?.Identity?.IsAuthenticated != true)
            return Task.CompletedTask;

        var userPermissions = context.User.FindAll(CorePermissions.ClaimType)
            .Select(c => c.Value)
            .ToHashSet(StringComparer.Ordinal);

        if (requirement.AnyOfPermissions.Any(userPermissions.Contains))
            context.Succeed(requirement);

        return Task.CompletedTask;
    }
}
