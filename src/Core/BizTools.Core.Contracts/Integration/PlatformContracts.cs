using BizTools.Core.Contracts.Common;

namespace BizTools.Core.Contracts.Integration;

/// <summary>
/// Standardizovana otvorena stavka (račun ili uplata) koju izlažu moduli sa potraživanjima/obavezama
/// (npr. Analiza bilansa iz kartica konta, budući modul Računi i uplate), a konzumira Kamatni list.
/// </summary>
public enum OpenItemDirection
{
    Receivable = 1,
    Payable = 2
}

public enum OpenItemType
{
    Invoice = 1,
    Payment = 2,
    CreditNote = 3
}

public sealed record OpenItemRecordDto(
    string SourceModule,
    string SourceDocumentId,
    OpenItemType ItemType,
    OpenItemDirection Direction,
    string DocumentNumber,
    DateOnly DocumentDate,
    DateOnly? DueDate,
    decimal Amount,
    string Currency,
    Guid? PartnerId,
    string? PartnerName,
    string? PartnerJib,
    string? AccountCode,
    string? Description);

public sealed record OpenItemsQuery(
    Guid TenantId,
    Guid? PartnerId,
    string? PartnerJib,
    DateOnly? DateFrom,
    DateOnly? DateTo,
    OpenItemDirection? Direction = null);

public interface IOpenItemsProvider
{
    string ModuleKey { get; }
    string ProviderDisplayName { get; }
    Task<IReadOnlyList<OpenItemRecordDto>> GetOpenItemsAsync(OpenItemsQuery query, CancellationToken ct = default);
}

/// <summary>
/// Projektovana mjesečna otplata kredita koju izlaže modul Kamate (Planer kredita),
/// a opciono čita Analiza bilansa za projekcije novčanih tokova i budžet.
/// </summary>
public sealed record LoanScheduleProjectionMonthDto(
    int Year,
    int Month,
    decimal PrincipalPayment,
    decimal InterestExpense,
    decimal FeesExpense,
    decimal TotalCashOutflow,
    decimal EndingPrincipalBalance);

public sealed record LoanScheduleProjectionDto(
    Guid LoanPlanId,
    string LoanName,
    string? BankName,
    string Currency,
    IReadOnlyList<LoanScheduleProjectionMonthDto> Months);

public interface ILoanScheduleProvider
{
    string ModuleKey { get; }
    Task<IReadOnlyList<LoanScheduleProjectionDto>> GetMonthlyProjectionsAsync(
        Guid tenantId,
        int fiscalYear,
        CancellationToken ct = default);
}

/// <summary>
/// Ugovor za slanje projekcija troškova/obaveza (npr. plate ili krediti) u modul za budžetiranje / What-If.
/// </summary>
public sealed record BudgetProjectionLineDto(
    string SourceModule,
    string CategoryCode,
    string Description,
    int Year,
    int Month,
    decimal Amount,
    string Currency);

public interface IBudgetProjectionConsumer
{
    string ModuleKey { get; }
    Task<int> ApplyProjectionAsync(
        Guid tenantId,
        string scenarioName,
        IReadOnlyList<BudgetProjectionLineDto> lines,
        CancellationToken ct = default);
}

/// <summary>
/// Ugovor za univerzalnu pretragu na nivou platforme.
/// </summary>
public sealed record SearchHitDto(
    string ModuleKey,
    string EntityType,
    string EntityId,
    string Title,
    string? Subtitle,
    string RouteUrl);

public interface ISearchProvider
{
    string ModuleKey { get; }
    Task<IReadOnlyList<SearchHitDto>> SearchAsync(
        Guid? tenantId,
        string query,
        int maxResults,
        CancellationToken ct = default);
}

/// <summary>
/// Ugovor za dinamičke widgete na Komandnoj tabli (Dashboard).
/// </summary>
public sealed record DashboardWidgetMetricDto(
    string Label,
    string Value,
    string Tone); // neutral | accent | good | warn | bad

public sealed record DashboardWidgetDto(
    string ModuleKey,
    string WidgetKey,
    string Title,
    string? Subtitle,
    int SortOrder,
    string? LinkUrl,
    string? LinkLabel,
    IReadOnlyList<DashboardWidgetMetricDto> Metrics);

public interface IDashboardWidgetProvider
{
    string ModuleKey { get; }
    Task<IReadOnlyList<DashboardWidgetDto>> GetWidgetsAsync(
        Guid tenantId,
        CancellationToken ct = default);
}

/// <summary>
/// Regulatorni registar stopa i praznika dostupan svim modulima.
/// </summary>
public sealed record RegulatoryRateDto(
    Guid Id,
    Jurisdiction Jurisdiction,
    RegulatoryRateCategory Category,
    string Code,
    string Name,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    decimal? RatePct,
    decimal? FixedAmount,
    string LegalBasis,
    bool IsSystem);

public sealed record PublicHolidayDto(
    Guid Id,
    DateOnly Date,
    string Name,
    Jurisdiction? Jurisdiction,
    bool IsSystem);

public interface IRegulatoryRateService
{
    Task<IReadOnlyList<RegulatoryRateDto>> ListRatesAsync(
        Jurisdiction? jurisdiction = null,
        RegulatoryRateCategory? category = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<PublicHolidayDto>> ListHolidaysAsync(
        int? year = null,
        Jurisdiction? jurisdiction = null,
        CancellationToken ct = default);
}
