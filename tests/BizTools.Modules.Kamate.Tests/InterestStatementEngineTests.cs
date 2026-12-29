using BizTools.Modules.Kamate.Application.Engine;
using BizTools.Modules.Kamate.Domain;
using Xunit;

namespace BizTools.Modules.Kamate.Tests;

public sealed class InterestStatementEngineTests
{
    private static readonly IReadOnlyList<InterestRatePeriodInput> FbihRates =
    [
        new(new DateOnly(2004, 6, 16), new DateOnly(2020, 2, 26), 12.00m, "Zakon FBiH 12%"),
        new(new DateOnly(2020, 2, 27), null, 10.00m, "Zakon FBiH 10% (Sl. novine 18/20)")
    ];

    [Fact]
    public void Proportional_SimpleInvoice_CalculatesExactDaysAndInterest()
    {
        var input = new InterestStatementInput(
            CaseId: Guid.NewGuid(),
            CaseNumber: "KL-1",
            Title: "Test",
            CreditorName: "Povjerilac d.o.o.",
            CreditorJib: "4200000000001",
            CreditorAddress: null,
            PartnerName: "Dužnik d.o.o.",
            PartnerJib: null,
            PartnerAddress: null,
            Currency: "BAM",
            CalculationDate: new DateOnly(2025, 4, 10),
            RateType: InterestRateType.StatutoryFBiH,
            CustomAnnualRatePct: null,
            Method: InterestCalculationMethod.Proportional,
            DayCount: DayCountConvention.Actual365,
            AllocationOrder: PaymentAllocationOrder.PrincipalFirst,
            CapInterestAtPrincipal: true,
            RateSchedule: FbihRates,
            Invoices: [new InterestInvoiceInput(Guid.NewGuid(), "RN-1", new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 10), 10_000m, null)],
            Payments: [],
            Expenses: []);

        var res = InterestStatementEngine.Calculate(input);

        // Od 10.01.2025 do 10.04.2025 = 90 dana @ 10% / 365 = 10000 * 0.10 * 90 / 365 = 246.58
        Assert.Equal(90, res.TotalOverdueDays);
        Assert.Equal(10_000m, res.RemainingPrincipal);
        Assert.Equal(246.58m, res.TotalAccruedInterest);
        Assert.Equal(10_246.58m, res.GrandTotalDue);
    }

    [Fact]
    public void StatutoryFBiH_SplitsRateChangeAcrossFeb2020Boundary()
    {
        var input = new InterestStatementInput(
            CaseId: Guid.NewGuid(),
            CaseNumber: "KL-2",
            Title: "Promjena stope",
            CreditorName: "Povjerilac",
            CreditorJib: "4200000000001",
            CreditorAddress: null,
            PartnerName: "Dužnik",
            PartnerJib: null,
            PartnerAddress: null,
            Currency: "BAM",
            CalculationDate: new DateOnly(2020, 3, 10),
            RateType: InterestRateType.StatutoryFBiH,
            CustomAnnualRatePct: null,
            Method: InterestCalculationMethod.Proportional,
            DayCount: DayCountConvention.Actual365,
            AllocationOrder: PaymentAllocationOrder.PrincipalFirst,
            CapInterestAtPrincipal: false,
            RateSchedule: FbihRates,
            Invoices: [new InterestInvoiceInput(Guid.NewGuid(), "RN-2", new DateOnly(2020, 1, 1), new DateOnly(2020, 2, 16), 36_500m, null)],
            Payments: [],
            Expenses: []);

        var res = InterestStatementEngine.Calculate(input);

        // 17.02..26.02 = 10 dana @ 12% -> 36500 * 0.12 * 10 / 365 = 120.00
        // 27.02..10.03 = 13 dana (2020 je prestupna: 27,28,29 feb + 1..10 mar = 13) @ 10% -> 36500 * 0.10 * 13 / 365 = 130.00
        Assert.Equal(23, res.TotalOverdueDays);
        Assert.Equal(250.00m, res.TotalAccruedInterest);
    }

    [Fact]
    public void LegalZoo313_AppliesPaymentToExpensesThenInterestThenPrincipal()
    {
        var invId = Guid.NewGuid();
        var input = new InterestStatementInput(
            CaseId: Guid.NewGuid(),
            CaseNumber: "KL-3",
            Title: "ZOO 313",
            CreditorName: "Povjerilac",
            CreditorJib: "4200000000001",
            CreditorAddress: null,
            PartnerName: "Dužnik",
            PartnerJib: null,
            PartnerAddress: null,
            Currency: "BAM",
            CalculationDate: new DateOnly(2025, 7, 1),
            RateType: InterestRateType.ContractualFixed,
            CustomAnnualRatePct: 10m,
            Method: InterestCalculationMethod.Proportional,
            DayCount: DayCountConvention.Actual365,
            AllocationOrder: PaymentAllocationOrder.LegalZoo313,
            CapInterestAtPrincipal: false,
            RateSchedule: [],
            Invoices: [new InterestInvoiceInput(invId, "RN-1", new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 1), 10_000m, null)],
            Payments: [new InterestPaymentInput(Guid.NewGuid(), "IZV-1", new DateOnly(2025, 7, 1), 1_000m, null, null)],
            Expenses: [new InterestExpenseInput(Guid.NewGuid(), new DateOnly(2025, 2, 1), 100m, "Opomena")]);

        var res = InterestStatementEngine.Calculate(input);

        // Do 01.07.2025 = 181 dan -> kamata = 10000 * 0.10 * 181 / 365 = 495.89
        // Uplata 1000 KM po ZOO 313: 100 KM trošak + 495.89 KM kamata + 404.11 KM glavnica
        Assert.Equal(100m, res.PaidExpenses);
        Assert.Equal(0m, res.RemainingExpenses);
        Assert.Equal(495.89m, res.PaidInterest);
        Assert.Equal(0m, res.RemainingInterest);
        Assert.Equal(404.11m, res.PaidPrincipal);
        Assert.Equal(9_595.89m, res.RemainingPrincipal);
    }

    [Fact]
    public void FbihCapAtPrincipal_CapsInterestAtOriginalInvoiceAmount()
    {
        var input = new InterestStatementInput(
            CaseId: Guid.NewGuid(),
            CaseNumber: "KL-4",
            Title: "Cap test",
            CreditorName: "Povjerilac",
            CreditorJib: "4200000000001",
            CreditorAddress: null,
            PartnerName: "Dužnik",
            PartnerJib: null,
            PartnerAddress: null,
            Currency: "BAM",
            CalculationDate: new DateOnly(2036, 1, 1),
            RateType: InterestRateType.ContractualFixed,
            CustomAnnualRatePct: 12m,
            Method: InterestCalculationMethod.Proportional,
            DayCount: DayCountConvention.Actual365,
            AllocationOrder: PaymentAllocationOrder.PrincipalFirst,
            CapInterestAtPrincipal: true,
            RateSchedule: [],
            Invoices: [new InterestInvoiceInput(Guid.NewGuid(), "RN-OLD", new DateOnly(2020, 1, 1), new DateOnly(2020, 1, 1), 5_000m, null)],
            Payments: [],
            Expenses: []);

        var res = InterestStatementEngine.Calculate(input);

        // 16 godina @ 12% bi bilo ~9600, ali cap ograničava na 5000 KM
        Assert.Equal(5_000m, res.TotalAccruedInterest);
        Assert.True(res.TotalCappedReduction > 4_000m);
        Assert.True(res.InvoiceSummaries[0].WasCapped);
    }
}
