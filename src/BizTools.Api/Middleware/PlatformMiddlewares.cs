using System.Text.Json;
using BizTools.Api.Security;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace BizTools.Api.Middleware;

/// <summary>
/// Osigurava X-Correlation-Id na svakom zahtjevu i odgovoru (RFC 7807 / skill-neapp §5).
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[HeaderName].FirstOrDefault();
        var correlationId = !string.IsNullOrWhiteSpace(incoming) && incoming.Length <= 64
            ? incoming.Trim()
            : Guid.NewGuid().ToString("N")[..16];

        context.Items[HttpCurrentUser.CorrelationIdItemKey] = correlationId;
        context.TraceIdentifier = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        await next(context);
    }
}

/// <summary>
/// Pretvara DomainException i neuhvaćene greške u RFC 7807 ProblemDetails sa poljima code i correlationId.
/// Stack trace nikada ne izlazi iz procesa.
/// </summary>
public sealed class DomainExceptionMiddleware(
    RequestDelegate next,
    ILogger<DomainExceptionMiddleware> logger)
{
    private static readonly JsonSerializerOptions ProblemJsonOptions = new(JsonSerializerDefaults.Web);

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (DomainException ex)
        {
            await WriteProblemAsync(context, ex.StatusCode, ex.Code, ex.Message);
        }
        catch (Exception ex)
        {
            var corrId = context.TraceIdentifier;
            logger.LogError(ex, "Neuhvaćena greška na serveru ({CorrelationId})", corrId);
            await WriteProblemAsync(
                context,
                StatusCodes.Status500InternalServerError,
                "server.internal_error",
                "Došlo je do neočekivane greške na serveru. Pokušajte ponovo ili kontaktirajte podršku sa oznakom zahtjeva.");
        }
    }

    internal static async Task WriteProblemAsync(HttpContext context, int statusCode, string code, string detail)
    {
        if (context.Response.HasStarted)
            return;

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json; charset=utf-8";

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = statusCode switch
            {
                400 => "Neispravan zahtjev",
                401 => "Prijava je obavezna",
                403 => "Nemate dozvolu za ovu radnju",
                404 => "Traženi zapis nije pronađen",
                409 => "Konflikt podataka",
                412 => "Preduvjet nije ispunjen",
                _ => "Greška na serveru"
            },
            Detail = detail,
            Instance = context.Request.Path
        };
        problem.Extensions["code"] = code;
        problem.Extensions["correlationId"] = context.TraceIdentifier;

        await context.Response.WriteAsync(JsonSerializer.Serialize(problem, ProblemJsonOptions));
    }
}

/// <summary>
/// Serverska brana: korisnik sa MustChangePassword == true može pozivati samo auth endpointe dok ne promijeni lozinku.
/// </summary>
public sealed class MustChangePasswordMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (path.StartsWith("/api/v1/", StringComparison.OrdinalIgnoreCase) &&
            !path.StartsWith("/api/v1/auth/", StringComparison.OrdinalIgnoreCase) &&
            !path.StartsWith("/api/v1/public/", StringComparison.OrdinalIgnoreCase) &&
            !path.Equals("/api/v1/health", StringComparison.OrdinalIgnoreCase) &&
            context.User.Identity?.IsAuthenticated == true)
        {
            var mustChange = string.Equals(
                context.User.FindFirst(AppUserClaimsPrincipalFactory.MustChangePasswordClaimType)?.Value,
                "true",
                StringComparison.OrdinalIgnoreCase);

            if (mustChange)
            {
                await DomainExceptionMiddleware.WriteProblemAsync(
                    context,
                    StatusCodes.Status403Forbidden,
                    "auth.must_change_password",
                    "Prije nastavka rada morate promijeniti svoju lozinku.");
                return;
            }
        }

        await next(context);
    }
}

/// <summary>
/// Serverska brana za [RequiresModule]: odbija zahtjev sa 403 ako traženi modul nije uključen za firmu (tenantId).
/// </summary>
public sealed class TenantModuleGuardMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IModuleEntitlementService entitlementService)
    {
        var endpoint = context.GetEndpoint();
        var requiredModules = endpoint?.Metadata.GetOrderedMetadata<RequiresModuleAttribute>();

        if (requiredModules is { Count: > 0 })
        {
            Guid tenantId = Guid.Empty;
            var hasTenant =
                (context.Request.RouteValues.TryGetValue("tenantId", out var rawTenantId) &&
                 Guid.TryParse(rawTenantId?.ToString(), out tenantId)) ||
                (context.Request.Query.TryGetValue("tenantId", out var qTenantId) &&
                 Guid.TryParse(qTenantId.FirstOrDefault(), out tenantId));

            if (hasTenant)
            {
                foreach (var attr in requiredModules)
                {
                    var enabled = await entitlementService.IsModuleEnabledAsync(tenantId, attr.ModuleKey, context.RequestAborted);
                    if (!enabled)
                    {
                        await DomainExceptionMiddleware.WriteProblemAsync(
                            context,
                            StatusCodes.Status403Forbidden,
                            "module.disabled",
                            $"Modul '{attr.ModuleKey}' nije uključen za odabranu firmu.");
                        return;
                    }
                }
            }
        }

        await next(context);
    }
}
