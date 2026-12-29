using System.Security.Claims;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Security;
using BizTools.Core.Infrastructure.Security;

namespace BizTools.Api.Security;

/// <summary>
/// Čita identitet, permisije, dodijeljene firme i correlationId trenutnog HTTP ili MCP zahtjeva.
/// </summary>
public sealed class HttpCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    public const string McpTokenIdClaimType = "mcp_token_id";
    public const string McpTokenNameClaimType = "mcp_token_name";
    public const string CorrelationIdItemKey = "BizTools.CorrelationId";

    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId
    {
        get
        {
            var raw = Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }

    public string? Email => Principal?.FindFirstValue(ClaimTypes.Email) ?? Principal?.Identity?.Name;

    public string? FullName => Principal?.FindFirstValue(AppUserClaimsPrincipalFactory.FullNameClaimType);

    public bool IsMcpRequest => McpTokenId.HasValue;

    public Guid? McpTokenId
    {
        get
        {
            var raw = Principal?.FindFirstValue(McpTokenIdClaimType);
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }

    public string? McpTokenName => Principal?.FindFirstValue(McpTokenNameClaimType);

    public string CorrelationId
    {
        get
        {
            var ctx = httpContextAccessor.HttpContext;
            if (ctx?.Items.TryGetValue(CorrelationIdItemKey, out var value) == true && value is string s && !string.IsNullOrWhiteSpace(s))
                return s;
            return ctx?.TraceIdentifier ?? Guid.NewGuid().ToString("N");
        }
    }

    public IReadOnlySet<string> Permissions
    {
        get
        {
            if (!IsAuthenticated || Principal is null)
                return new HashSet<string>(StringComparer.Ordinal);

            return Principal.FindAll(CorePermissions.ClaimType)
                .Select(c => c.Value)
                .ToHashSet(StringComparer.Ordinal);
        }
    }

    public IReadOnlySet<Guid> AllowedTenantIds
    {
        get
        {
            if (!IsAuthenticated || Principal is null)
                return new HashSet<Guid>();

            var ids = new HashSet<Guid>();
            foreach (var claim in Principal.FindAll(CorePermissions.AllowedTenantClaimType))
            {
                if (Guid.TryParse(claim.Value, out var id))
                    ids.Add(id);
            }
            return ids;
        }
    }

    public bool HasPermission(string permission) => Permissions.Contains(permission);

    public bool HasAnyPermission(params string[] permissions) =>
        permissions.Any(p => Permissions.Contains(p));

    public bool HasAllTenantsAccess() =>
        HasAnyPermission(CorePermissions.TenantsAllRead, CorePermissions.TenantsAllWrite);
}
