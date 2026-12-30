using BizTools.Core.Contracts.Mcp;
using BizTools.Modules.Kamate.Application.Engine;
using BizTools.Modules.Kamate.Domain;

namespace BizTools.Modules.Kamate.Application.Dtos;

// --- Parsing & Bulk Import ---

public sealed record ParsedInterestImportRow(
    string RowType, // "RACUN" | "UPLATA" | "TROSAK"
    string ReferenceNumber,
    DateOnly Date,
    DateOnly DueDate,
    decimal Amount,
    string? LinkedInvoiceNumber,
    string? Description);

public sealed record ParsedInterestImportResult(
    IReadOnlyList<ParsedInterestImportRow> Rows,
    IReadOnlyList<string> Warnings);

public sealed record InterestBulkImportResultDto(
    int InvoicesAdded,
    int PaymentsAdded,
    int ExpensesAdded,
    int SkippedDuplicates,
    IReadOnlyList<string> Warnings);

// --- Open Items Provider Integration (graceful degradation when no providers registered) ---

public sealed record OpenItemsProviderDescriptorDto(
    string ModuleKey,
    string DisplayName);

public sealed record OpenItemPreviewRowDto(
    string SourceModule,
    string SourceDocumentId,
    string ItemType,
    string Direction,
    string DocumentNumber,
    DateOnly DocumentDate,
    DateOnly? DueDate,
    decimal Amount,
    string Currency,
    string? PartnerName,
    string? PartnerJib,
    string? Description,
    bool AlreadyImported);

public sealed record ImportFromProviderRequest(
    string SourceModule,
    Guid? PartnerId = null,
    string? PartnerJib = null,
    DateOnly? DateFrom = null,
    DateOnly? DateTo = null,
    IReadOnlyList<string>? SelectedDocumentIds = null);

// --- Interest Cases ---

public sealed record InterestInvoiceDto(
    Guid Id,
    string InvoiceNumber,
    DateOnly IssueDate,
    DateOnly DueDate,
    decimal Amount,
    string? Description,
    string? SourceModule,
    string? SourceDocumentId);

public sealed record InterestPaymentDto(
    Guid Id,
    string ReferenceNumber,
    DateOnly PaymentDate,
    decimal Amount,
    Guid? LinkedInvoiceId,
    string? Description,
    string? SourceModule,
    string? SourceDocumentId);

public sealed record InterestExpenseDto(
    Guid Id,
    DateOnly ExpenseDate,
    decimal Amount,
    string Description);

public sealed record InterestCaseSummaryDto(
    Guid Id,
    Guid TenantId,
    string CaseNumber,
    string Title,
    Guid? PartnerId,
    string PartnerName,
    string? PartnerJib,
    string Currency,
    DateOnly CalculationDate,
    InterestRateType RateType,
    decimal? CustomAnnualRatePct,
    int InvoiceCount,
    int PaymentCount,
    decimal TotalInvoiced,
    decimal TotalPaid,
    DateTimeOffset UpdatedAt);

public sealed record InterestCaseDetailDto(
    Guid Id,
    Guid TenantId,
    string CaseNumber,
    string Title,
    Guid? PartnerId,
    string PartnerName,
    string? PartnerJib,
    string? PartnerAddress,
    string Currency,
    DateOnly CalculationDate,
    InterestRateType RateType,
    decimal? CustomAnnualRatePct,
    InterestCalculationMethod Method,
    DayCountConvention DayCount,
    PaymentAllocationOrder AllocationOrder,
    bool CapInterestAtPrincipal,
    [property: NotForChat] string? Notes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<InterestInvoiceDto> Invoices,
    IReadOnlyList<InterestPaymentDto> Payments,
    IReadOnlyList<InterestExpenseDto> Expenses);

public sealed record SaveInterestCaseRequest(
    string CaseNumber,
    string Title,
    Guid? PartnerId,
    string? PartnerName,
    string? PartnerJib,
    string? PartnerAddress,
    string Currency = "BAM",
    DateOnly? CalculationDate = null,
    InterestRateType RateType = InterestRateType.StatutoryFBiH,
    decimal? CustomAnnualRatePct = null,
    InterestCalculationMethod Method = InterestCalculationMethod.Proportional,
    DayCountConvention DayCount = DayCountConvention.ActualActual,
    PaymentAllocationOrder AllocationOrder = PaymentAllocationOrder.PrincipalFirst,
    bool CapInterestAtPrincipal = true,
    string? Notes = null);

public sealed record SaveInterestInvoiceRequest(
    string InvoiceNumber,
    DateOnly IssueDate,
    DateOnly DueDate,
    decimal Amount,
    string? Description = null);

public sealed record SaveInterestPaymentRequest(
    string ReferenceNumber,
    DateOnly PaymentDate,
    decimal Amount,
    Guid? LinkedInvoiceId = null,
    string? Description = null);

public sealed record SaveInterestExpenseRequest(
    DateOnly ExpenseDate,
    decimal Amount,
    string Description);

// --- Public Stateless Interest Calculator ---

public sealed record PublicInterestInvoiceItem(
    string InvoiceNumber,
    DateOnly IssueDate,
    DateOnly DueDate,
    decimal Amount);

public sealed record PublicInterestPaymentItem(
    string ReferenceNumber,
    DateOnly PaymentDate,
    decimal Amount);

public sealed record PublicInterestExpenseItem(
    DateOnly ExpenseDate,
    decimal Amount,
    string Description);

public sealed record PublicInterestCalcRequest(
    DateOnly CalculationDate,
    InterestRateType RateType = InterestRateType.StatutoryFBiH,
    decimal? CustomAnnualRatePct = null,
    InterestCalculationMethod Method = InterestCalculationMethod.Proportional,
    DayCountConvention DayCount = DayCountConvention.ActualActual,
    PaymentAllocationOrder AllocationOrder = PaymentAllocationOrder.PrincipalFirst,
    bool CapInterestAtPrincipal = true,
    string Currency = "BAM",
    IReadOnlyList<PublicInterestInvoiceItem>? Invoices = null,
    IReadOnlyList<PublicInterestPaymentItem>? Payments = null,
    IReadOnlyList<PublicInterestExpenseItem>? Expenses = null,
    string? CreditorName = null,
    string? DebtorName = null,
    string? CaseTitle = null);

// --- Loan Plans ---

public sealed record LoanExtraPaymentDto(
    Guid Id,
    int MonthNumber,
    decimal Amount,
    decimal FeePct,
    ExtraPaymentEffect Effect,
    string? Description);

public sealed record LoanRatePhaseDto(
    Guid Id,
    int FromMonth,
    decimal AnnualRatePct,
    string? Description);

public sealed record LoanPlanSummaryDto(
    Guid Id,
    Guid TenantId,
    string Name,
    Guid? BankPartnerId,
    string BankName,
    string Currency,
    DateOnly DisbursementDate,
    decimal PrincipalAmount,
    int TermMonths,
    decimal NominalAnnualRatePct,
    decimal? BankQuotedEksPct,
    LoanRepaymentType RepaymentType,
    bool IsApprovedActive,
    DateTimeOffset UpdatedAt);

public sealed record LoanPlanDetailDto(
    Guid Id,
    Guid TenantId,
    string Name,
    Guid? BankPartnerId,
    string BankName,
    string Currency,
    DateOnly DisbursementDate,
    DateOnly? FirstPaymentDate,
    decimal PrincipalAmount,
    int TermMonths,
    decimal NominalAnnualRatePct,
    decimal? BankQuotedEksPct,
    LoanRepaymentType RepaymentType,
    decimal ProcessingFeePct,
    decimal ProcessingFeeFixed,
    LoanFeeHandling ProcessingFeeHandling,
    decimal MonthlyAccountFee,
    decimal UpfrontOtherCosts,
    decimal InsuranceUpfront,
    decimal InsuranceMonthly,
    decimal InsuranceAnnual,
    int GracePeriodMonths,
    GracePeriodMode GraceMode,
    int IntercalaryDays,
    bool IsApprovedActive,
    [property: NotForChat] string? Notes,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<LoanExtraPaymentDto> ExtraPayments,
    IReadOnlyList<LoanRatePhaseDto> RatePhases);

public sealed record SaveLoanPlanRequest(
    string Name,
    Guid? BankPartnerId,
    string? BankName,
    string Currency = "BAM",
    DateOnly? DisbursementDate = null,
    DateOnly? FirstPaymentDate = null,
    decimal PrincipalAmount = 0m,
    int TermMonths = 12,
    decimal NominalAnnualRatePct = 0m,
    decimal? BankQuotedEksPct = null,
    LoanRepaymentType RepaymentType = LoanRepaymentType.Annuity,
    decimal ProcessingFeePct = 0m,
    decimal ProcessingFeeFixed = 0m,
    LoanFeeHandling ProcessingFeeHandling = LoanFeeHandling.DeductedUpfront,
    decimal MonthlyAccountFee = 0m,
    decimal UpfrontOtherCosts = 0m,
    decimal InsuranceUpfront = 0m,
    decimal InsuranceMonthly = 0m,
    decimal InsuranceAnnual = 0m,
    int GracePeriodMonths = 0,
    GracePeriodMode GraceMode = GracePeriodMode.InterestOnly,
    int IntercalaryDays = 0,
    bool IsApprovedActive = false,
    string? Notes = null,
    IReadOnlyList<LoanExtraPaymentInput>? ExtraPayments = null,
    IReadOnlyList<LoanRatePhaseInput>? RatePhases = null);

public sealed record LoanReverseSolveRequest(
    string Mode, // "FROM_EKS" | "FROM_INSTALLMENT"
    decimal TargetValue,
    SaveLoanPlanRequest BasePlan);

public sealed record LoanComparisonItemDto(
    Guid PlanId,
    string Name,
    string BankName,
    string Currency,
    decimal PrincipalAmount,
    int TermMonths,
    int ActualMonths,
    decimal NominalAnnualRatePct,
    decimal ComputedEksPct,
    decimal? BankQuotedEksPct,
    decimal FirstRegularInstallment,
    decimal TotalInterest,
    decimal TotalFeesAndCosts,
    decimal TotalCreditCost,
    decimal TotalAmountRepaid,
    decimal ExtraCostVsBest,
    bool IsBestByTotalCost,
    bool IsBestByEks);

public sealed record LoanComparisonResultDto(
    IReadOnlyList<LoanComparisonItemDto> Items,
    string? RecommendedByTotalCostName,
    string? RecommendedByEksName,
    string Summary);
