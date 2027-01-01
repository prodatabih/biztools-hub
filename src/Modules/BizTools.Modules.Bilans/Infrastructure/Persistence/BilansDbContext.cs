using System.Data.Common;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Modules.Bilans.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BizTools.Modules.Bilans.Infrastructure.Persistence;

/// <summary>
/// Izolovani EF Core kontekst Modula 1 (Analiza bilansa i BI/Kontroling).
/// Sva tabela živi u PostgreSQL shemi 'bilans' pod FORCE ROW LEVEL SECURITY.
/// </summary>
public sealed class BilansDbContext(DbContextOptions<BilansDbContext> options)
    : DbContext(options), IBilansDbContext
{
    public const string Schema = "bilans";

    // Faza 1: Računovodstveno jezgro
    public DbSet<FiscalPeriod> FiscalPeriods => Set<FiscalPeriod>();
    public DbSet<ImportTemplate> ImportTemplates => Set<ImportTemplate>();
    public DbSet<TrialBalanceImport> TrialBalanceImports => Set<TrialBalanceImport>();
    public DbSet<TrialBalanceLine> TrialBalanceLines => Set<TrialBalanceLine>();
    public DbSet<ReportSchema> ReportSchemas => Set<ReportSchema>();
    public DbSet<ReportSchemaLine> ReportSchemaLines => Set<ReportSchemaLine>();
    public DbSet<AccountMapping> AccountMappings => Set<AccountMapping>();
    public DbSet<ReportSnapshot> ReportSnapshots => Set<ReportSnapshot>();

    // Faza 2: Politike, kartice konta i bilješke
    public DbSet<AccountingPolicy> AccountingPolicies => Set<AccountingPolicy>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<ImportJob> ImportJobs => Set<ImportJob>();
    public DbSet<FinancialNotesDraft> FinancialNotes => Set<FinancialNotesDraft>();

    // Faza 3: Ad-hoc analitika
    public DbSet<SavedAnalysis> SavedAnalyses => Set<SavedAnalysis>();

    // Faza 5: BI / Kontroling, budžeti, forecast i dimenzije
    public DbSet<ManagementPnlRule> ManagementPnlRules => Set<ManagementPnlRule>();
    public DbSet<AnomalyReview> AnomalyReviews => Set<AnomalyReview>();
    public DbSet<KpiThresholdConfig> KpiThresholdConfigs => Set<KpiThresholdConfig>();
    public DbSet<BudgetVersion> BudgetVersions => Set<BudgetVersion>();
    public DbSet<BudgetLine> BudgetLines => Set<BudgetLine>();
    public DbSet<WhatIfScenario> WhatIfScenarios => Set<WhatIfScenario>();
    public DbSet<ControllingDimension> ControllingDimensions => Set<ControllingDimension>();
    public DbSet<OverheadAllocationRule> OverheadAllocationRules => Set<OverheadAllocationRule>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);

        // ─── Faza 1 entiteti ──────────────────────────────────────────────────────────

        builder.Entity<FiscalPeriod>(e =>
        {
            e.ToTable("fiscal_periods");
            e.HasKey(p => p.Id);
            e.HasIndex(p => new { p.TenantId, p.Year, p.Month }).IsUnique();
        });

        builder.Entity<ImportTemplate>(e =>
        {
            e.ToTable("import_templates");
            e.HasKey(t => t.Id);
            e.Property(t => t.Name).HasMaxLength(120).IsRequired();
            e.Property(t => t.ErpName).HasMaxLength(80).IsRequired();
            e.Property(t => t.Delimiter).HasMaxLength(4).IsRequired();
            e.Property(t => t.DecimalSeparator).HasMaxLength(2).IsRequired();
            e.HasIndex(t => t.TenantId);
        });

        builder.Entity<TrialBalanceImport>(e =>
        {
            e.ToTable("trial_balance_imports");
            e.HasKey(i => i.Id);
            e.Property(i => i.FileName).HasMaxLength(260).IsRequired();
            e.Property(i => i.TotalOpenDebit).HasPrecision(18, 2);
            e.Property(i => i.TotalOpenCredit).HasPrecision(18, 2);
            e.Property(i => i.TotalPeriodDebit).HasPrecision(18, 2);
            e.Property(i => i.TotalPeriodCredit).HasPrecision(18, 2);
            e.Property(i => i.TotalCloseDebit).HasPrecision(18, 2);
            e.Property(i => i.TotalCloseCredit).HasPrecision(18, 2);
            e.HasIndex(i => new { i.TenantId, i.FiscalPeriodId, i.IsActiveVersion });
            e.HasOne(i => i.FiscalPeriod).WithMany().HasForeignKey(i => i.FiscalPeriodId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<TrialBalanceLine>(e =>
        {
            e.ToTable("trial_balance_lines");
            e.HasKey(l => l.Id);
            e.Property(l => l.AccountCode).HasMaxLength(32).IsRequired();
            e.Property(l => l.AccountName).HasMaxLength(300).IsRequired();
            e.Property(l => l.OpenDebit).HasPrecision(18, 2);
            e.Property(l => l.OpenCredit).HasPrecision(18, 2);
            e.Property(l => l.PeriodDebit).HasPrecision(18, 2);
            e.Property(l => l.PeriodCredit).HasPrecision(18, 2);
            e.Property(l => l.CloseDebit).HasPrecision(18, 2);
            e.Property(l => l.CloseCredit).HasPrecision(18, 2);
            e.HasIndex(l => new { l.ImportId, l.AccountCode });
            e.HasIndex(l => new { l.TenantId, l.FiscalPeriodId, l.AccountCode });
            e.HasOne(l => l.Import).WithMany(i => i.Lines).HasForeignKey(l => l.ImportId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReportSchema>(e =>
        {
            e.ToTable("report_schemas");
            e.HasKey(s => s.Id);
            e.Property(s => s.Code).HasMaxLength(40).IsRequired();
            e.Property(s => s.Name).HasMaxLength(200).IsRequired();
            e.HasIndex(s => s.Code).IsUnique();
        });

        builder.Entity<ReportSchemaLine>(e =>
        {
            e.ToTable("report_schema_lines");
            e.HasKey(l => l.Id);
            e.Property(l => l.AopCode).HasMaxLength(16).IsRequired();
            e.Property(l => l.Label).HasMaxLength(300).IsRequired();
            e.Property(l => l.Section).HasMaxLength(40).IsRequired();
            e.Property(l => l.FormulaExpression).HasMaxLength(300);
            e.HasIndex(l => new { l.SchemaId, l.AopCode }).IsUnique();
            e.HasOne(l => l.Schema).WithMany(s => s.Lines).HasForeignKey(l => l.SchemaId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AccountMapping>(e =>
        {
            e.ToTable("account_mappings");
            e.HasKey(m => m.Id);
            e.Property(m => m.AccountPattern).HasMaxLength(20).IsRequired();
            e.Property(m => m.AiConfidence).HasPrecision(5, 4);
            e.Property(m => m.AiRationale).HasMaxLength(500);
            e.HasIndex(m => new { m.TenantId, m.SchemaId, m.AccountPattern });
            e.HasOne(m => m.Schema).WithMany().HasForeignKey(m => m.SchemaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(m => m.SchemaLine).WithMany().HasForeignKey(m => m.SchemaLineId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ReportSnapshot>(e =>
        {
            e.ToTable("report_snapshots");
            e.HasKey(s => s.Id);
            e.HasIndex(s => new { s.TenantId, s.FiscalPeriodId, s.StatementType, s.Version }).IsUnique();
            e.HasOne(s => s.FiscalPeriod).WithMany().HasForeignKey(s => s.FiscalPeriodId).OnDelete(DeleteBehavior.Cascade);
        });

        // ─── Faza 2 entiteti ──────────────────────────────────────────────────────────

        builder.Entity<AccountingPolicy>(e =>
        {
            e.ToTable("accounting_policies");
            e.HasKey(p => p.Id);
            e.Property(p => p.FileName).HasMaxLength(260);
            e.HasIndex(p => new { p.TenantId, p.FiscalYear, p.Version }).IsUnique();
        });

        builder.Entity<LedgerEntry>(e =>
        {
            e.ToTable("ledger_entries");
            e.HasKey(l => l.Id);
            e.Property(l => l.AccountCode).HasMaxLength(32).IsRequired();
            e.Property(l => l.DocumentNumber).HasMaxLength(80);
            e.Property(l => l.PartnerId).HasMaxLength(64);
            e.Property(l => l.PartnerName).HasMaxLength(200);
            e.Property(l => l.Description).HasMaxLength(500);
            e.Property(l => l.Debit).HasPrecision(18, 2);
            e.Property(l => l.Credit).HasPrecision(18, 2);
            e.Property(l => l.RunningBalance).HasPrecision(18, 2);
            e.Property(l => l.CostCenter).HasMaxLength(64);
            e.Property(l => l.ProfitCenter).HasMaxLength(64);
            e.Property(l => l.ProjectCode).HasMaxLength(64);
            e.HasIndex(l => new { l.TenantId, l.FiscalPeriodId, l.AccountCode, l.PostingDate });
            e.HasIndex(l => new { l.TenantId, l.FiscalPeriodId, l.PostingDate, l.AccountCode });
            e.HasIndex(l => new { l.TenantId, l.FiscalPeriodId, l.PartnerName, l.DueDate });
            e.HasIndex(l => new { l.TenantId, l.CorePartnerId });
            e.HasIndex(l => new { l.TenantId, l.FiscalPeriodId, l.ProfitCenter, l.CostCenter });
            e.HasOne(l => l.FiscalPeriod).WithMany().HasForeignKey(l => l.FiscalPeriodId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ImportJob>(e =>
        {
            e.ToTable("import_jobs");
            e.HasKey(j => j.Id);
            e.Property(j => j.FileName).HasMaxLength(260).IsRequired();
            e.Property(j => j.JobType).HasMaxLength(32).IsRequired();
            e.Property(j => j.Status).HasMaxLength(32).IsRequired();
            e.Property(j => j.Stage).HasMaxLength(240).IsRequired();
            e.Property(j => j.OptionsJson).IsRequired();
            e.Property(j => j.ErrorMessage).HasMaxLength(1000);
            e.Property(j => j.CreatedByEmail).HasMaxLength(256).IsRequired();
            e.HasIndex(j => new { j.TenantId, j.CreatedAt });
            e.HasIndex(j => new { j.TenantId, j.FileId, j.FiscalPeriodId, j.Status });
        });

        builder.Entity<FinancialNotesDraft>(e =>
        {
            e.ToTable("financial_notes");
            e.HasKey(n => n.Id);
            e.HasIndex(n => new { n.TenantId, n.FiscalPeriodId, n.Version }).IsUnique();
            e.HasOne(n => n.FiscalPeriod).WithMany().HasForeignKey(n => n.FiscalPeriodId).OnDelete(DeleteBehavior.Cascade);
        });

        // ─── Faza 3 entiteti ──────────────────────────────────────────────────────────

        builder.Entity<SavedAnalysis>(e =>
        {
            e.ToTable("saved_analyses");
            e.HasKey(a => a.Id);
            e.Property(a => a.Name).HasMaxLength(150).IsRequired();
            e.Property(a => a.Description).HasMaxLength(500);
            e.Property(a => a.ChartType).HasMaxLength(20).IsRequired();
            e.HasIndex(a => new { a.TenantId, a.CreatedAt });
        });

        // ─── Faza 5 entiteti (BI / Kontroling & Board Pack) ───────────────────────────

        builder.Entity<ManagementPnlRule>(e =>
        {
            e.ToTable("management_pnl_rules");
            e.HasKey(r => r.Id);
            e.Property(r => r.CategoryCode).HasMaxLength(40).IsRequired();
            e.Property(r => r.CategoryLabel).HasMaxLength(150).IsRequired();
            e.Property(r => r.AccountPrefix).HasMaxLength(20).IsRequired();
            e.HasIndex(r => new { r.TenantId, r.AccountPrefix }).IsUnique();
        });

        builder.Entity<AnomalyReview>(e =>
        {
            e.ToTable("anomaly_reviews");
            e.HasKey(r => r.Id);
            e.Property(r => r.AnomalyKey).HasMaxLength(120).IsRequired();
            e.Property(r => r.Comment).HasMaxLength(1000);
            e.HasIndex(r => new { r.TenantId, r.FiscalPeriodId, r.AnomalyKey }).IsUnique();
            e.HasOne(r => r.FiscalPeriod).WithMany().HasForeignKey(r => r.FiscalPeriodId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<KpiThresholdConfig>(e =>
        {
            e.ToTable("kpi_threshold_configs");
            e.HasKey(k => k.Id);
            e.Property(k => k.MetricKey).HasMaxLength(60).IsRequired();
            e.Property(k => k.GreenThreshold).HasPrecision(18, 2);
            e.Property(k => k.YellowThreshold).HasPrecision(18, 2);
            e.HasIndex(k => new { k.TenantId, k.MetricKey }).IsUnique();
        });

        builder.Entity<BudgetVersion>(e =>
        {
            e.ToTable("budget_versions");
            e.HasKey(b => b.Id);
            e.Property(b => b.Name).HasMaxLength(150).IsRequired();
            e.HasIndex(b => new { b.TenantId, b.FiscalYear, b.Name }).IsUnique();
        });

        builder.Entity<BudgetLine>(e =>
        {
            e.ToTable("budget_lines");
            e.HasKey(l => l.Id);
            e.Property(l => l.TargetCode).HasMaxLength(40).IsRequired();
            e.Property(l => l.TargetLabel).HasMaxLength(200).IsRequired();
            e.Property(l => l.DimensionCode).HasMaxLength(64);
            e.Property(l => l.M01).HasPrecision(18, 2);
            e.Property(l => l.M02).HasPrecision(18, 2);
            e.Property(l => l.M03).HasPrecision(18, 2);
            e.Property(l => l.M04).HasPrecision(18, 2);
            e.Property(l => l.M05).HasPrecision(18, 2);
            e.Property(l => l.M06).HasPrecision(18, 2);
            e.Property(l => l.M07).HasPrecision(18, 2);
            e.Property(l => l.M08).HasPrecision(18, 2);
            e.Property(l => l.M09).HasPrecision(18, 2);
            e.Property(l => l.M10).HasPrecision(18, 2);
            e.Property(l => l.M11).HasPrecision(18, 2);
            e.Property(l => l.M12).HasPrecision(18, 2);
            e.HasIndex(l => new { l.BudgetVersionId, l.TargetType, l.TargetCode, l.DimensionCode });
            e.HasIndex(l => new { l.TenantId, l.BudgetVersionId });
            e.HasOne(l => l.BudgetVersion).WithMany(v => v.Lines).HasForeignKey(l => l.BudgetVersionId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<WhatIfScenario>(e =>
        {
            e.ToTable("what_if_scenarios");
            e.HasKey(s => s.Id);
            e.Property(s => s.Name).HasMaxLength(150).IsRequired();
            e.Property(s => s.Description).HasMaxLength(500);
            e.HasIndex(s => new { s.TenantId, s.FiscalPeriodId, s.CreatedAt });
            e.HasOne(s => s.FiscalPeriod).WithMany().HasForeignKey(s => s.FiscalPeriodId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ControllingDimension>(e =>
        {
            e.ToTable("controlling_dimensions");
            e.HasKey(d => d.Id);
            e.Property(d => d.Code).HasMaxLength(64).IsRequired();
            e.Property(d => d.Name).HasMaxLength(200).IsRequired();
            e.Property(d => d.Headcount).HasPrecision(10, 2);
            e.HasIndex(d => new { d.TenantId, d.DimensionType, d.Code }).IsUnique();
        });

        builder.Entity<OverheadAllocationRule>(e =>
        {
            e.ToTable("overhead_allocation_rules");
            e.HasKey(r => r.Id);
            e.Property(r => r.Name).HasMaxLength(150).IsRequired();
            e.Property(r => r.SourceCostCenter).HasMaxLength(64);
            e.Property(r => r.SourceAccountPrefixes).HasMaxLength(200);
            e.HasIndex(r => new { r.TenantId, r.IsActive });
        });
    }
}

/// <summary>
/// Primjenjuje centralni PostgreSQL RLS kontekst na konekciji BilansDbContext-a.
/// </summary>
public sealed class BilansRlsConnectionInterceptor(IRlsContextProvider rlsContextProvider) : DbConnectionInterceptor
{
    public override Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default) =>
        rlsContextProvider.ApplyRlsContextAsync(connection, cancellationToken);

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
        rlsContextProvider.ApplyRlsContext(connection);
}

/// <summary>
/// Design-time factory za EF Core migracije sheme 'bilans'.
/// </summary>
public sealed class BilansDbContextFactory : IDesignTimeDbContextFactory<BilansDbContext>
{
    public BilansDbContext CreateDbContext(string[] args)
    {
        var connStr = Environment.GetEnvironmentVariable("BIZTOOLS_DESIGN_CONN")
            ?? "Host=localhost;Port=5432;Database=biztools;Username=biztools_admin;Password=biztools_dev_password";

        var options = new DbContextOptionsBuilder<BilansDbContext>()
            .UseNpgsql(connStr, npgsql =>
                npgsql.MigrationsHistoryTable("__EFMigrationsHistory", BilansDbContext.Schema))
            .Options;

        return new BilansDbContext(options);
    }
}
