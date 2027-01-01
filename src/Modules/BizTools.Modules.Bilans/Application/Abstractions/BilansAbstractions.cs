using BizTools.Modules.Bilans.Application.Engine;
using BizTools.Modules.Bilans.Application.Services;
using BizTools.Modules.Bilans.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Modules.Bilans.Application.Abstractions;

/// <summary>
/// EF Core kontekst Modula 1 (shema bilans, RLS na svim tenant tabelama).
/// </summary>
public interface IBilansDbContext
{
    DbSet<FiscalPeriod> FiscalPeriods { get; }
    DbSet<ImportTemplate> ImportTemplates { get; }
    DbSet<TrialBalanceImport> TrialBalanceImports { get; }
    DbSet<TrialBalanceLine> TrialBalanceLines { get; }
    DbSet<ReportSchema> ReportSchemas { get; }
    DbSet<ReportSchemaLine> ReportSchemaLines { get; }
    DbSet<AccountMapping> AccountMappings { get; }
    DbSet<ReportSnapshot> ReportSnapshots { get; }
    DbSet<AccountingPolicy> AccountingPolicies { get; }
    DbSet<LedgerEntry> LedgerEntries { get; }
    DbSet<ImportJob> ImportJobs { get; }
    DbSet<FinancialNotesDraft> FinancialNotes { get; }
    DbSet<SavedAnalysis> SavedAnalyses { get; }
    DbSet<ManagementPnlRule> ManagementPnlRules { get; }
    DbSet<AnomalyReview> AnomalyReviews { get; }
    DbSet<KpiThresholdConfig> KpiThresholdConfigs { get; }
    DbSet<BudgetVersion> BudgetVersions { get; }
    DbSet<BudgetLine> BudgetLines { get; }
    DbSet<WhatIfScenario> WhatIfScenarios { get; }
    DbSet<ControllingDimension> ControllingDimensions { get; }
    DbSet<OverheadAllocationRule> OverheadAllocationRules { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

/// <summary>
/// Konfigurabilna apstrakcija LLM provajdera (Anthropic / OpenAI / Gemini / Mock).
/// LLM nikada ne radi finansijske obračune — koristi se za semantičke zadatke i narative.
/// </summary>
public interface IAiClient
{
    string ProviderName { get; }
    Task<string> CompleteAsync(string systemPrompt, string userPrompt, CancellationToken ct = default);
}

public sealed record TrialBalanceColumnMap(
    string AccountCode = "Konto",
    string AccountName = "Naziv konta",
    string? OpenDebit = "Početno stanje D",
    string? OpenCredit = "Početno stanje P",
    string? PeriodDebit = "Promet perioda D",
    string? PeriodCredit = "Promet perioda P",
    string? CloseDebit = "Zaključni saldo D",
    string? CloseCredit = "Zaključni saldo P");

public sealed record ParsedTrialBalanceRow(
    string AccountCode,
    string AccountName,
    decimal OpenDebit,
    decimal OpenCredit,
    decimal PeriodDebit,
    decimal PeriodCredit,
    decimal CloseDebit,
    decimal CloseCredit);

public interface ITrialBalanceFileParser
{
    IReadOnlyList<ParsedTrialBalanceRow> Parse(
        Stream fileStream,
        string fileName,
        TrialBalanceColumnMap? columnMap = null,
        string delimiter = ";",
        bool hasHeaderRow = true,
        string decimalSeparator = ",");
}

public interface IStatementExporter
{
    byte[] ExportXlsx(FinancialStatementResult statement, string statusLabel);
    byte[] ExportPdf(FinancialStatementResult statement, string statusLabel);
}

public sealed record ParsedLedgerRow(
    string AccountCode,
    DateOnly PostingDate,
    DateOnly? DocumentDate,
    DateOnly? DueDate,
    string DocumentNumber,
    string? PartnerId,
    string? PartnerName,
    string Description,
    decimal Debit,
    decimal Credit,
    decimal RunningBalance,
    string? CostCenter = null,
    string? ProfitCenter = null,
    string? ProjectCode = null,
    string? AccountName = null);

/// <summary>
/// Brzi bulk upis i atomska zamjena stavki glavne knjige (PostgreSQL UNNEST INSERT + ExecuteDelete, 100% kompatibilno sa FORCE RLS).
/// </summary>
public interface ILedgerBulkStore
{
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct = default);

    Task ReplaceAndBulkInsertAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        bool replaceExisting,
        IReadOnlyList<string> accountCodesToReplace,
        IReadOnlyList<LedgerEntry> entries,
        Action<int>? onBatchInserted = null,
        CancellationToken ct = default);
}

public interface IDocumentTextExtractor
{
    string ExtractText(Stream fileStream, string fileName);
}

public interface ILedgerFileParser
{
    IReadOnlyList<ParsedLedgerRow> Parse(Stream fileStream, string fileName, string delimiter = ";", string decimalSeparator = ",");
}

public interface IPhase2Exporter
{
    byte[] ExportAgencyXml(FinancialStatementResult statement, string statusLabel);
    byte[] ExportAgencyJson(FinancialStatementResult statement, string statusLabel);
    byte[] ExportMonthlyDashboardXlsx(MonthlyOverviewDto dashboard);
    byte[] ExportMonthlyDashboardPdf(MonthlyOverviewDto dashboard);
}

public sealed record ParsedBudgetLineRow(
    BudgetTargetType TargetType,
    string TargetCode,
    string TargetLabel,
    string? DimensionCode,
    decimal M01, decimal M02, decimal M03, decimal M04,
    decimal M05, decimal M06, decimal M07, decimal M08,
    decimal M09, decimal M10, decimal M11, decimal M12);

public sealed record BoardPackDataDto(
    ExecutiveKpiDashboardDto ExecutiveKpis,
    ManagementPnlResultDto ManagementPnl,
    CostWaterfallResultDto CostWaterfall,
    WorkingCapitalDto WorkingCapital,
    IReadOnlyList<EnhancedAnomalyDto> Anomalies,
    DateTimeOffset GeneratedAt);

public interface IBudgetFileParser
{
    IReadOnlyList<ParsedBudgetLineRow> Parse(Stream fileStream, string fileName);
}

public interface IBoardPackExporter
{
    byte[] ExportBoardPackPdf(BoardPackDataDto pack);
    byte[] ExportBoardPackXlsx(BoardPackDataDto pack);
}
