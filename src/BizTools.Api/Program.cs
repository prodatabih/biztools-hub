using System.Text.Json.Serialization;
using BizTools.Api.Mcp;
using BizTools.Api.Middleware;
using BizTools.Api.Security;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Infrastructure;
using BizTools.Core.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddBizToolsCore(builder.Configuration);

// Ovdje se u Fazi 2 i 3 jednolinijski dodaju moduli:
// builder.Services.AddBizToolsModule<KamateModule>(builder.Configuration);
// builder.Services.AddBizToolsModule<BilansModule>(builder.Configuration);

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

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

var app = builder.Build();

// Automatsko pokretanje migracija, RLS politika i seed-a pri startu aplikacije
var skipStartupMigration = app.Configuration.GetValue<bool>("Startup:SkipMigrationAndSeed");
if (!skipStartupMigration)
{
    await CoreDbSeeder.MigrateAndSeedAllAsync(app.Services, app.Environment.IsDevelopment());
}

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
