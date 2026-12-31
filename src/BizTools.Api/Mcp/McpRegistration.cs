using System.Threading.RateLimiting;
using BizTools.Api.Mcp.Tools;
using BizTools.Api.Security;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Domain.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.RateLimiting;

namespace BizTools.Api.Mcp;

public static class McpRegistration
{
    public const string McpPolicyName = "Mcp";
    public const string McpRateLimitPolicyName = "mcp";
    public const string PublicCalcRateLimitPolicyName = "public-calc";

    public const string ServerInstructions =
        "BizTools OS je jedinstvena modularna poslovna platforma za BiH (firme, poslovni partneri, kontni plan, regulatorne stope i aktivni poslovni moduli). " +
        "Odgovaraj na bosanskom jeziku (ijekavica). " +
        "Zapise korisniku navodi nazivom i šifrom/oznakom, a interne UUID identifikatore ne prikazuj osim ako korisnik izričito ne traži. " +
        "Za današnji datum, aktivne module i prava pozovi alat ko_sam_ja. " +
        "Kad alat odbije poziv zbog nedostatka prava ili isključenog modula, ne pokušavaj zaobići drugim alatom. " +
        "Liste su ograničene na 500 redova — ako postoji napomena o skraćenju, suzi filter. " +
        "Prije SVAKOG alata koji upisuje, mijenja ili briše pokaži korisniku tačno šta se mijenja (staro i novo) i traži izričitu potvrdu. Bez potvrde ne pozivaj.";

    public static IServiceCollection AddBizToolsMcp(this IServiceCollection services)
    {
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, McpTokenAuthenticationHandler>(
                McpTokenAuthenticationHandler.SchemeName, _ => { });

        services.AddAuthorizationBuilder()
            .AddPolicy(McpPolicyName, policy =>
            {
                policy.AuthenticationSchemes.Clear();
                policy.AddAuthenticationSchemes(McpTokenAuthenticationHandler.SchemeName);
                policy.RequireAuthenticatedUser();
                policy.RequireClaim(CorePermissions.ClaimType, CorePermissions.McpUse);
            });

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(McpRateLimitPolicyName, httpContext =>
            {
                var partitionKey = httpContext.User.FindFirst(HttpCurrentUser.McpTokenIdClaimType)?.Value
                    ?? httpContext.Connection.RemoteIpAddress?.ToString()
                    ?? "anonymous";

                return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 60,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
            });

            options.AddPolicy(PublicCalcRateLimitPolicyName, httpContext =>
            {
                var partitionKey = httpContext.Connection.RemoteIpAddress?.ToString() ?? "anonymous";
                return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 60,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
            });
        });

        services.AddScoped<McpToolRunner>();
        services.AddScoped<IMcpToolRunner>(sp => sp.GetRequiredService<McpToolRunner>());
        services.AddScoped<McpOAuthService>();

        var mcpBuilder = services.AddMcpServer(o =>
            {
                o.ServerInfo = new()
                {
                    Name = "biztools-os",
                    Title = "BizTools OS",
                    Version = "1.0.0"
                };
                o.ServerInstructions = ServerInstructions;
            })
            .WithHttpTransport(o => o.Stateless = true)
            .AddAuthorizationFilters()
            .WithTools<McpGeneralTools>(McpOutput.Json)
            .WithTools<McpTenantTools>(McpOutput.Json)
            .WithTools<McpPartnerTools>(McpOutput.Json)
            .WithTools<McpAccountTools>(McpOutput.Json)
            .WithTools<McpRegulatoryTools>(McpOutput.Json)
            .WithTools<McpAdminTools>(McpOutput.Json)
            .WithTools<McpAuditTools>(McpOutput.Json)
            .WithTools<McpChatFileTools>(McpOutput.Json);

        // Automatska registracija MCP alata, promptova i resursa svih registrovanih IBizToolsModule modula
        var registeredModules = services
            .Where(sd => sd.ServiceType == typeof(IBizToolsModule) && sd.ImplementationInstance is IBizToolsModule)
            .Select(sd => (IBizToolsModule)sd.ImplementationInstance!)
            .ToArray();

        var moduleToolTypes = registeredModules.SelectMany(m => m.McpToolTypes).Distinct().ToArray();
        if (moduleToolTypes.Length > 0)
        {
            mcpBuilder.WithTools(toolTypes: moduleToolTypes, serializerOptions: McpOutput.Json);
        }

        var modulePromptTypes = registeredModules.SelectMany(m => m.McpPromptTypes).Distinct().ToArray();
        if (modulePromptTypes.Length > 0)
        {
            mcpBuilder.WithPrompts(promptTypes: modulePromptTypes, serializerOptions: McpOutput.Json);
        }

        var moduleResourceTypes = registeredModules.SelectMany(m => m.McpResourceTypes).Distinct().ToArray();
        if (moduleResourceTypes.Length > 0)
        {
            mcpBuilder.WithResources((IEnumerable<Type>)moduleResourceTypes);
        }

        return services;
    }
}
