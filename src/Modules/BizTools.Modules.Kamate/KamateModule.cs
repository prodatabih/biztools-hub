using BizTools.Core.Contracts.Events;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Modules;
using BizTools.Modules.Kamate.Application.Services;
using BizTools.Modules.Kamate.Domain;
using BizTools.Modules.Kamate.Infrastructure.Exports;
using BizTools.Modules.Kamate.Infrastructure.Ingestion;
using BizTools.Modules.Kamate.Infrastructure.Persistence;
using BizTools.Modules.Kamate.Mcp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BizTools.Modules.Kamate;

/// <summary>
/// Manifest i registracija Modula 2 — Kamatni list i Planer kredita (shema kamate, PostgreSQL RLS).
/// </summary>
public sealed class KamateModule : IBizToolsModule
{
    public string ModuleKey => KamatePermissions.ModuleKey;
    public string DisplayName => "Kamatni list i Planer kredita";
    public string Description => "Deterministički obračun zatezne i ugovorne kamate (FBiH/RS/BD) i planer kredita sa stvarnim EKS-om.";
    public bool IsPublicAvailable => true;
    public bool DefaultEnabledForNewTenants => true;
    public IReadOnlyCollection<string> Permissions => KamatePermissions.All;

    public IReadOnlyCollection<Type> McpToolTypes =>
    [
        typeof(McpKamateTools),
        typeof(McpKreditTools)
    ];

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<KamateRlsConnectionInterceptor>();

        services.AddDbContext<KamateDbContext>((sp, options) =>
        {
            var connStr = configuration.GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(connStr))
                throw new InvalidOperationException("ConnectionStrings:DefaultConnection nije konfigurisan.");

            options.UseNpgsql(connStr, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", KamateDbContext.Schema));
            options.AddInterceptors(sp.GetRequiredService<KamateRlsConnectionInterceptor>());
        });

        services.AddSingleton<InterestItemsFileParser>();
        services.AddSingleton<InterestStatementExporter>();
        services.AddSingleton<LoanPlanExporter>();

        services.AddScoped<InterestCaseService>();
        services.AddScoped<LoanPlanService>();
        services.AddScoped<ILoanScheduleProvider>(sp => sp.GetRequiredService<LoanPlanService>());
        services.AddScoped<IDashboardWidgetProvider, KamateDashboardWidgetProvider>();
        services.AddScoped<ISearchProvider, KamateSearchProvider>();

        // Event Bus handleri za in-app i e-mail obavještenja
        services.AddScoped<IDomainEventHandler<InterestCaseCalculatedEvent>, InterestCaseCalculatedNotificationHandler>();
        services.AddScoped<IDomainEventHandler<LoanPlanSavedEvent>, LoanPlanSavedNotificationHandler>();
    }

    public async Task MigrateAndSeedAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken = default)
    {
        var configuration = serviceProvider.GetRequiredService<IConfiguration>();
        var migrationConn = configuration.GetConnectionString("MigrationConnection");
        var defaultConn = configuration.GetConnectionString("DefaultConnection");
        var effectiveConn = !string.IsNullOrWhiteSpace(migrationConn) ? migrationConn : defaultConn;

        if (string.IsNullOrWhiteSpace(effectiveConn))
            return;

        // Osiguraj shemu 'kamate'
        await using (var conn = new Npgsql.NpgsqlConnection(effectiveConn))
        {
            await conn.OpenAsync(cancellationToken);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE SCHEMA IF NOT EXISTS \"{KamateDbContext.Schema}\";";
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        var options = new DbContextOptionsBuilder<KamateDbContext>()
            .UseNpgsql(effectiveConn, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", KamateDbContext.Schema))
            .Options;

        await using var migDb = new KamateDbContext(options);
        await migDb.Database.MigrateAsync(cancellationToken);
        await EnsureRlsAndGrantsAsync(migDb, cancellationToken);
    }

    private static async Task EnsureRlsAndGrantsAsync(KamateDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql())
            return;

        const string sql = """
            DO $$
            DECLARE
                tbl text;
            BEGIN
                FOREACH tbl IN ARRAY ARRAY[
                    'interest_cases',
                    'interest_invoices',
                    'interest_payments',
                    'interest_expenses',
                    'loan_plans',
                    'loan_extra_payments',
                    'loan_rate_phases'
                ]
                LOOP
                    EXECUTE format('ALTER TABLE kamate.%I ENABLE ROW LEVEL SECURITY', tbl);
                    EXECUTE format('ALTER TABLE kamate.%I FORCE ROW LEVEL SECURITY', tbl);

                    IF NOT EXISTS (
                        SELECT 1 FROM pg_policies
                        WHERE schemaname = 'kamate' AND tablename = tbl AND policyname = tbl || '_rls_isolation'
                    ) THEN
                        EXECUTE format(
                            'CREATE POLICY %I ON kamate.%I USING (current_setting(''app.all_tenants'', true) = ''true'' OR ("TenantId"::text = ANY (string_to_array(coalesce(current_setting(''app.allowed_tenants'', true), ''''), '','')) AND (coalesce(current_setting(''app.current_tenant_id'', true), '''') = '''' OR "TenantId"::text = current_setting(''app.current_tenant_id'', true)))) WITH CHECK (current_setting(''app.all_tenants'', true) = ''true'' OR "TenantId"::text = ANY (string_to_array(coalesce(current_setting(''app.allowed_tenants'', true), ''''), '','')))',
                            tbl || '_rls_isolation', tbl
                        );
                    END IF;
                END LOOP;

                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'biztools_app') THEN
                    GRANT USAGE ON SCHEMA kamate TO biztools_app;
                    GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA kamate TO biztools_app;
                    GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA kamate TO biztools_app;
                END IF;
            END
            $$;
            """;

        await db.Database.ExecuteSqlRawAsync(sql, ct);
    }
}
