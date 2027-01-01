using System.Data.Common;
using BizTools.Core.Application.Abstractions;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Security;
using BizTools.Core.Infrastructure.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BizTools.Core.Infrastructure.Persistence;

/// <summary>
/// AsyncLocal kontrola RLS bypass-a isključivo za sistemske operacije (seed, migracije, kreiranje novog tenanta).
/// </summary>
public sealed class RlsBypassAccessor : IRlsBypassAccessor
{
    private static readonly AsyncLocal<int> BypassDepth = new();

    public bool IsBypassActive => BypassDepth.Value > 0;

    public IDisposable BeginBypass()
    {
        BypassDepth.Value++;
        return new Scope();
    }

    private sealed class Scope : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            BypassDepth.Value = Math.Max(0, BypassDepth.Value - 1);
        }
    }
}

/// <summary>
/// Centralni PostgreSQL RLS interceptor koji na svakoj otvorenoj konekciji postavlja sesijske postavke:
/// app.all_tenants, app.allowed_tenants i app.current_tenant_id.
/// </summary>
public sealed class PostgresRlsConnectionInterceptor(
    IHttpContextAccessor httpContextAccessor,
    IRlsBypassAccessor rlsBypass,
    BackgroundExecutionContext backgroundContext) : DbConnectionInterceptor, IRlsContextProvider
{
    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await ApplyRlsContextAsync(connection, cancellationToken);
        await base.ConnectionOpenedAsync(connection, eventData, cancellationToken);
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        ApplyRlsContext(connection);
        base.ConnectionOpened(connection, eventData);
    }

    public void ApplyRlsContext(DbConnection connection)
    {
        ApplyRlsContextAsync(connection, CancellationToken.None).GetAwaiter().GetResult();
    }

    public async Task ApplyRlsContextAsync(DbConnection connection, CancellationToken ct = default)
    {
        var httpContext = httpContextAccessor.HttpContext;
        var user = httpContext?.User;
        var bg = httpContext is null ? backgroundContext.Current : null;

        bool hasAll;
        string allowedIds;

        if (bg is not null)
        {
            hasAll = rlsBypass.IsBypassActive ||
                     bg.Permissions.Contains(CorePermissions.TenantsAllRead) ||
                     bg.Permissions.Contains(CorePermissions.TenantsAllWrite);
            allowedIds = string.Join(',', bg.AllowedTenantIds);
        }
        else
        {
            hasAll = rlsBypass.IsBypassActive ||
                     (user?.Identity?.IsAuthenticated == true &&
                      user.FindAll(CorePermissions.ClaimType)
                          .Any(c => c.Value is CorePermissions.TenantsAllRead or CorePermissions.TenantsAllWrite));

            allowedIds = user?.Identity?.IsAuthenticated == true
                ? string.Join(',', user.FindAll(CorePermissions.AllowedTenantClaimType).Select(c => c.Value))
                : string.Empty;
        }

        var currentTenantId = string.Empty;
        if (httpContext?.Request.RouteValues.TryGetValue("tenantId", out var rawTenantId) == true &&
            Guid.TryParse(rawTenantId?.ToString(), out var parsedTenantId))
        {
            currentTenantId = parsedTenantId.ToString();
        }

        await using var cmd = connection.CreateCommand();
        cmd.CommandText =
            "SELECT set_config('app.all_tenants', @all, false), " +
            "set_config('app.allowed_tenants', @allowed, false), " +
            "set_config('app.current_tenant_id', @current, false);";

        AddParam(cmd, "@all", hasAll ? "true" : "false");
        AddParam(cmd, "@allowed", allowedIds);
        AddParam(cmd, "@current", currentTenantId);

        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static void AddParam(DbCommand cmd, string name, string value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }
}
