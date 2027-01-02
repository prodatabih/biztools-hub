using BizTools.Core.Contracts.Events;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Modules;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Modules.Bilans.Domain;
using BizTools.Modules.Bilans.Infrastructure.Ai;
using BizTools.Modules.Bilans.Infrastructure.Exports;
using BizTools.Modules.Bilans.Infrastructure.Ingestion;
using BizTools.Modules.Bilans.Infrastructure.Persistence;
using BizTools.Modules.Bilans.Mcp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BizTools.Modules.Bilans;

/// <summary>
/// Manifest i registracija Modula 1 — Analiza bilansa i BI/Kontroling (shema bilans, PostgreSQL RLS).
/// </summary>
public sealed class BilansModule : IBizToolsModule
{
    public string ModuleKey => BilansPermissions.ModuleKey;
    public string DisplayName => "Analiza bilansa i BI/Kontroling";
    public string Description => "Deterministički zakonski bilansi (FBiH/RS/BD), analitičke kartice, BI kontroling, budžeti, What-If i AI analitika.";
    public bool IsPublicAvailable => false;
    public bool DefaultEnabledForNewTenants => true;
    public IReadOnlyCollection<string> Permissions => BilansPermissions.All;
    public IReadOnlyCollection<string> DefaultReadPermissions => [BilansPermissions.SchemasAllRead];

    public IReadOnlyCollection<Type> McpToolTypes =>
    [
        typeof(McpPeriodTools),
        typeof(McpPolicyTools),
        typeof(McpTrialBalanceTools),
        typeof(McpMappingTools),
        typeof(McpReportTools),
        typeof(McpLedgerTools),
        typeof(McpImportTemplateTools),
        typeof(McpAnalyticsTools),
        typeof(McpManagementTools),
        typeof(McpBudgetTools),
        typeof(McpControllingTools),
        typeof(McpImportJobTools)
    ];

    public IReadOnlyCollection<Type> McpPromptTypes => [typeof(BilansMcpPrompts)];
    public IReadOnlyCollection<Type> McpResourceTypes => [typeof(BilansMcpResources)];

    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<BilansRlsConnectionInterceptor>();

        services.AddDbContext<BilansDbContext>((sp, options) =>
        {
            var connStr = configuration.GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(connStr))
                throw new InvalidOperationException("ConnectionStrings:DefaultConnection nije konfigurisan.");

            options.UseNpgsql(connStr, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BilansDbContext.Schema));
            options.AddInterceptors(sp.GetRequiredService<BilansRlsConnectionInterceptor>());
        });

        services.AddScoped<IBilansDbContext>(sp => sp.GetRequiredService<BilansDbContext>());
        services.AddScoped<ILedgerBulkStore, NpgsqlLedgerBulkStore>();

        // Platformski adapteri
        services.AddScoped<IBilansTenantScope, BilansTenantScopeAdapter>();
        services.AddScoped<IBilansAudit, BilansAuditAdapter>();

        // Parseri, izvozi i AI klijent
        services.AddSingleton<ITrialBalanceFileParser, TrialBalanceFileParser>();
        services.AddSingleton<ILedgerFileParser, LedgerFileParser>();
        services.AddSingleton<IBudgetFileParser, BudgetFileParser>();
        services.AddSingleton<IDocumentTextExtractor, DocumentTextExtractor>();
        services.AddSingleton<IStatementExporter, StatementExporter>();
        services.AddSingleton<IOfficialStatutoryExporter, OfficialStatutoryExporter>();
        services.AddSingleton<IPhase2Exporter, Phase2Exporter>();
        services.AddSingleton<IBoardPackExporter, BoardPackExporter>();
        services.AddHttpClient();
        services.AddScoped<IAiClient, ConfigurableAiClient>();

        // Aplikacijski servisi Modula 1 (Faze 1–5)
        services.AddScoped<FiscalPeriodService>();
        services.AddScoped<ImportTemplateService>();
        services.AddScoped<TrialBalanceService>();
        services.AddScoped<SchemaAndMappingService>();
        services.AddScoped<AccountingEngineService>();
        services.AddScoped<OfficialStatutoryReportService>();
        services.AddScoped<AccountingPolicyService>();
        services.AddScoped<LedgerService>();
        services.AddScoped<ManagementReportingService>();
        services.AddScoped<AnalyticsService>();
        services.AddScoped<ControllingService>();
        services.AddScoped<BudgetAndForecastService>();

        // Pozadinski poslovi uvoza (async queue + worker nezavisan od HTTP/MCP timeout-a)
        services.AddSingleton<BilansImportJobQueue>();
        services.AddScoped<BilansImportJobService>();
        services.AddHostedService<BilansImportJobWorker>();

        // Platformski provajderi (Dashboard, globalna pretraga i otvorene stavke za druge module)
        services.AddScoped<IDashboardWidgetProvider, BilansDashboardWidgetProvider>();
        services.AddScoped<ISearchProvider, BilansSearchProvider>();
        services.AddScoped<IOpenItemsProvider, BilansOpenItemsProvider>();

        // Event Bus handleri za in-app i e-mail obavještenja, podsjetnike i sinhronizaciju naziva konta
        services.AddScoped<IDomainEventHandler<TrialBalanceImportedEvent>, TrialBalanceImportedNotificationHandler>();
        services.AddScoped<IDomainEventHandler<AnomalyDetectedEvent>, AnomalyDetectedNotificationHandler>();
        services.AddScoped<IDomainEventHandler<FiscalPeriodLockedEvent>, FiscalPeriodLockedNotificationHandler>();
        services.AddScoped<IDomainEventHandler<LedgerImportedEvent>, LedgerImportedNotificationHandler>();
        services.AddScoped<IDomainEventHandler<CompanyAccountNameUpdatedEvent>, CompanyAccountNamePropagationHandler>();
    }

    public async Task MigrateAndSeedAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken = default)
    {
        var configuration = serviceProvider.GetRequiredService<IConfiguration>();
        var migrationConn = configuration.GetConnectionString("MigrationConnection");
        var defaultConn = configuration.GetConnectionString("DefaultConnection");
        var effectiveConn = !string.IsNullOrWhiteSpace(migrationConn) ? migrationConn : defaultConn;

        if (string.IsNullOrWhiteSpace(effectiveConn))
            return;

        await using (var conn = new Npgsql.NpgsqlConnection(effectiveConn))
        {
            await conn.OpenAsync(cancellationToken);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE SCHEMA IF NOT EXISTS \"{BilansDbContext.Schema}\";";
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        var options = new DbContextOptionsBuilder<BilansDbContext>()
            .UseNpgsql(effectiveConn, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BilansDbContext.Schema))
            .Options;

        await using var migDb = new BilansDbContext(options);
        await migDb.Database.MigrateAsync(cancellationToken);
        await EnsureRlsAndGrantsAsync(migDb, cancellationToken);
        await RecoverInterruptedImportJobsAsync(migDb, cancellationToken);
        await AopSchemaSeeder.SeedAsync(migDb, cancellationToken);
    }

    private static async Task RecoverInterruptedImportJobsAsync(BilansDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql())
            return;

        const string sql = """
            UPDATE bilans.import_jobs
            SET "Status" = 'Failed',
                "Stage" = 'Prekinuto restartom servera',
                "ErrorMessage" = 'Obrada uvoza je prekinuta zbog restarta servera. Pokrenite uvoz ponovo za isti fajl.',
                "CompletedAt" = now()
            WHERE "Status" IN ('Queued', 'Running');
            """;

        await db.Database.ExecuteSqlRawAsync(sql, ct);
    }

    private static async Task EnsureRlsAndGrantsAsync(BilansDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql())
            return;

        const string sql = """
            DO $$
            DECLARE
                tbl text;
            BEGIN
                -- Strogo tenant-izolovane tabele (TenantId NOT NULL)
                FOREACH tbl IN ARRAY ARRAY[
                    'fiscal_periods',
                    'trial_balance_imports',
                    'trial_balance_lines',
                    'report_snapshots',
                    'accounting_policies',
                    'ledger_entries',
                    'import_jobs',
                    'financial_notes',
                    'saved_analyses',
                    'management_pnl_rules',
                    'anomaly_reviews',
                    'kpi_threshold_configs',
                    'budget_versions',
                    'budget_lines',
                    'what_if_scenarios',
                    'controlling_dimensions',
                    'overhead_allocation_rules'
                ]
                LOOP
                    EXECUTE format('ALTER TABLE bilans.%I ENABLE ROW LEVEL SECURITY', tbl);
                    EXECUTE format('ALTER TABLE bilans.%I FORCE ROW LEVEL SECURITY', tbl);

                    IF NOT EXISTS (
                        SELECT 1 FROM pg_policies
                        WHERE schemaname = 'bilans' AND tablename = tbl AND policyname = tbl || '_rls_isolation'
                    ) THEN
                        EXECUTE format(
                            'CREATE POLICY %I ON bilans.%I USING (current_setting(''app.all_tenants'', true) = ''true'' OR ("TenantId"::text = ANY (string_to_array(coalesce(current_setting(''app.allowed_tenants'', true), ''''), '','')) AND (coalesce(current_setting(''app.current_tenant_id'', true), '''') = '''' OR "TenantId"::text = current_setting(''app.current_tenant_id'', true)))) WITH CHECK (current_setting(''app.all_tenants'', true) = ''true'' OR "TenantId"::text = ANY (string_to_array(coalesce(current_setting(''app.allowed_tenants'', true), ''''), '','')))',
                            tbl || '_rls_isolation', tbl
                        );
                    END IF;
                END LOOP;

                -- Tabele sa opcionim sistemskim pravilima (TenantId IS NULL = sistemski šablon/pravilo)
                FOREACH tbl IN ARRAY ARRAY[
                    'import_templates',
                    'account_mappings'
                ]
                LOOP
                    EXECUTE format('ALTER TABLE bilans.%I ENABLE ROW LEVEL SECURITY', tbl);
                    EXECUTE format('ALTER TABLE bilans.%I FORCE ROW LEVEL SECURITY', tbl);

                    IF NOT EXISTS (
                        SELECT 1 FROM pg_policies
                        WHERE schemaname = 'bilans' AND tablename = tbl AND policyname = tbl || '_rls_isolation'
                    ) THEN
                        EXECUTE format(
                            'CREATE POLICY %I ON bilans.%I USING ("TenantId" IS NULL OR current_setting(''app.all_tenants'', true) = ''true'' OR ("TenantId"::text = ANY (string_to_array(coalesce(current_setting(''app.allowed_tenants'', true), ''''), '','')) AND (coalesce(current_setting(''app.current_tenant_id'', true), '''') = '''' OR "TenantId"::text = current_setting(''app.current_tenant_id'', true)))) WITH CHECK (current_setting(''app.all_tenants'', true) = ''true'' OR ("TenantId" IS NOT NULL AND "TenantId"::text = ANY (string_to_array(coalesce(current_setting(''app.allowed_tenants'', true), ''''), '',''))))',
                            tbl || '_rls_isolation', tbl
                        );
                    END IF;
                END LOOP;

                IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'biztools_app') THEN
                    GRANT USAGE ON SCHEMA bilans TO biztools_app;
                    GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA bilans TO biztools_app;
                    GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA bilans TO biztools_app;
                END IF;
            END
            $$;
            """;

        await db.Database.ExecuteSqlRawAsync(sql, ct);
    }
}
