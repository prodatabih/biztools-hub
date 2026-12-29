using BizTools.Modules.Kamate.Application.Engine;
using BizTools.Modules.Kamate.Domain;
using Xunit;

namespace BizTools.Modules.Kamate.Tests;

public sealed class LoanPlannerEngineTests
{
    [Fact]
    public void AnnuityLoan_NoFees_ComputesExactInstallmentAndEks()
    {
        var input = new LoanCalculationInput(
            PlanId: null,
            Name: "Test kredit",
            BankName: "Banka A",
            Currency: "BAM",
            DisbursementDate: new DateOnly(2026, 1, 1),
            FirstPaymentDate: new DateOnly(2026, 2, 1),
            PrincipalAmount: 50_000m,
            TermMonths: 60,
            NominalAnnualRatePct: 6.00m,
            BankQuotedEksPct: null,
            RepaymentType: LoanRepaymentType.Annuity);

        var res = LoanPlannerEngine.Calculate(input);

        // Standardni anuitet za 50.000 KM, 60 mj, 6% NKS = 966.64 KM
        Assert.Equal(966.64m, res.FirstRegularInstallment);
        Assert.Equal(60, res.Schedule.Count);
        Assert.Equal(0m, res.Schedule[^1].EndingBalance);
        Assert.Equal(50_000m, res.TotalPrincipalRepaid);
        // Efektivna godišnja stopa za 6% mjesečno složeno je ~(1 + 0.005)^12 - 1 = 6.17%
        Assert.InRange(res.ComputedEksPct, 6.10m, 6.25m);
    }

    [Fact]
    public void AnnuityLoan_WithUpfrontAndMonthlyFees_IncreasesEksAboveNks()
    {
        var input = new LoanCalculationInput(
            PlanId: null,
            Name: "Kredit sa naknadama",
            BankName: "Banka B",
            Currency: "BAM",
            DisbursementDate: new DateOnly(2026, 1, 1),
            FirstPaymentDate: new DateOnly(2026, 2, 1),
            PrincipalAmount: 20_000m,
            TermMonths: 36,
            NominalAnnualRatePct: 5.50m,
            BankQuotedEksPct: 7.20m,
            RepaymentType: LoanRepaymentType.Annuity,
            ProcessingFeePct: 1.50m, // 300 KM
            MonthlyAccountFee: 8.00m, // 288 KM
            UpfrontOtherCosts: 150m);

        var res = LoanPlannerEngine.Calculate(input);

        Assert.Equal(300m, res.ProcessingFeeTotal);
        Assert.Equal(19_550m, res.NetDisbursedAmount);
        Assert.True(res.ComputedEksPct > 7.00m, $"Očekivan EKS > 7%, dobijen {res.ComputedEksPct}%");
        Assert.Equal(300m + 288m + 150m, res.TotalFeesAndCosts);
    }

    [Fact]
    public void ReverseSolve_FromEks_RecoversExactNominalRate()
    {
        var baseInput = new LoanCalculationInput(
            PlanId: null,
            Name: "Obrnuti test",
            BankName: "Banka C",
            Currency: "BAM",
            DisbursementDate: new DateOnly(2026, 1, 1),
            FirstPaymentDate: new DateOnly(2026, 2, 1),
            PrincipalAmount: 30_000m,
            TermMonths: 48,
            NominalAnnualRatePct: 6.25m,
            BankQuotedEksPct: null,
            RepaymentType: LoanRepaymentType.Annuity,
            ProcessingFeePct: 1.00m,
            MonthlyAccountFee: 5.00m);

        var forward = LoanPlannerEngine.Calculate(baseInput);
        var reversed = LoanPlannerEngine.SolveNominalRateFromEks(baseInput with { NominalAnnualRatePct = 0m }, forward.ComputedEksPct);

        Assert.InRange(Math.Abs(reversed.SolvedNominalAnnualRatePct - 6.25m), 0m, 0.05m);
        Assert.InRange(Math.Abs(reversed.Calculation.ComputedEksPct - forward.ComputedEksPct), 0m, 0.02m);
    }

    [Fact]
    public void ExtraPayment_ShortenTerm_ReducesInterestAndMonths()
    {
        var input = new LoanCalculationInput(
            PlanId: null,
            Name: "Vanredna uplata",
            BankName: "Banka D",
            Currency: "BAM",
            DisbursementDate: new DateOnly(2026, 1, 1),
            FirstPaymentDate: new DateOnly(2026, 2, 1),
            PrincipalAmount: 100_000m,
            TermMonths: 120,
            NominalAnnualRatePct: 5.00m,
            BankQuotedEksPct: null,
            RepaymentType: LoanRepaymentType.Annuity,
            ExtraPayments: [new LoanExtraPaymentInput(MonthNumber: 12, Amount: 20_000m, FeePct: 0m, Effect: ExtraPaymentEffect.ShortenTerm)]);

        var res = LoanPlannerEngine.Calculate(input);

        Assert.NotNull(res.ExtraPaymentSavings);
        Assert.True(res.ExtraPaymentSavings!.InterestSaved > 4_000m);
        Assert.True(res.ExtraPaymentSavings.MonthsSaved >= 20);
        Assert.Equal(0m, res.Schedule[^1].EndingBalance);
    }

    [Fact]
    public void StressScenarios_ReturnPlus1Plus2Plus3()
    {
        var input = new LoanCalculationInput(
            PlanId: null,
            Name: "Stres test",
            BankName: "Banka E",
            Currency: "BAM",
            DisbursementDate: new DateOnly(2026, 1, 1),
            FirstPaymentDate: new DateOnly(2026, 2, 1),
            PrincipalAmount: 50_000m,
            TermMonths: 60,
            NominalAnnualRatePct: 5.00m,
            BankQuotedEksPct: null,
            RepaymentType: LoanRepaymentType.Annuity);

        var res = LoanPlannerEngine.Calculate(input);

        Assert.Equal(3, res.StressScenarios.Count);
        Assert.True(res.StressScenarios[0].MonthlyDelta > 0m);
        Assert.True(res.StressScenarios[2].TotalInterest > res.StressScenarios[1].TotalInterest);
    }
}
