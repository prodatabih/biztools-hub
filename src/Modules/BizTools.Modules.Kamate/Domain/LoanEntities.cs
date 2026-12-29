namespace BizTools.Modules.Kamate.Domain;

public enum LoanRepaymentType
{
    /// <summary>Jednaki mjesečni anuiteti (standardna bankarska otplata).</summary>
    Annuity = 1,
    /// <summary>Jednake mjesečne otplate glavnice (degresivna rata).</summary>
    Linear = 2
}

public enum LoanFeeHandling
{
    /// <summary>Naknada za obradu se plaća unaprijed (umanjuje neto isplatu i ulazi u EKS).</summary>
    DeductedUpfront = 1,
    /// <summary>Naknada za obradu se finansira iz kredita (dodaje na glavnicu za obračun rate).</summary>
    CapitalizedIntoPrincipal = 2
}

public enum GracePeriodMode
{
    /// <summary>Tokom grejs perioda plaća se samo kamata (glavnica miruje).</summary>
    InterestOnly = 1,
    /// <summary>Tokom grejs perioda kamata se kapitalizuje i dodaje na glavnicu.</summary>
    CapitalizeInterest = 2
}

public enum ExtraPaymentEffect
{
    /// <summary>Zadržava istu mjesečnu ratu i skraćuje preostali rok otplate.</summary>
    ShortenTerm = 1,
    /// <summary>Zadržava prvobitni rok otplate i smanjuje mjesečnu ratu.</summary>
    ReduceInstallment = 2
}

/// <summary>
/// Kreditni plan / ponuda banke sa svim naknadama, troškovima i proračunom EKS-a (shema kamate, RLS).
/// </summary>
public sealed class LoanPlan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }

    public string Name { get; set; } = string.Empty;
    public Guid? BankPartnerId { get; set; }
    public string BankName { get; set; } = string.Empty;
    public string Currency { get; set; } = "BAM";
    public DateOnly DisbursementDate { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public DateOnly? FirstPaymentDate { get; set; }

    public decimal PrincipalAmount { get; set; }
    public int TermMonths { get; set; }
    public decimal NominalAnnualRatePct { get; set; }

    /// <summary>EKS koju je banka navela u ponudi (opciono — služi za uporedbu sa izračunatim EKS-om).</summary>
    public decimal? BankQuotedEksPct { get; set; }

    public LoanRepaymentType RepaymentType { get; set; } = LoanRepaymentType.Annuity;

    // Troškovi i naknade banke
    public decimal ProcessingFeePct { get; set; }
    public decimal ProcessingFeeFixed { get; set; }
    public LoanFeeHandling ProcessingFeeHandling { get; set; } = LoanFeeHandling.DeductedUpfront;
    public decimal MonthlyAccountFee { get; set; }
    public decimal UpfrontOtherCosts { get; set; }
    public decimal InsuranceUpfront { get; set; }
    public decimal InsuranceMonthly { get; set; }
    public decimal InsuranceAnnual { get; set; }

    // Grejs period i interkalarna kamata
    public int GracePeriodMonths { get; set; }
    public GracePeriodMode GraceMode { get; set; } = GracePeriodMode.InterestOnly;
    public int IntercalaryDays { get; set; }

    public bool IsApprovedActive { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<LoanExtraPayment> ExtraPayments { get; set; } = new List<LoanExtraPayment>();
    public ICollection<LoanRatePhase> RatePhases { get; set; } = new List<LoanRatePhase>();
}

/// <summary>
/// Vanredna / prijevremena uplata u okviru kreditnog plana.
/// </summary>
public sealed class LoanExtraPayment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid LoanPlanId { get; set; }
    public LoanPlan LoanPlan { get; set; } = null!;

    public int MonthNumber { get; set; }
    public decimal Amount { get; set; }
    public decimal FeePct { get; set; }
    public ExtraPaymentEffect Effect { get; set; } = ExtraPaymentEffect.ShortenTerm;
    public string? Description { get; set; }
}

/// <summary>
/// Promjena nominalne kamatne stope od određenog mjeseca otplate (višefazne stope).
/// </summary>
public sealed class LoanRatePhase
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid LoanPlanId { get; set; }
    public LoanPlan LoanPlan { get; set; } = null!;

    public int FromMonth { get; set; }
    public decimal AnnualRatePct { get; set; }
    public string? Description { get; set; }
}
