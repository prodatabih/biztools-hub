using System.Text.Json.Serialization;
using BizTools.Api.Mcp;
using BizTools.Api.Middleware;
using BizTools.Api.Security;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Infrastructure;
using BizTools.Core.Infrastructure.Persistence;
using BizTools.Modules.Bilans;
using BizTools.Modules.Kamate;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 110L * 1024 * 1024;
});

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddBizToolsCore(builder.Configuration);

// Jednolinijska registracija poslovnih modula
builder.Services.AddBizToolsModule<BilansModule>(builder.Configuration);
builder.Services.AddBizToolsModule<KamateModule>(builder.Configuration);

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "BizTools.Auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromHours(12);
    options.Events.OnRedirectToLogin = ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/mcp"))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }
        ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/mcp"))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }
        ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    };
});

builder.Services.AddBizToolsMcp();
builder.Services.AddScoped<BizTools.Api.Services.AiChatService>();

var mvcBuilder = builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

foreach (var modInstance in builder.Services
    .Where(sd => sd.ServiceType == typeof(BizTools.Core.Contracts.Modules.IBizToolsModule) && sd.ImplementationInstance is BizTools.Core.Contracts.Modules.IBizToolsModule)
    .Select(sd => (BizTools.Core.Contracts.Modules.IBizToolsModule)sd.ImplementationInstance!)
    .DistinctBy(m => m.GetType().Assembly))
{
    mvcBuilder.AddApplicationPart(modInstance.GetType().Assembly);
}

var app = builder.Build();

// Automatsko pokretanje migracija, RLS politika i seed-a pri startu aplikacije
var skipStartupMigration = app.Configuration.GetValue<bool>("Startup:SkipMigrationAndSeed");
if (!skipStartupMigration)
{
    await CoreDbSeeder.MigrateAndSeedAllAsync(app.Services, app.Environment.IsDevelopment());
}

app.UseForwardedHeaders();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<DomainExceptionMiddleware>();

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseMiddleware<MustChangePasswordMiddleware>();
app.UseMiddleware<TenantModuleGuardMiddleware>();

app.MapControllers();
app.MapMcp("/mcp")
    .RequireAuthorization(McpRegistration.McpPolicyName)
    .RequireRateLimiting(McpRegistration.McpRateLimitPolicyName);

app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
