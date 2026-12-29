using System.Data.Common;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Kamate.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BizTools.Modules.Kamate.Infrastructure.Persistence;

/// <summary>
/// Adapter koji povezuje KamateDbContext sa centralnim IRlsContextProvider-om iz BizTools.Core.Contracts.
/// </summary>
public sealed class KamateRlsConnectionInterceptor(IRlsContextProvider rlsContextProvider) : DbConnectionInterceptor
{
    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await rlsContextProvider.ApplyRlsContextAsync(connection, cancellationToken);
        await base.ConnectionOpenedAsync(connection, eventData, cancellationToken);
    }

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        rlsContextProvider.ApplyRlsContext(connection);
        base.ConnectionOpened(connection, eventData);
    }
}

/// <summary>
/// Izolovani EF Core kontekst Modula 2 (PostgreSQL shema 'kamate', vlastita __EFMigrationsHistory tabela i RLS).
/// </summary>
public sealed class KamateDbContext(DbContextOptions<KamateDbContext> options) : DbContext(options)
{
    public const string Schema = "kamate";

    public DbSet<InterestCase> InterestCases => Set<InterestCase>();
    public DbSet<InterestInvoice> InterestInvoices => Set<InterestInvoice>();
    public DbSet<InterestPayment> InterestPayments => Set<InterestPayment>();
    public DbSet<InterestExpense> InterestExpenses => Set<InterestExpense>();
    public DbSet<LoanPlan> LoanPlans => Set<LoanPlan>();
    public DbSet<LoanExtraPayment> LoanExtraPayments => Set<LoanExtraPayment>();
    public DbSet<LoanRatePhase> LoanRatePhases => Set<LoanRatePhase>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);

        builder.Entity<InterestCase>(b =>
        {
            b.ToTable("interest_cases");
            b.HasKey(x => x.Id);
            b.Property(x => x.CaseNumber).HasMaxLength(64).IsRequired();
            b.Property(x => x.Title).HasMaxLength(250).IsRequired();
            b.Property(x => x.PartnerName).HasMaxLength(200).IsRequired();
            b.Property(x => x.PartnerJib).HasMaxLength(20);
            b.Property(x => x.PartnerAddress).HasMaxLength(300);
            b.Property(x => x.Currency).HasMaxLength(8).IsRequired();
            b.Property(x => x.CustomAnnualRatePct).HasPrecision(18, 6);
            b.Property(x => x.Notes).HasMaxLength(2000);
            b.HasIndex(x => new { x.TenantId, x.CaseNumber }).IsUnique();
            b.HasIndex(x => new { x.TenantId, x.PartnerId });
        });

        builder.Entity<InterestInvoice>(b =>
        {
            b.ToTable("interest_invoices");
            b.HasKey(x => x.Id);
            b.Property(x => x.InvoiceNumber).HasMaxLength(80).IsRequired();
            b.Property(x => x.Amount).HasPrecision(18, 2);
            b.Property(x => x.Description).HasMaxLength(500);
            b.Property(x => x.SourceModule).HasMaxLength(64);
            b.Property(x => x.SourceDocumentId).HasMaxLength(120);
            b.HasIndex(x => new { x.TenantId, x.InterestCaseId });
            // Idempotentnost međumodulskog uvoza (02_Pravila_Programiranja.md §2.4)
            b.HasIndex(x => new { x.TenantId, x.InterestCaseId, x.SourceModule, x.SourceDocumentId })
                .IsUnique()
                .HasFilter("\"SourceModule\" IS NOT NULL AND \"SourceDocumentId\" IS NOT NULL");
            b.HasOne(x => x.InterestCase).WithMany(c => c.Invoices).HasForeignKey(x => x.InterestCaseId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<InterestPayment>(b =>
        {
            b.ToTable("interest_payments");
            b.HasKey(x => x.Id);
            b.Property(x => x.ReferenceNumber).HasMaxLength(80).IsRequired();
            b.Property(x => x.Amount).HasPrecision(18, 2);
            b.Property(x => x.Description).HasMaxLength(500);
            b.Property(x => x.SourceModule).HasMaxLength(64);
            b.Property(x => x.SourceDocumentId).HasMaxLength(120);
            b.HasIndex(x => new { x.TenantId, x.InterestCaseId });
            b.HasIndex(x => new { x.TenantId, x.InterestCaseId, x.SourceModule, x.SourceDocumentId })
                .IsUnique()
                .HasFilter("\"SourceModule\" IS NOT NULL AND \"SourceDocumentId\" IS NOT NULL");
            b.HasOne(x => x.InterestCase).WithMany(c => c.Payments).HasForeignKey(x => x.InterestCaseId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<InterestExpense>(b =>
        {
            b.ToTable("interest_expenses");
            b.HasKey(x => x.Id);
            b.Property(x => x.Amount).HasPrecision(18, 2);
            b.Property(x => x.Description).HasMaxLength(500).IsRequired();
            b.HasIndex(x => new { x.TenantId, x.InterestCaseId });
            b.HasOne(x => x.InterestCase).WithMany(c => c.Expenses).HasForeignKey(x => x.InterestCaseId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<LoanPlan>(b =>
        {
            b.ToTable("loan_plans");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.BankName).HasMaxLength(200).IsRequired();
            b.Property(x => x.Currency).HasMaxLength(8).IsRequired();
            b.Property(x => x.PrincipalAmount).HasPrecision(18, 2);
            b.Property(x => x.NominalAnnualRatePct).HasPrecision(18, 6);
            b.Property(x => x.BankQuotedEksPct).HasPrecision(18, 6);
            b.Property(x => x.ProcessingFeePct).HasPrecision(18, 6);
            b.Property(x => x.ProcessingFeeFixed).HasPrecision(18, 2);
            b.Property(x => x.MonthlyAccountFee).HasPrecision(18, 2);
            b.Property(x => x.UpfrontOtherCosts).HasPrecision(18, 2);
            b.Property(x => x.InsuranceUpfront).HasPrecision(18, 2);
            b.Property(x => x.InsuranceMonthly).HasPrecision(18, 2);
            b.Property(x => x.InsuranceAnnual).HasPrecision(18, 2);
            b.Property(x => x.Notes).HasMaxLength(2000);
            b.HasIndex(x => x.TenantId);
        });

        builder.Entity<LoanExtraPayment>(b =>
        {
            b.ToTable("loan_extra_payments");
            b.HasKey(x => x.Id);
            b.Property(x => x.Amount).HasPrecision(18, 2);
            b.Property(x => x.FeePct).HasPrecision(18, 6);
            b.Property(x => x.Description).HasMaxLength(300);
            b.HasIndex(x => new { x.TenantId, x.LoanPlanId });
            b.HasOne(x => x.LoanPlan).WithMany(p => p.ExtraPayments).HasForeignKey(x => x.LoanPlanId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<LoanRatePhase>(b =>
        {
            b.ToTable("loan_rate_phases");
            b.HasKey(x => x.Id);
            b.Property(x => x.AnnualRatePct).HasPrecision(18, 6);
            b.Property(x => x.Description).HasMaxLength(300);
            b.HasIndex(x => new { x.TenantId, x.LoanPlanId });
            b.HasOne(x => x.LoanPlan).WithMany(p => p.RatePhases).HasForeignKey(x => x.LoanPlanId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

public sealed class KamateDbContextFactory : IDesignTimeDbContextFactory<KamateDbContext>
{
    public KamateDbContext CreateDbContext(string[] args)
    {
        var connStr = Environment.GetEnvironmentVariable("ConnectionStrings__MigrationConnection")
            ?? Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
            ?? "Host=localhost;Port=5432;Database=biztools;Username=biztools_admin;Password=biztools_dev_password";

        var optionsBuilder = new DbContextOptionsBuilder<KamateDbContext>();
        optionsBuilder.UseNpgsql(connStr, npgsql =>
            npgsql.MigrationsHistoryTable("__EFMigrationsHistory", KamateDbContext.Schema));

        return new KamateDbContext(optionsBuilder.Options);
    }
}
