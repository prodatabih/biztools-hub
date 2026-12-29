using BizTools.Core.Contracts.Events;

namespace BizTools.Modules.Kamate.Domain;

public enum InterestRateType
{
    StatutoryFBiH = 1,
    StatutoryRS = 2,
    StatutoryBrcko = 3,
    ContractualFixed = 4
}

public enum InterestCalculationMethod
{
    /// <summary>Proporcionalni (prosti) metod — standard u BiH praksi.</summary>
    Proportional = 1,
    /// <summary>Konformni (složeni) metod.</summary>
    Conformal = 2
}

public enum DayCountConvention
{
    /// <summary>Stvarni broj dana / 365 (ili 366 u prestupnoj godini — Actual/Actual).</summary>
    ActualActual = 1,
    /// <summary>Stvarni broj dana / 365 fiksno.</summary>
    Actual365 = 2,
    /// <summary>Stvarni broj dana / 360 (bankarska konvencija).</summary>
    Actual360 = 3
}

public enum PaymentAllocationOrder
{
    /// <summary>Član 313. ZOO BiH: prvo troškovi, zatim kamate, pa glavnica (FIFO po dospijeću).</summary>
    LegalZoo313 = 1,
    /// <summary>Prvo glavnica (FIFO po najstarijem dospijeću), a kamata teče na neplaćenu glavnicu.</summary>
    PrincipalFirst = 2,
    /// <summary>Prvo zatvara direktno vezani račun (ako je označen), inače FIFO glavnica.</summary>
    LinkedInvoiceThenFifo = 3
}

/// <summary>
/// Predmet obračuna kamatnog lista (shema kamate, izolovan putem TenantId + RLS).
/// Čuva opcioni PartnerId (veza na core.partners) i istorijski snimak naziva/JIB-a/adrese radi pravne nepromjenjivosti.
/// </summary>
public sealed class InterestCase
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }

    public string CaseNumber { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;

    /// <summary>Veza na centralni core.partners šifarnik (opciono za slobodan unos).</summary>
    public Guid? PartnerId { get; set; }
    public string PartnerName { get; set; } = string.Empty;
    public string? PartnerJib { get; set; }
    public string? PartnerAddress { get; set; }
    public string Currency { get; set; } = "BAM";

    public DateOnly CalculationDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public InterestRateType RateType { get; set; } = InterestRateType.StatutoryFBiH;
    public decimal? CustomAnnualRatePct { get; set; }
    public InterestCalculationMethod Method { get; set; } = InterestCalculationMethod.Proportional;
    public DayCountConvention DayCount { get; set; } = DayCountConvention.ActualActual;
    public PaymentAllocationOrder AllocationOrder { get; set; } = PaymentAllocationOrder.PrincipalFirst;

    /// <summary>Član 3. Zakona o visini stope zatezne kamate FBiH: obračunata kamata ne prelazi glavnicu.</summary>
    public bool CapInterestAtPrincipal { get; set; } = true;
    public string? Notes { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<InterestInvoice> Invoices { get; set; } = new List<InterestInvoice>();
    public ICollection<InterestPayment> Payments { get; set; } = new List<InterestPayment>();
    public ICollection<InterestExpense> Expenses { get; set; } = new List<InterestExpense>();
}

/// <summary>
/// Račun (faktura / osnovica zaduženja) unutar kamatnog lista.
/// SourceModule + SourceDocumentId osiguravaju idempotentno povlačenje iz povezanih modula (IOpenItemsProvider).
/// </summary>
public sealed class InterestInvoice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid InterestCaseId { get; set; }
    public InterestCase InterestCase { get; set; } = null!;

    public string InvoiceNumber { get; set; } = string.Empty;
    public DateOnly IssueDate { get; set; }
    public DateOnly DueDate { get; set; }
    public decimal Amount { get; set; }
    public string? Description { get; set; }

    public string? SourceModule { get; set; }
    public string? SourceDocumentId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Uplata / plaćanje unutar kamatnog lista.
/// </summary>
public sealed class InterestPayment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid InterestCaseId { get; set; }
    public InterestCase InterestCase { get; set; } = null!;

    public string ReferenceNumber { get; set; } = string.Empty;
    public DateOnly PaymentDate { get; set; }
    public decimal Amount { get; set; }
    public Guid? LinkedInvoiceId { get; set; }
    public string? Description { get; set; }

    public string? SourceModule { get; set; }
    public string? SourceDocumentId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Trošak opomene ili postupka (relevantno za ZOO čl. 313 redoslijed namirenja).
/// </summary>
public sealed class InterestExpense
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid InterestCaseId { get; set; }
    public InterestCase InterestCase { get; set; } = null!;

    public DateOnly ExpenseDate { get; set; }
    public decimal Amount { get; set; }
    public string Description { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

// --- Domenski događaji modula Kamate ---

public sealed record InterestCaseCalculatedEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid? TenantId,
    Guid CaseId,
    string CaseNumber,
    decimal GrandTotalDue) : IDomainEvent
{
    public string SourceModule => KamatePermissions.ModuleKey;
}

public sealed record InterestCaseUpdatedEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid? TenantId,
    Guid CaseId,
    string CaseNumber) : IDomainEvent
{
    public string SourceModule => KamatePermissions.ModuleKey;
}

public sealed record LoanPlanSavedEvent(
    Guid EventId,
    DateTimeOffset OccurredAt,
    Guid? TenantId,
    Guid LoanPlanId,
    string PlanName,
    decimal PrincipalAmount) : IDomainEvent
{
    public string SourceModule => KamatePermissions.ModuleKey;
}
