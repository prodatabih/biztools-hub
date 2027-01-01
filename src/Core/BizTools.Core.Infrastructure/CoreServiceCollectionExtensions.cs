using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Platform;
using BizTools.Core.Application.Services;
using BizTools.Core.Contracts.Accounts;
using BizTools.Core.Contracts.Events;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Partners;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Infrastructure.Ai;
using BizTools.Core.Infrastructure.Email;
using BizTools.Core.Infrastructure.Persistence;
using BizTools.Core.Infrastructure.Security;
using BizTools.Core.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BizTools.Core.Infrastructure;

public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddBizToolsCore(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddHttpContextAccessor();

        services.AddSingleton<IRlsBypassAccessor, RlsBypassAccessor>();
        services.AddSingleton<PostgresRlsConnectionInterceptor>();
        services.AddSingleton<IRlsContextProvider>(sp => sp.GetRequiredService<PostgresRlsConnectionInterceptor>());

        services.AddDbContext<CoreDbContext>((sp, options) =>
        {
            var connStr = configuration.GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(connStr))
                throw new InvalidOperationException("ConnectionStrings:DefaultConnection nije konfigurisan.");

            options.UseNpgsql(connStr, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", CoreDbContext.Schema));
            options.AddInterceptors(sp.GetRequiredService<PostgresRlsConnectionInterceptor>());
        });

        services.AddScoped<ICoreDbContext>(sp => sp.GetRequiredService<CoreDbContext>());

        services.AddIdentity<AppUser, AppRole>(options =>
            {
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.User.RequireUniqueEmail = true;
            })
            .AddEntityFrameworkStores<CoreDbContext>()
            .AddDefaultTokenProviders();

        services.AddScoped<IUserClaimsPrincipalFactory<AppUser>, AppUserClaimsPrincipalFactory>();

        services.AddSingleton<ModuleRegistry>();
        services.AddSingleton<PermissionRegistry>();
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();

        services.AddScoped<IEventBus, InProcessEventBus>();
        services.AddScoped<TenantScopeService>();
        services.AddScoped<ITenantScopeGuard>(sp => sp.GetRequiredService<TenantScopeService>());
        services.AddScoped<IModuleEntitlementService, ModuleEntitlementService>();

        services.AddScoped<AuditService>();
        services.AddScoped<IAuditWriter>(sp => sp.GetRequiredService<AuditService>());

        services.AddScoped<NotificationService>();
        services.AddScoped<INotificationWriter>(sp => sp.GetRequiredService<NotificationService>());

        services.AddScoped<TenantService>();
        services.AddScoped<PartnerService>();
        services.AddScoped<IPartnerService>(sp => sp.GetRequiredService<PartnerService>());
        services.AddScoped<IPartnerResolver>(sp => sp.GetRequiredService<PartnerService>());

        services.AddScoped<ChartOfAccountsService>();
        services.AddScoped<IChartOfAccountsService>(sp => sp.GetRequiredService<ChartOfAccountsService>());

        services.AddScoped<RegulatoryService>();
        services.AddScoped<IRegulatoryRateService>(sp => sp.GetRequiredService<RegulatoryService>());

        services.AddDataProtection();
        services.AddHttpClient();
        services.AddSingleton<BackgroundExecutionContext>();
        services.AddSingleton<IBackgroundExecutionContext>(sp => sp.GetRequiredService<BackgroundExecutionContext>());
        services.AddSingleton<IPlatformAiClient, PlatformAiClient>();
        services.AddScoped<AiSettingsService>();
        services.AddScoped<ChatFileInboxService>();
        services.AddScoped<IPlatformFileInbox>(sp => sp.GetRequiredService<ChatFileInboxService>());

        services.AddScoped<McpTokenService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<SearchService>();
        services.AddScoped<IAdminService, AdminService>();
        services.AddSingleton<IEmailSender, SmtpEmailSenderService>();

        return services;
    }

    /// <summary>
    /// Jednolinijska registracija poslovnog modula u Host-u (02_Pravila_Programiranja.md §1.3).
    /// </summary>
    public static IServiceCollection AddBizToolsModule<TModule>(
        this IServiceCollection services,
        IConfiguration configuration)
        where TModule : class, IBizToolsModule, new()
    {
        var module = new TModule();
        services.AddSingleton<IBizToolsModule>(module);
        module.RegisterServices(services, configuration);
        return services;
    }
}
