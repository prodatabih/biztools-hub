using BizTools.Core.Contracts.Common;
using BizTools.Modules.Kamate.Domain;

namespace BizTools.Modules.Kamate.Application.Engine;

public sealed record LoanExtraPaymentInput(
    int MonthNumber,
    decimal Amount,
    decimal FeePct = 0m,
    ExtraPaymentEffect Effect = ExtraPaymentEffect.ShortenTerm,
    string? Description = null);

public sealed record LoanRatePhaseInput(
    int FromMonth,
    decimal AnnualRatePct,
    string? Description = null);

public sealed record LoanCalculationInput(
    Guid? PlanId,
    string Name,
    string BankName,
    string Currency,
    DateOnly DisbursementDate,
    DateOnly? FirstPaymentDate,
    decimal PrincipalAmount,
    int TermMonths,
    decimal NominalAnnualRatePct,
    decimal? BankQuotedEksPct,
    LoanRepaymentType RepaymentType,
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
    IReadOnlyList<LoanExtraPaymentInput>? ExtraPayments = null,
    IReadOnlyList<LoanRatePhaseInput>? RatePhases = null);

public sealed record LoanInstallmentRow(
    int MonthNumber,
    DateOnly PaymentDate,
    bool IsGracePeriod,
    decimal AnnualRatePct,
    decimal OpeningBalance,
    decimal RegularInstallment,
    decimal PrincipalPaid,
    decimal InterestPaid,
    decimal MonthlyFee,
    decimal InsuranceCost,
    decimal ExtraPayment,
    decimal ExtraPaymentFee,
    decimal TotalCashOutflow,
    decimal EndingBalance,
    decimal CumulativeInterest,
    decimal CumulativePrincipal);

public sealed record LoanYearlySummaryRow(
    int YearNumber,
    int CalendarYear,
    decimal PrincipalPaid,
    decimal InterestPaid,
    decimal FeesAndInsurance,
    decimal ExtraPayments,
    decimal TotalOutflow,
    decimal EndingBalance);

public sealed record LoanStressScenario(
    decimal RateDeltaPct,
    decimal EffectiveNominalRatePct,
    decimal FirstRegularInstallment,
    decimal MonthlyDelta,
    decimal TotalInterest,
    decimal InterestDelta,
    decimal ComputedEksPct);

public sealed record LoanExtraPaymentSavings(
    decimal BaselineTotalInterest,
    decimal InterestSaved,
    int BaselineMonths,
    int ActualMonths,
    int MonthsSaved,
    decimal TotalExtraPayments,
    decimal TotalExtraPaymentFees);

public sealed record LoanCalculationResult(
    Guid? PlanId,
    string Name,
    string BankName,
    string Currency,
    DateOnly DisbursementDate,
    DateOnly FirstPaymentDate,
    decimal PrincipalAmount,
    decimal AmortizedPrincipal,
    decimal NetDisbursedAmount,
    int TermMonths,
    int ActualMonths,
    decimal NominalAnnualRatePct,
    decimal? BankQuotedEksPct,
    decimal ComputedEksPct,
    decimal? EksDifferenceVsBankPct,
    LoanRepaymentType RepaymentType,
    LoanFeeHandling ProcessingFeeHandling,
    decimal ProcessingFeeTotal,
    decimal UpfrontFeesTotal,
    decimal IntercalaryInterest,
    decimal TotalMonthlyFees,
    decimal TotalInsuranceCosts,
    decimal TotalFeesAndCosts,
    decimal FirstRegularInstallment,
    decimal MinInstallment,
    decimal MaxInstallment,
    decimal TotalInterest,
    decimal TotalPrincipalRepaid,
    decimal TotalCreditCost,
    decimal TotalAmountRepaid,
    decimal CostToPrincipalRatioPct,
    string AssessmentSummary,
    LoanExtraPaymentSavings? ExtraPaymentSavings,
    IReadOnlyList<LoanStressScenario> StressScenarios,
    IReadOnlyList<LoanYearlySummaryRow> YearlySummary,
    IReadOnlyList<LoanInstallmentRow> Schedule,
    DateTimeOffset ComputedAt);

public sealed record ReverseSolveResult(
    string Mode, // "FROM_EKS" | "FROM_INSTALLMENT"
    decimal TargetValue,
    decimal SolvedNominalAnnualRatePct,
    LoanCalculationResult Calculation);

/// <summary>
/// Deterministički engine za planer kredita, proračun EKS (po metodologiji XIRR / FBA-ABRS),
/// obrnuti izračun iz EKS-a ili rate, vanredne uplate i stres-test kamatne stope.
/// </summary>
public static class LoanPlannerEngine
{
    public static LoanCalculationResult Calculate(LoanCalculationInput input, bool includeStressScenarios = true, bool includeExtraSavings = true)
    {
        ValidateInput(input);

        var firstPaymentDate = input.FirstPaymentDate ?? input.DisbursementDate.AddMonths(1);
        var processingFee = Round2(input.PrincipalAmount * (input.ProcessingFeePct / 100m) + input.ProcessingFeeFixed);

        var amortizedPrincipal = input.ProcessingFeeHandling == LoanFeeHandling.CapitalizedIntoPrincipal
            ? Round2(input.PrincipalAmount + processingFee)
            : Round2(input.PrincipalAmount);

        var upfrontFeesWithoutProcessing = Round2(input.UpfrontOtherCosts + input.InsuranceUpfront);
        var upfrontCashFees = input.ProcessingFeeHandling == LoanFeeHandling.DeductedUpfront
            ? Round2(processingFee + upfrontFeesWithoutProcessing)
            : upfrontFeesWithoutProcessing;

        var intercalaryInterest = input.IntercalaryDays > 0
            ? Round2(amortizedPrincipal * (input.NominalAnnualRatePct / 100m) * input.IntercalaryDays / 365m)
            : 0m;

        var netDisbursed = Round2(input.PrincipalAmount - upfrontCashFees - intercalaryInterest);
        if (netDisbursed <= 0m)
            throw DomainException.Validation("INVALID_UPFRONT_FEES", "Ukupni inicijalni troškovi ne mogu biti veći ili jednaki iznosu kredita.");

        var extraByMonth = (input.ExtraPayments ?? [])
            .GroupBy(e => e.MonthNumber)
            .ToDictionary(g => g.Key, g => g.ToList());

        var ratePhases = (input.RatePhases ?? [])
            .OrderBy(p => p.FromMonth)
            .ToList();

        var schedule = new List<LoanInstallmentRow>(input.TermMonths);
        var cashFlows = new List<(DateOnly Date, double Amount)>
        {
            (input.DisbursementDate, (double)netDisbursed)
        };

        var balance = amortizedPrincipal;
        var currentAnnualRate = input.NominalAnnualRatePct;
        var repaymentMonthsTotal = Math.Max(1, input.TermMonths - input.GracePeriodMonths);

        decimal currentAnnuity = 0m;
        decimal currentLinearPrincipal = 0m;
        var initializedRepayment = false;

        decimal cumInterest = 0m;
        decimal cumPrincipal = 0m;
        decimal totalMonthlyFees = 0m;
        decimal totalInsurance = input.InsuranceUpfront;
        decimal totalExtraPaid = 0m;
        decimal totalExtraFees = 0m;

        for (var month = 1; month <= input.TermMonths && balance > 0.004m; month++)
        {
            var paymentDate = firstPaymentDate.AddMonths(month - 1);
            var isGrace = month <= input.GracePeriodMonths;

            // Provjeri promjenu kamatne stope
            var phase = ratePhases.LastOrDefault(p => p.FromMonth <= month);
            var effectiveRate = phase is not null ? phase.AnnualRatePct : input.NominalAnnualRatePct;
            var rateChanged = effectiveRate != currentAnnualRate;
            currentAnnualRate = effectiveRate;

            var monthlyRate = currentAnnualRate / 100m / 12m;
            var openingBalance = balance;

            decimal interestPaid;
            decimal principalPaid;
            decimal regularInstallment;

            if (isGrace)
            {
                var accrued = Round2(openingBalance * monthlyRate);
                if (input.GraceMode == GracePeriodMode.InterestOnly)
                {
                    interestPaid = accrued;
                    principalPaid = 0m;
                    regularInstallment = interestPaid;
                }
                else
                {
                    // Kapitalizacija kamate tokom grejs perioda
                    interestPaid = 0m;
                    principalPaid = 0m;
                    regularInstallment = 0m;
                    balance = Round2(balance + accrued);
                }
            }
            else
            {
                var remainingTerm = input.TermMonths - month + 1;
                if (!initializedRepayment || rateChanged)
                {
                    if (input.RepaymentType == LoanRepaymentType.Annuity)
                        currentAnnuity = ComputeAnnuity(balance, monthlyRate, remainingTerm);
                    else
                        currentLinearPrincipal = Round2(balance / remainingTerm);

                    initializedRepayment = true;
                }

                interestPaid = Round2(openingBalance * monthlyRate);

                if (input.RepaymentType == LoanRepaymentType.Annuity)
                {
                    if (month == input.TermMonths || currentAnnuity - interestPaid >= openingBalance)
                    {
                        principalPaid = openingBalance;
                        regularInstallment = Round2(principalPaid + interestPaid);
                    }
                    else
                    {
                        principalPaid = Round2(Math.Max(0m, currentAnnuity - interestPaid));
                        regularInstallment = Round2(principalPaid + interestPaid);
                    }
                }
                else
                {
                    principalPaid = month == input.TermMonths || currentLinearPrincipal >= openingBalance
                        ? openingBalance
                        : currentLinearPrincipal;
                    regularInstallment = Round2(principalPaid + interestPaid);
                }

                balance = Round2(openingBalance - principalPaid);
            }

            // Mjesečna naknada i osiguranje
            var monthlyFee = Round2(input.MonthlyAccountFee);
            var insuranceCost = Round2(input.InsuranceMonthly);
            if (input.InsuranceAnnual > 0m && month % 12 == 0 && balance > 0m)
            {
                insuranceCost = Round2(insuranceCost + input.InsuranceAnnual);
            }

            // Vanredna otplata u ovom mjesecu
            decimal extraPaid = 0m;
            decimal extraFee = 0m;
            var reduceInstallmentTriggered = false;

            if (extraByMonth.TryGetValue(month, out var extras) && balance > 0m)
            {
                foreach (var ex in extras)
                {
                    if (balance <= 0m) break;
                    var applied = Math.Min(Round2(ex.Amount), balance);
                    if (applied <= 0m) continue;
                    var fee = Round2(applied * (ex.FeePct / 100m));
                    balance = Round2(balance - applied);
                    extraPaid += applied;
                    extraFee += fee;
                    if (ex.Effect == ExtraPaymentEffect.ReduceInstallment)
                        reduceInstallmentTriggered = true;
                }

                if (reduceInstallmentTriggered && balance > 0m && month < input.TermMonths)
                {
                    var remAfter = input.TermMonths - month;
                    if (input.RepaymentType == LoanRepaymentType.Annuity)
                        currentAnnuity = ComputeAnnuity(balance, monthlyRate, remAfter);
                    else
                        currentLinearPrincipal = Round2(balance / remAfter);
                }
            }

            cumInterest = Round2(cumInterest + interestPaid);
            cumPrincipal = Round2(cumPrincipal + principalPaid + extraPaid);
            totalMonthlyFees = Round2(totalMonthlyFees + monthlyFee);
            totalInsurance = Round2(totalInsurance + insuranceCost);
            totalExtraPaid = Round2(totalExtraPaid + extraPaid);
            totalExtraFees = Round2(totalExtraFees + extraFee);

            var totalOutflow = Round2(regularInstallment + monthlyFee + insuranceCost + extraPaid + extraFee);
            cashFlows.Add((paymentDate, -(double)totalOutflow));

            schedule.Add(new LoanInstallmentRow(
                MonthNumber: month,
                PaymentDate: paymentDate,
                IsGracePeriod: isGrace,
                AnnualRatePct: currentAnnualRate,
                OpeningBalance: openingBalance,
                RegularInstallment: regularInstallment,
                PrincipalPaid: principalPaid,
                InterestPaid: interestPaid,
                MonthlyFee: monthlyFee,
                InsuranceCost: insuranceCost,
                ExtraPayment: extraPaid,
                ExtraPaymentFee: extraFee,
                TotalCashOutflow: totalOutflow,
                EndingBalance: balance,
                CumulativeInterest: cumInterest,
                CumulativePrincipal: cumPrincipal));
        }

        // Izračun EKS (XIRR po stvarnim datumima, 365 dana — FBA/ABRS metodologija)
        var computedEks = ComputeXirrAnnualPct(cashFlows);

        decimal? eksDiff = input.BankQuotedEksPct.HasValue
            ? Math.Round(computedEks - input.BankQuotedEksPct.Value, 2, MidpointRounding.AwayFromZero)
            : null;

        var totalFeesAndCosts = Round2(
            processingFee +
            input.UpfrontOtherCosts +
            totalInsurance +
            totalMonthlyFees +
            totalExtraFees +
            intercalaryInterest);

        var totalInterestWithIntercalary = Round2(cumInterest + intercalaryInterest);
        var totalCreditCost = Round2(cumInterest + totalFeesAndCosts);
        var totalAmountRepaid = Round2(input.PrincipalAmount + totalCreditCost);
        var costRatioPct = input.PrincipalAmount > 0m
            ? Math.Round(totalCreditCost / input.PrincipalAmount * 100m, 2, MidpointRounding.AwayFromZero)
            : 0m;

        var regularRows = schedule.Where(r => !r.IsGracePeriod).ToList();
        var firstRegularInstallment = regularRows.FirstOrDefault()?.RegularInstallment ?? schedule.FirstOrDefault()?.RegularInstallment ?? 0m;
        var minInstallment = regularRows.Count > 0 ? regularRows.Min(r => r.RegularInstallment) : 0m;
        var maxInstallment = regularRows.Count > 0 ? regularRows.Max(r => r.RegularInstallment) : 0m;

        // Godišnja rekapitulacija
        var yearlySummary = schedule
            .GroupBy(r => (r.MonthNumber - 1) / 12 + 1)
            .Select(g => new LoanYearlySummaryRow(
                YearNumber: g.Key,
                CalendarYear: g.First().PaymentDate.Year,
                PrincipalPaid: Round2(g.Sum(x => x.PrincipalPaid)),
                InterestPaid: Round2(g.Sum(x => x.InterestPaid)),
                FeesAndInsurance: Round2(g.Sum(x => x.MonthlyFee + x.InsuranceCost + x.ExtraPaymentFee)),
                ExtraPayments: Round2(g.Sum(x => x.ExtraPayment)),
                TotalOutflow: Round2(g.Sum(x => x.TotalCashOutflow)),
                EndingBalance: g.Last().EndingBalance))
            .ToList();

        // Ušteda vanrednom otplatom
        LoanExtraPaymentSavings? savings = null;
        if (includeExtraSavings && input.ExtraPayments is { Count: > 0 } && totalExtraPaid > 0m)
        {
            var baseline = Calculate(input with { ExtraPayments = null }, includeStressScenarios: false, includeExtraSavings: false);
            savings = new LoanExtraPaymentSavings(
                BaselineTotalInterest: baseline.TotalInterest,
                InterestSaved: Round2(Math.Max(0m, baseline.TotalInterest - cumInterest)),
                BaselineMonths: baseline.ActualMonths,
                ActualMonths: schedule.Count,
                MonthsSaved: Math.Max(0, baseline.ActualMonths - schedule.Count),
                TotalExtraPayments: totalExtraPaid,
                TotalExtraPaymentFees: totalExtraFees);
        }

        // Stres-test kamatne stope (+1%, +2%, +3%)
        var stressScenarios = new List<LoanStressScenario>();
        if (includeStressScenarios)
        {
            foreach (var delta in new[] { 1.0m, 2.0m, 3.0m })
            {
                var stressedPhases = input.RatePhases?
                    .Select(p => p with { AnnualRatePct = p.AnnualRatePct + delta })
                    .ToList();
                var stressed = Calculate(
                    input with
                    {
                        NominalAnnualRatePct = input.NominalAnnualRatePct + delta,
                        RatePhases = stressedPhases
                    },
                    includeStressScenarios: false,
                    includeExtraSavings: false);

                stressScenarios.Add(new LoanStressScenario(
                    RateDeltaPct: delta,
                    EffectiveNominalRatePct: input.NominalAnnualRatePct + delta,
                    FirstRegularInstallment: stressed.FirstRegularInstallment,
                    MonthlyDelta: Round2(stressed.FirstRegularInstallment - firstRegularInstallment),
                    TotalInterest: stressed.TotalInterest,
                    InterestDelta: Round2(stressed.TotalInterest - cumInterest),
                    ComputedEksPct: stressed.ComputedEksPct));
            }
        }

        var assessment = BuildAssessmentSummary(input.NominalAnnualRatePct, computedEks, input.BankQuotedEksPct, totalFeesAndCosts, costRatioPct);

        return new LoanCalculationResult(
            PlanId: input.PlanId,
            Name: input.Name,
            BankName: input.BankName,
            Currency: input.Currency,
            DisbursementDate: input.DisbursementDate,
            FirstPaymentDate: firstPaymentDate,
            PrincipalAmount: Round2(input.PrincipalAmount),
            AmortizedPrincipal: amortizedPrincipal,
            NetDisbursedAmount: netDisbursed,
            TermMonths: input.TermMonths,
            ActualMonths: schedule.Count,
            NominalAnnualRatePct: input.NominalAnnualRatePct,
            BankQuotedEksPct: input.BankQuotedEksPct,
            ComputedEksPct: computedEks,
            EksDifferenceVsBankPct: eksDiff,
            RepaymentType: input.RepaymentType,
            ProcessingFeeHandling: input.ProcessingFeeHandling,
            ProcessingFeeTotal: processingFee,
            UpfrontFeesTotal: upfrontCashFees,
            IntercalaryInterest: intercalaryInterest,
            TotalMonthlyFees: totalMonthlyFees,
            TotalInsuranceCosts: Round2(totalInsurance),
            TotalFeesAndCosts: totalFeesAndCosts,
            FirstRegularInstallment: firstRegularInstallment,
            MinInstallment: minInstallment,
            MaxInstallment: maxInstallment,
            TotalInterest: cumInterest,
            TotalPrincipalRepaid: cumPrincipal,
            TotalCreditCost: totalCreditCost,
            TotalAmountRepaid: totalAmountRepaid,
            CostToPrincipalRatioPct: costRatioPct,
            AssessmentSummary: assessment,
            ExtraPaymentSavings: savings,
            StressScenarios: stressScenarios,
            YearlySummary: yearlySummary,
            Schedule: schedule,
            ComputedAt: DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Obrnuti izračun: kada banka navede EKS i troškove obrade/vođenja, pronalazi tačnu nominalnu kamatnu stopu (NKS).
    /// </summary>
    public static ReverseSolveResult SolveNominalRateFromEks(LoanCalculationInput baseInput, decimal targetEksPct)
    {
        if (targetEksPct <= 0m || targetEksPct > 150m)
            throw DomainException.Validation("INVALID_TARGET_EKS", "Ciljani EKS mora biti između 0,01 % i 150 %.");

        var zeroCalc = Calculate(baseInput with { NominalAnnualRatePct = 0m, RatePhases = null }, includeStressScenarios: false, includeExtraSavings: false);
        if (zeroCalc.ComputedEksPct > targetEksPct)
        {
            throw DomainException.Validation(
                "TARGET_EKS_BELOW_FEE_FLOOR",
                $"Samo naknade i troškovi kredita već nose EKS od {zeroCalc.ComputedEksPct:0.00} %, što je više od zadanih {targetEksPct:0.00} %. Provjerite troškove obrade i mjesečne naknade.");
        }

        var low = 0.0m;
        var high = Math.Max(targetEksPct * 1.5m, 100m);

        for (var iter = 0; iter < 60; iter++)
        {
            var mid = (low + high) / 2m;
            var res = Calculate(baseInput with { NominalAnnualRatePct = mid, RatePhases = null }, includeStressScenarios: false, includeExtraSavings: false);
            if (Math.Abs(res.ComputedEksPct - targetEksPct) < 0.0005m)
            {
                low = high = mid;
                break;
            }
            if (res.ComputedEksPct < targetEksPct)
                low = mid;
            else
                high = mid;
        }

        var solvedNks = Math.Round((low + high) / 2m, 4, MidpointRounding.AwayFromZero);
        var fullCalc = Calculate(baseInput with { NominalAnnualRatePct = solvedNks, BankQuotedEksPct = targetEksPct, RatePhases = null });
        return new ReverseSolveResult("FROM_EKS", targetEksPct, solvedNks, fullCalc);
    }

    /// <summary>
    /// Obrnuti izračun: iz zadane mjesečne rate pronalazi tačnu nominalnu kamatnu stopu (NKS) i EKS.
    /// </summary>
    public static ReverseSolveResult SolveNominalRateFromInstallment(LoanCalculationInput baseInput, decimal targetMonthlyInstallment)
    {
        if (targetMonthlyInstallment <= 0m)
            throw DomainException.Validation("INVALID_TARGET_INSTALLMENT", "Mjesečna rata mora biti veća od 0.");

        var zeroCalc = Calculate(baseInput with { NominalAnnualRatePct = 0m, RatePhases = null }, includeStressScenarios: false, includeExtraSavings: false);
        if (targetMonthlyInstallment < zeroCalc.FirstRegularInstallment)
        {
            throw DomainException.Validation(
                "TARGET_INSTALLMENT_TOO_LOW",
                $"Minimalna rata bez kamate za ovaj rok iznosi {zeroCalc.FirstRegularInstallment:0.00} {baseInput.Currency}.");
        }

        var low = 0.0m;
        var high = 100.0m;

        for (var iter = 0; iter < 60; iter++)
        {
            var mid = (low + high) / 2m;
            var res = Calculate(baseInput with { NominalAnnualRatePct = mid, RatePhases = null }, includeStressScenarios: false, includeExtraSavings: false);
            if (Math.Abs(res.FirstRegularInstallment - targetMonthlyInstallment) < 0.005m)
            {
                low = high = mid;
                break;
            }
            if (res.FirstRegularInstallment < targetMonthlyInstallment)
                low = mid;
            else
                high = mid;
        }

        var solvedNks = Math.Round((low + high) / 2m, 4, MidpointRounding.AwayFromZero);
        var fullCalc = Calculate(baseInput with { NominalAnnualRatePct = solvedNks, RatePhases = null });
        return new ReverseSolveResult("FROM_INSTALLMENT", targetMonthlyInstallment, solvedNks, fullCalc);
    }

    private static void ValidateInput(LoanCalculationInput input)
    {
        if (input.PrincipalAmount <= 0m || input.PrincipalAmount > 1_000_000_000m)
            throw DomainException.Validation("INVALID_PRINCIPAL", "Iznos kredita mora biti veći od 0.");
        if (input.TermMonths < 1 || input.TermMonths > 600)
            throw DomainException.Validation("INVALID_TERM", "Rok otplate mora biti između 1 i 600 mjeseci.");
        if (input.NominalAnnualRatePct < 0m || input.NominalAnnualRatePct > 150m)
            throw DomainException.Validation("INVALID_RATE", "Nominalna kamatna stopa mora biti između 0 % i 150 %.");
        if (input.GracePeriodMonths < 0 || input.GracePeriodMonths >= input.TermMonths)
            throw DomainException.Validation("INVALID_GRACE", "Grejs period mora biti manji od ukupnog roka otplate.");
        if (input.ProcessingFeePct < 0m || input.ProcessingFeePct > 50m)
            throw DomainException.Validation("INVALID_PROCESSING_FEE", "Naknada za obradu (%) mora biti između 0 % i 50 %.");
        if (input.ProcessingFeeFixed < 0m || input.MonthlyAccountFee < 0m || input.UpfrontOtherCosts < 0m ||
            input.InsuranceUpfront < 0m || input.InsuranceMonthly < 0m || input.InsuranceAnnual < 0m)
            throw DomainException.Validation("NEGATIVE_FEE", "Naknade i troškovi ne mogu biti negativni.");
        if (input.IntercalaryDays < 0 || input.IntercalaryDays > 90)
            throw DomainException.Validation("INVALID_INTERCALARY_DAYS", "Broj dana interkalarne kamate mora biti između 0 i 90.");
    }

    private static decimal ComputeAnnuity(decimal principal, decimal monthlyRate, int months)
    {
        if (months <= 0) return principal;
        if (monthlyRate <= 0m) return Round2(principal / months);

        var r = (double)monthlyRate;
        var factor = Math.Pow(1.0 + r, months);
        var annuity = (double)principal * (r * factor) / (factor - 1.0);
        return Round2((decimal)annuity);
    }

    private static decimal ComputeXirrAnnualPct(IReadOnlyList<(DateOnly Date, double Amount)> cashFlows)
    {
        if (cashFlows.Count < 2) return 0m;

        var d0 = cashFlows[0].Date.DayNumber;
        var items = cashFlows.Select(cf => (Years: (cf.Date.DayNumber - d0) / 365.0, cf.Amount)).ToArray();

        double Npv(double rate)
        {
            double sum = 0.0;
            foreach (var (t, amount) in items)
            {
                sum += amount / Math.Pow(1.0 + rate, t);
            }
            return sum;
        }

        double NpvDeriv(double rate)
        {
            double sum = 0.0;
            foreach (var (t, amount) in items)
            {
                if (t == 0.0) continue;
                sum += -t * amount / Math.Pow(1.0 + rate, t + 1.0);
            }
            return sum;
        }

        // Prvo pokušaj Newton-Raphson sa provjerom granica
        double guess = 0.07;
        for (var i = 0; i < 40; i++)
        {
            var f = Npv(guess);
            if (Math.Abs(f) < 1e-9)
                return Math.Round((decimal)(guess * 100.0), 2, MidpointRounding.AwayFromZero);

            var df = NpvDeriv(guess);
            if (Math.Abs(df) < 1e-12) break;

            var next = guess - f / df;
            if (next <= -0.95 || next > 20.0 || double.IsNaN(next) || double.IsInfinity(next))
                break;

            if (Math.Abs(next - guess) < 1e-10)
            {
                guess = next;
                return Math.Round((decimal)(guess * 100.0), 2, MidpointRounding.AwayFromZero);
            }
            guess = next;
        }

        // Sigurni bisekcijski fallback (garantuje konvergenciju)
        double lo = -0.5;
        double hi = 10.0;
        double fLo = Npv(lo);
        for (var i = 0; i < 120; i++)
        {
            var mid = (lo + hi) / 2.0;
            var fMid = Npv(mid);
            if (Math.Abs(fMid) < 1e-9 || (hi - lo) < 1e-10)
            {
                guess = mid;
                break;
            }
            if ((fLo > 0 && fMid > 0) || (fLo < 0 && fMid < 0))
            {
                lo = mid;
                fLo = fMid;
            }
            else
            {
                hi = mid;
            }
            guess = mid;
        }

        return Math.Round((decimal)(guess * 100.0), 2, MidpointRounding.AwayFromZero);
    }

    private static string BuildAssessmentSummary(
        decimal nks,
        decimal eks,
        decimal? bankEks,
        decimal totalFees,
        decimal costRatioPct)
    {
        var spread = Math.Round(eks - nks, 2, MidpointRounding.AwayFromZero);
        var parts = new List<string>
        {
            $"Stvarna efektivna stopa (EKS) iznosi {eks:0.00} %, što je za {spread:0.00} p.p. više od nominalne stope ({nks:0.00} %)."
        };

        if (totalFees > 0m)
            parts.Add($"Prateće naknade i troškovi iznose ukupno {totalFees:N2} i podižu ukupnu cijenu finansiranja na {costRatioPct:0.00} % glavnice.");

        if (bankEks.HasValue)
        {
            var diff = Math.Round(eks - bankEks.Value, 2, MidpointRounding.AwayFromZero);
            if (Math.Abs(diff) <= 0.10m)
                parts.Add($"Izračunati EKS se poklapa sa ponudom banke ({bankEks.Value:0.00} %).");
            else if (diff > 0.10m)
                parts.Add($"Pažnja: izračunati EKS je za {diff:0.00} p.p. viši od navedenog u ponudi banke ({bankEks.Value:0.00} %) — provjerite skrivene troškove ili datum prve rate.");
            else
                parts.Add($"Izračunati EKS je za {Math.Abs(diff):0.00} p.p. niži od navedenog u ponudi banke ({bankEks.Value:0.00} %) — moguće je da ponuda uključuje dodatne troškove (polisa, procjena).");
        }

        return string.Join(" ", parts);
    }

    private static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
