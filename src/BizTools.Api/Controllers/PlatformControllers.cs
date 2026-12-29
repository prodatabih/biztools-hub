using BizTools.Core.Application.Dtos;
using BizTools.Core.Application.Platform;
using BizTools.Core.Application.Services;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Contracts.Security;
using BizTools.Core.Domain.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Reflection;

namespace BizTools.Api.Controllers;

[ApiController]
[Route("api/v1/audit")]
public sealed class AuditController(AuditService auditService) : ControllerBase
{
    [HttpGet("logs")]
    [HasPermission(CorePermissions.AuditAllRead)]
    public async Task<ActionResult<IReadOnlyList<AuditLogDto>>> QueryAuditLogs(
        [FromQuery] Guid? tenantId = null,
        [FromQuery] string? moduleKey = null,
        [FromQuery] string? action = null,
        [FromQuery] string? search = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] int limit = 200,
        CancellationToken ct = default) =>
        Ok(await auditService.QueryAuditLogsAsync(new AuditLogFilter(tenantId, moduleKey, action, search, from, to, limit), ct));

    [HttpGet("mcp-calls")]
    [HasPermission(CorePermissions.AuditAllRead)]
    public async Task<ActionResult<IReadOnlyList<McpCallLogDto>>> QueryMcpCalls(
        [FromQuery] string? toolName = null,
        [FromQuery] string? userEmail = null,
        [FromQuery] string? outcome = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] int limit = 200,
        CancellationToken ct = default) =>
        Ok(await auditService.QueryMcpCallsAsync(new McpCallLogFilter(toolName, userEmail, outcome, from, to, limit), ct));
}

[ApiController]
[Route("api/v1/dashboard")]
public sealed class DashboardController(
    DashboardService dashboardService,
    ModuleRegistry moduleRegistry,
    NotificationService notificationService) : ControllerBase
{
    [HttpGet]
    [Authorize]
    public async Task<ActionResult<DashboardSummaryDto>> GetSummary(
        [FromQuery] Guid? tenantId = null,
        CancellationToken ct = default) =>
        Ok(await dashboardService.GetSummaryAsync(tenantId, ct));

    [HttpGet("modules")]
    [Authorize]
    public ActionResult<IReadOnlyList<ModuleDescriptor>> ListModules() =>
        Ok(moduleRegistry.All);

    [HttpGet("notifications")]
    [Authorize]
    public async Task<ActionResult<IReadOnlyList<NotificationDto>>> ListNotifications(
        [FromQuery] bool unreadOnly = false,
        [FromQuery] int limit = 100,
        CancellationToken ct = default) =>
        Ok(await notificationService.ListMineAsync(unreadOnly, limit, ct));

    [HttpPost("notifications/{notificationId:guid}/read")]
    [Authorize]
    public async Task<IActionResult> MarkNotificationRead(Guid notificationId, CancellationToken ct = default)
    {
        await notificationService.MarkAsReadAsync(notificationId, ct);
        return NoContent();
    }
}

[ApiController]
[Route("api/v1/search")]
public sealed class SearchController(SearchService searchService) : ControllerBase
{
    [HttpGet]
    [Authorize]
    public async Task<ActionResult<IReadOnlyList<SearchHitDto>>> Search(
        [FromQuery] string q,
        [FromQuery] Guid? tenantId = null,
        [FromQuery] int maxResults = 30,
        CancellationToken ct = default) =>
        Ok(await searchService.SearchAsync(tenantId, q, maxResults, ct));
}

[ApiController]
[Route("api/v1/mcp")]
public sealed class McpController(
    McpTokenService tokenService,
    ICurrentUser currentUser) : ControllerBase
{
    public sealed record CreateMcpTokenRequest(string Name);
    public sealed record AvailableMcpToolDto(string Name, string Title, string Description, bool ReadOnly, bool Destructive);

    [HttpGet("tokens")]
    [HasPermission(CorePermissions.McpUse)]
    [NoMcp("Pregled ličnih MCP tokena obavlja se isključivo na ekranu Pristup iz chata.")]
    public async Task<ActionResult<IReadOnlyList<McpTokenDto>>> ListTokens(
        [FromQuery] bool allUsers = false,
        CancellationToken ct = default) =>
        Ok(await tokenService.ListTokensAsync(allUsers, ct));

    [HttpPost("tokens")]
    [HasPermission(CorePermissions.McpUse)]
    [NoMcp("Kreiranje MCP tokena nije dozvoljeno kroz chat jer chat ne smije sebi izdavati nove tokene.")]
    public async Task<ActionResult<CreatedMcpTokenDto>> CreateToken(
        [FromBody] CreateMcpTokenRequest request,
        CancellationToken ct = default) =>
        Ok(await tokenService.CreateTokenAsync(request.Name, ct));

    [HttpDelete("tokens/{tokenId:guid}")]
    [HasPermission(CorePermissions.McpUse)]
    [NoMcp("Opoziv MCP tokena obavlja korisnik ili administrator kroz web aplikaciju.")]
    public async Task<IActionResult> RevokeToken(Guid tokenId, CancellationToken ct = default)
    {
        await tokenService.RevokeTokenAsync(tokenId, ct);
        return NoContent();
    }

    [HttpGet("tools")]
    [HasPermission(CorePermissions.McpUse)]
    [NoMcp("Ekran Pristup iz chata koristi ovu listu alata po pravima korisnika; AI klijent koristi standardni MCP tools/list.")]
    public ActionResult<IReadOnlyList<AvailableMcpToolDto>> ListAvailableTools()
    {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a =>
            {
                var n = a.GetName().Name ?? string.Empty;
                return n.Equals("BizTools.Api", StringComparison.OrdinalIgnoreCase)
                       || n.StartsWith("BizTools.Modules.", StringComparison.OrdinalIgnoreCase);
            });

        var result = new List<AvailableMcpToolDto>();
        foreach (var asm in assemblies)
        {
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t is not null).ToArray()!; }

            foreach (var type in types.Where(t => !t.IsAbstract && t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null))
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    var toolAttr = method.GetCustomAttribute<McpServerToolAttribute>();
                    if (toolAttr is null) continue;

                    if (!UserSatisfiesToolPermissions(type, method, currentUser))
                        continue;

                    var desc = method.GetCustomAttribute<DescriptionAttribute>()?.Description ?? string.Empty;
                    result.Add(new AvailableMcpToolDto(
                        toolAttr.Name ?? method.Name,
                        toolAttr.Title ?? toolAttr.Name ?? method.Name,
                        desc,
                        toolAttr.ReadOnly,
                        toolAttr.Destructive));
                }
            }
        }

        return Ok(result.OrderBy(t => t.Name, StringComparer.Ordinal).ToList());
    }

    private static bool UserSatisfiesToolPermissions(Type type, MethodInfo method, ICurrentUser user)
    {
        foreach (var p in type.GetCustomAttributes<HasPermissionAttribute>(true).Concat(method.GetCustomAttributes<HasPermissionAttribute>(true)))
        {
            if (!user.HasPermission(p.Permission))
                return false;
        }

        foreach (var any in type.GetCustomAttributes<HasAnyPermissionAttribute>(true).Concat(method.GetCustomAttributes<HasAnyPermissionAttribute>(true)))
        {
            if (!any.PermissionsList.Any(user.HasPermission))
                return false;
        }

        return true;
    }
}
