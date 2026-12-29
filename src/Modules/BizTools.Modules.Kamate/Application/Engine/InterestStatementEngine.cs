using BizTools.Core.Contracts.Common;
using BizTools.Modules.Kamate.Domain;

namespace BizTools.Modules.Kamate.Application.Engine;

public sealed record InterestRatePeriodInput(
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    decimal AnnualRatePct,
    string LegalBasis);

public sealed record InterestInvoiceInput(
    Guid Id,
    string InvoiceNumber,
    DateOnly IssueDate,
    DateOnly DueDate,
    decimal Amount,
    string? Description);

public sealed record InterestPaymentInput(
    Guid Id,
    string ReferenceNumber,
    DateOnly PaymentDate,
    decimal Amount,
    Guid? LinkedInvoiceId,
    string? Description);

public sealed record InterestExpenseInput(
    Guid Id,
    DateOnly ExpenseDate,
    decimal Amount,
    string Description);

public sealed record InterestStatementInput(
    Guid? CaseId,
    string CaseNumber,
    string Title,
    string CreditorName,
    string CreditorJib,
    string? CreditorAddress,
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
    IReadOnlyList<InterestRatePeriodInput> RateSchedule,
    IReadOnlyList<InterestInvoiceInput> Invoices,
    IReadOnlyList<InterestPaymentInput> Payments,
    IReadOnlyList<InterestExpenseInput> Expenses);

public sealed record InterestTimelineRow(
    int Sequence,
    DateOnly PeriodFrom,
    DateOnly PeriodTo,
    int Days,
    string EventType, // "RACUN" | "UPLATA" | "TROSAK" | "OBRACUN" | "PROMJENA_STOPE"
    string DocumentNumber,
    string Description,
    decimal DebitAmount,
    decimal CreditAmount,
    decimal PrincipalBase,
    decimal AnnualRatePct,
    int DaysInYear,
    decimal PeriodInterest,
    decimal InterestPaidInEvent,
    decimal CumulativeUnpaidInterest,
    decimal RemainingPrincipal,
    decimal TotalBalance);

public sealed record InterestInvoiceSummary(
    Guid InvoiceId,
    string InvoiceNumber,
    DateOnly IssueDate,
    DateOnly DueDate,
    decimal OriginalAmount,
    decimal PaidPrincipal,
    decimal RemainingPrincipal,
    decimal AccruedInterest,
    decimal CappedInterestReduction,
    decimal PaidInterest,
    decimal RemainingInterest,
    int DelayDays,
    bool WasCapped,
    string Status);

public sealed record InterestStatementResult(
    Guid? CaseId,
    string CaseNumber,
    string Title,
    string CreditorName,
    string CreditorJib,
    string? CreditorAddress,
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
    decimal TotalInvoiced,
    decimal TotalExpenses,
    decimal TotalPaid,
    decimal PaidPrincipal,
    decimal RemainingPrincipal,
    decimal PaidExpenses,
    decimal RemainingExpenses,
    decimal TotalAccruedInterest,
    decimal TotalCappedReduction,
    decimal PaidInterest,
    decimal RemainingInterest,
    decimal OverpaymentCredit,
    decimal GrandTotalDue,
    int TotalOverdueDays,
    decimal WeightedAverageRatePct,
    IReadOnlyList<InterestInvoiceSummary> InvoiceSummaries,
    IReadOnlyList<InterestTimelineRow> TimelineRows,
    DateTimeOffset ComputedAt);

/// <summary>
/// Deterministički obračunski engine za kamatni list (zatezna i ugovorna kamata za FBiH, RS, Brčko distrikt).
/// </summary>
public static class InterestStatementEngine
{
    private sealed class InvoiceState
    {
        public required InterestInvoiceInput Input { get; init; }
        public decimal RemainingPrincipal { get; set; }
        public decimal PaidPrincipal { get; set; }
        public decimal AccruedInterestRaw { get; set; }
        public decimal AccruedInterestEffective { get; set; }
        public decimal CappedReduction { get; set; }
        public decimal PaidInterest { get; set; }
        public int DelayDays { get; set; }
        public bool WasCapped { get; set; }

        public decimal RemainingInterest => Math.Max(0m, AccruedInterestEffective - PaidInterest);
    }

    private sealed class ExpenseState
    {
        public required InterestExpenseInput Input { get; init; }
        public decimal Remaining { get; set; }
        public decimal Paid { get; set; }
    }

    public static InterestStatementResult Calculate(InterestStatementInput input)
    {
        if (input.RateType == InterestRateType.ContractualFixed)
        {
            if (input.CustomAnnualRatePct is null || input.CustomAnnualRatePct < 0m || input.CustomAnnualRatePct > 200m)
                throw DomainException.Validation("INVALID_CUSTOM_RATE", "Ugovorna godišnja kamatna stopa mora biti između 0 % i 200 %.");
        }
        else if (input.RateSchedule.Count == 0)
        {
            throw DomainException.Validation("MISSING_RATE_SCHEDULE", "Za odabrani entitet nisu definisane zakonske kamatne stope.");
        }

        var orderedRates = input.RateSchedule
            .OrderBy(r => r.EffectiveFrom)
            .ToList();

        var invoiceStates = input.Invoices
            .OrderBy(i => i.DueDate)
            .ThenBy(i => i.IssueDate)
            .ThenBy(i => i.InvoiceNumber, StringComparer.OrdinalIgnoreCase)
            .Select(i => new InvoiceState
            {
                Input = i,
                RemainingPrincipal = Round2(i.Amount)
            })
            .ToList();

        var expenseStates = input.Expenses
            .Where(e => e.ExpenseDate <= input.CalculationDate)
            .OrderBy(e => e.ExpenseDate)
            .Select(e => new ExpenseState
            {
                Input = e,
                Remaining = Round2(e.Amount)
            })
            .ToList();

        var activePayments = input.Payments
            .Where(p => p.PaymentDate <= input.CalculationDate)
            .OrderBy(p => p.PaymentDate)
            .ThenBy(p => p.ReferenceNumber, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Skup svih značajnih datuma do datuma obračuna
        var dateSet = new SortedSet<DateOnly>();
        foreach (var inv in invoiceStates)
        {
            if (inv.Input.DueDate <= input.CalculationDate)
                dateSet.Add(inv.Input.DueDate);
        }
        foreach (var pay in activePayments)
            dateSet.Add(pay.PaymentDate);
        foreach (var exp in expenseStates)
            dateSet.Add(exp.Input.ExpenseDate);

        if (dateSet.Count > 0)
            dateSet.Add(input.CalculationDate);

        var timeline = new List<InterestTimelineRow>();
        var sequence = 1;
        decimal overpaymentCredit = 0m;
        decimal weightedRateNumerator = 0m;
        decimal weightedRateDenominator = 0m;

        // Pratimo koji su računi i troškovi već evidentirani u vremenskoj liniji
        var activatedInvoices = new HashSet<Guid>();
        var activatedExpenses = new HashSet<Guid>();
        var activeExpensesList = new List<ExpenseState>();
        var activeInvoicesList = new List<InvoiceState>();

        // Uplate koje su stigle prije bilo kojeg dospjelog računa
        var processedPaymentIds = new HashSet<Guid>();

        DateOnly? prevDate = null;

        foreach (var currentDate in dateSet)
        {
            // 1. Obračun kamate za interval (prevDate, currentDate] za sve već dospjele neplaćene račune
            if (prevDate.HasValue && currentDate > prevDate.Value)
            {
                var overdueInvoices = activeInvoicesList
                    .Where(i => i.RemainingPrincipal > 0m && i.Input.DueDate <= prevDate.Value)
                    .ToList();

                if (overdueInvoices.Count > 0)
                {
                    var subPeriods = SplitSubPeriods(prevDate.Value, currentDate, input.RateType, input.CustomAnnualRatePct, input.DayCount, orderedRates);

                    foreach (var sub in subPeriods)
                    {
                        decimal totalPeriodInterest = 0m;
                        decimal principalBaseSum = 0m;

                        foreach (var inv in overdueInvoices)
                        {
                            if (inv.RemainingPrincipal <= 0m) continue;
                            principalBaseSum += inv.RemainingPrincipal;
                            inv.DelayDays += sub.Days;

                            var rawInterest = ComputeInterest(inv.RemainingPrincipal, sub.RatePct, sub.Days, sub.DaysInYear, input.Method);
                            inv.AccruedInterestRaw += rawInterest;

                            var effectiveAdd = rawInterest;
                            if (input.CapInterestAtPrincipal)
                            {
                                var maxAllowed = Round2(inv.Input.Amount);
                                var remainingRoom = Math.Max(0m, maxAllowed - inv.AccruedInterestEffective);
                                if (effectiveAdd > remainingRoom)
                                {
                                    inv.CappedReduction += (effectiveAdd - remainingRoom);
                                    effectiveAdd = remainingRoom;
                                    inv.WasCapped = true;
                                }
                            }

                            inv.AccruedInterestEffective += effectiveAdd;
                            totalPeriodInterest += effectiveAdd;
                        }

                        var roundedPeriodInterest = Round2(totalPeriodInterest);
                        weightedRateNumerator += principalBaseSum * sub.Days * sub.RatePct;
                        weightedRateDenominator += principalBaseSum * sub.Days;

                        var remPrincipalNow = Round2(activeInvoicesList.Sum(x => x.RemainingPrincipal));
                        var remInterestNow = Round2(activeInvoicesList.Sum(x => x.RemainingInterest));
                        var remExpensesNow = Round2(activeExpensesList.Sum(x => x.Remaining));

                        timeline.Add(new InterestTimelineRow(
                            Sequence: sequence++,
                            PeriodFrom: sub.From,
                            PeriodTo: sub.To,
                            Days: sub.Days,
                            EventType: sub.IsRateChangeBoundary ? "PROMJENA_STOPE" : "OBRACUN",
                            DocumentNumber: "—",
                            Description: $"Obračun kamate ({sub.From:dd.MM.yyyy} – {sub.To:dd.MM.yyyy}, {sub.Days} d @ {sub.RatePct:0.##} %)",
                            DebitAmount: 0m,
                            CreditAmount: 0m,
                            PrincipalBase: Round2(principalBaseSum),
                            AnnualRatePct: sub.RatePct,
                            DaysInYear: sub.DaysInYear,
                            PeriodInterest: roundedPeriodInterest,
                            InterestPaidInEvent: 0m,
                            CumulativeUnpaidInterest: remInterestNow,
                            RemainingPrincipal: remPrincipalNow,
                            TotalBalance: Round2(remPrincipalNow + remInterestNow + remExpensesNow)));
                    }
                }
            }

            // 2. Aktiviraj troškove na currentDate
            foreach (var exp in expenseStates.Where(e => e.Input.ExpenseDate == currentDate && !activatedExpenses.Contains(e.Input.Id)))
            {
                activatedExpenses.Add(exp.Input.Id);
                activeExpensesList.Add(exp);

                // Ako postoji pretplata od ranije, odmah zatvori trošak
                if (overpaymentCredit > 0m && exp.Remaining > 0m)
                {
                    var apply = Math.Min(overpaymentCredit, exp.Remaining);
                    exp.Remaining -= apply;
                    exp.Paid += apply;
                    overpaymentCredit -= apply;
                }

                var remPrincipalNow = Round2(activeInvoicesList.Sum(x => x.RemainingPrincipal));
                var remInterestNow = Round2(activeInvoicesList.Sum(x => x.RemainingInterest));
                var remExpensesNow = Round2(activeExpensesList.Sum(x => x.Remaining));

                timeline.Add(new InterestTimelineRow(
                    Sequence: sequence++,
                    PeriodFrom: currentDate,
                    PeriodTo: currentDate,
                    Days: 0,
                    EventType: "TROSAK",
                    DocumentNumber: "TROŠAK",
                    Description: exp.Input.Description,
                    DebitAmount: Round2(exp.Input.Amount),
                    CreditAmount: 0m,
                    PrincipalBase: remPrincipalNow,
                    AnnualRatePct: GetRateForDate(currentDate, input.RateType, input.CustomAnnualRatePct, orderedRates),
                    DaysInYear: GetDaysInYear(currentDate, input.DayCount),
                    PeriodInterest: 0m,
                    InterestPaidInEvent: 0m,
                    CumulativeUnpaidInterest: remInterestNow,
                    RemainingPrincipal: remPrincipalNow,
                    TotalBalance: Round2(remPrincipalNow + remInterestNow + remExpensesNow)));
            }

            // 3. Aktiviraj račune koji dospijevaju na currentDate
            foreach (var inv in invoiceStates.Where(i => i.Input.DueDate == currentDate && !activatedInvoices.Contains(i.Input.Id)))
            {
                activatedInvoices.Add(inv.Input.Id);
                activeInvoicesList.Add(inv);

                // Ako postoji pretplata od ranijih uplata prije dospijeća, odmah umanji glavnicu
                if (overpaymentCredit > 0m && inv.RemainingPrincipal > 0m)
                {
                    var apply = Math.Min(overpaymentCredit, inv.RemainingPrincipal);
                    inv.RemainingPrincipal -= apply;
                    inv.PaidPrincipal += apply;
                    overpaymentCredit -= apply;
                }

                var remPrincipalNow = Round2(activeInvoicesList.Sum(x => x.RemainingPrincipal));
                var remInterestNow = Round2(activeInvoicesList.Sum(x => x.RemainingInterest));
                var remExpensesNow = Round2(activeExpensesList.Sum(x => x.Remaining));

                timeline.Add(new InterestTimelineRow(
                    Sequence: sequence++,
                    PeriodFrom: currentDate,
                    PeriodTo: currentDate,
                    Days: 0,
                    EventType: "RACUN",
                    DocumentNumber: inv.Input.InvoiceNumber,
                    Description: string.IsNullOrWhiteSpace(inv.Input.Description)
                        ? $"Dospijeće računa {inv.Input.InvoiceNumber} (izdat {inv.Input.IssueDate:dd.MM.yyyy})"
                        : $"{inv.Input.Description} (izdat {inv.Input.IssueDate:dd.MM.yyyy})",
                    DebitAmount: Round2(inv.Input.Amount),
                    CreditAmount: 0m,
                    PrincipalBase: remPrincipalNow,
                    AnnualRatePct: GetRateForDate(currentDate, input.RateType, input.CustomAnnualRatePct, orderedRates),
                    DaysInYear: GetDaysInYear(currentDate, input.DayCount),
                    PeriodInterest: 0m,
                    InterestPaidInEvent: 0m,
                    CumulativeUnpaidInterest: remInterestNow,
                    RemainingPrincipal: remPrincipalNow,
                    TotalBalance: Round2(remPrincipalNow + remInterestNow + remExpensesNow)));
            }

            // 4. Obradi uplate na currentDate
            foreach (var pay in activePayments.Where(p => p.PaymentDate == currentDate && !processedPaymentIds.Contains(p.Id)))
            {
                processedPaymentIds.Add(pay.Id);
                var remainingPay = Round2(pay.Amount);
                decimal interestPaidHere = 0m;

                // Ako je uplata eksplicitno vezana za račun koji još nije dospio, ipak možemo umanjiti njegovu glavnicu odmah!
                if (pay.LinkedInvoiceId.HasValue)
                {
                    var linked = invoiceStates.FirstOrDefault(i => i.Input.Id == pay.LinkedInvoiceId.Value);
                    if (linked is not null)
                    {
                        if (input.AllocationOrder == PaymentAllocationOrder.LegalZoo313)
                        {
                            // Prvo kamata na taj račun, zatim glavnica tog računa
                            var payInt = Math.Min(remainingPay, linked.RemainingInterest);
                            linked.PaidInterest += payInt;
                            interestPaidHere += payInt;
                            remainingPay -= payInt;

                            var payPrin = Math.Min(remainingPay, linked.RemainingPrincipal);
                            linked.RemainingPrincipal -= payPrin;
                            linked.PaidPrincipal += payPrin;
                            remainingPay -= payPrin;
                        }
                        else
                        {
                            var payPrin = Math.Min(remainingPay, linked.RemainingPrincipal);
                            linked.RemainingPrincipal -= payPrin;
                            linked.PaidPrincipal += payPrin;
                            remainingPay -= payPrin;

                            if (input.AllocationOrder == PaymentAllocationOrder.LinkedInvoiceThenFifo && remainingPay > 0m)
                            {
                                var payInt = Math.Min(remainingPay, linked.RemainingInterest);
                                linked.PaidInterest += payInt;
                                interestPaidHere += payInt;
                                remainingPay -= payInt;
                            }
                        }
                    }
                }

                if (remainingPay > 0m)
                {
                    switch (input.AllocationOrder)
                    {
                        case PaymentAllocationOrder.LegalZoo313:
                            // 1. Troškovi
                            foreach (var exp in activeExpensesList.Where(e => e.Remaining > 0m))
                            {
                                if (remainingPay <= 0m) break;
                                var apply = Math.Min(remainingPay, exp.Remaining);
                                exp.Remaining -= apply;
                                exp.Paid += apply;
                                remainingPay -= apply;
                            }
                            // 2. Kamata (FIFO po dospijeću)
                            foreach (var inv in activeInvoicesList.Where(i => i.RemainingInterest > 0m))
                            {
                                if (remainingPay <= 0m) break;
                                var apply = Math.Min(remainingPay, inv.RemainingInterest);
                                inv.PaidInterest += apply;
                                interestPaidHere += apply;
                                remainingPay -= apply;
                            }
                            // 3. Glavnica (FIFO po dospijeću)
                            foreach (var inv in activeInvoicesList.Where(i => i.RemainingPrincipal > 0m))
                            {
                                if (remainingPay <= 0m) break;
                                var apply = Math.Min(remainingPay, inv.RemainingPrincipal);
                                inv.RemainingPrincipal -= apply;
                                inv.PaidPrincipal += apply;
                                remainingPay -= apply;
                            }
                            break;

                        case PaymentAllocationOrder.PrincipalFirst:
                        case PaymentAllocationOrder.LinkedInvoiceThenFifo:
                            // 1. Glavnica (FIFO po dospijeću)
                            foreach (var inv in activeInvoicesList.Where(i => i.RemainingPrincipal > 0m))
                            {
                                if (remainingPay <= 0m) break;
                                var apply = Math.Min(remainingPay, inv.RemainingPrincipal);
                                inv.RemainingPrincipal -= apply;
                                inv.PaidPrincipal += apply;
                                remainingPay -= apply;
                            }
                            // 2. Troškovi
                            foreach (var exp in activeExpensesList.Where(e => e.Remaining > 0m))
                            {
                                if (remainingPay <= 0m) break;
                                var apply = Math.Min(remainingPay, exp.Remaining);
                                exp.Remaining -= apply;
                                exp.Paid += apply;
                                remainingPay -= apply;
                            }
                            // 3. Kamata
                            foreach (var inv in activeInvoicesList.Where(i => i.RemainingInterest > 0m))
                            {
                                if (remainingPay <= 0m) break;
                                var apply = Math.Min(remainingPay, inv.RemainingInterest);
                                inv.PaidInterest += apply;
                                interestPaidHere += apply;
                                remainingPay -= apply;
                            }
                            break;
                    }
                }

                // Ako ostane višak uplate, čuva se kao pretplata za buduće račune
                if (remainingPay > 0m)
                {
                    overpaymentCredit += remainingPay;
                }

                var remPrincipalNow = Round2(activeInvoicesList.Sum(x => x.RemainingPrincipal));
                var remInterestNow = Round2(activeInvoicesList.Sum(x => x.RemainingInterest));
                var remExpensesNow = Round2(activeExpensesList.Sum(x => x.Remaining));

                timeline.Add(new InterestTimelineRow(
                    Sequence: sequence++,
                    PeriodFrom: currentDate,
                    PeriodTo: currentDate,
                    Days: 0,
                    EventType: "UPLATA",
                    DocumentNumber: string.IsNullOrWhiteSpace(pay.ReferenceNumber) ? "UPLATA" : pay.ReferenceNumber,
                    Description: string.IsNullOrWhiteSpace(pay.Description) ? "Uplata dužnika" : pay.Description,
                    DebitAmount: 0m,
                    CreditAmount: Round2(pay.Amount),
                    PrincipalBase: remPrincipalNow,
                    AnnualRatePct: GetRateForDate(currentDate, input.RateType, input.CustomAnnualRatePct, orderedRates),
                    DaysInYear: GetDaysInYear(currentDate, input.DayCount),
                    PeriodInterest: 0m,
                    InterestPaidInEvent: Round2(interestPaidHere),
                    CumulativeUnpaidInterest: remInterestNow,
                    RemainingPrincipal: remPrincipalNow,
                    TotalBalance: Round2(remPrincipalNow + remInterestNow + remExpensesNow)));
            }

            prevDate = currentDate;
        }

        // Računi koji dospijevaju nakon datuma obračuna: ako ima pretplate, ne ulaze u kašnjenje
        var invoiceSummaries = invoiceStates.Select(st =>
        {
            var status = st.Input.DueDate > input.CalculationDate
                ? "Nije dospjelo"
                : st.RemainingPrincipal <= 0.005m && st.RemainingInterest <= 0.005m
                    ? "Zatvoreno"
                    : st.PaidPrincipal > 0m || st.PaidInterest > 0m
                        ? "Djelimično"
                        : "Neplaćeno";

            return new InterestInvoiceSummary(
                InvoiceId: st.Input.Id,
                InvoiceNumber: st.Input.InvoiceNumber,
                IssueDate: st.Input.IssueDate,
                DueDate: st.Input.DueDate,
                OriginalAmount: Round2(st.Input.Amount),
                PaidPrincipal: Round2(st.PaidPrincipal),
                RemainingPrincipal: Round2(st.RemainingPrincipal),
                AccruedInterest: Round2(st.AccruedInterestEffective),
                CappedInterestReduction: Round2(st.CappedReduction),
                PaidInterest: Round2(st.PaidInterest),
                RemainingInterest: Round2(st.RemainingInterest),
                DelayDays: st.DelayDays,
                WasCapped: st.WasCapped,
                Status: status);
        }).ToList();

        var totalInvoiced = Round2(invoiceStates.Sum(i => i.Input.Amount));
        var totalExpenses = Round2(expenseStates.Sum(e => e.Input.Amount));
        var totalPaid = Round2(activePayments.Sum(p => p.Amount));
        var paidPrincipal = Round2(invoiceStates.Sum(i => i.PaidPrincipal));
        var remainingPrincipal = Round2(invoiceStates.Sum(i => i.RemainingPrincipal));
        var paidExpenses = Round2(expenseStates.Sum(e => e.Paid));
        var remainingExpenses = Round2(expenseStates.Sum(e => e.Remaining));
        var totalAccruedInterest = Round2(invoiceStates.Sum(i => i.AccruedInterestEffective));
        var totalCappedReduction = Round2(invoiceStates.Sum(i => i.CappedReduction));
        var paidInterest = Round2(invoiceStates.Sum(i => i.PaidInterest));
        var remainingInterest = Round2(invoiceStates.Sum(i => i.RemainingInterest));
        var grandTotalDue = Round2(Math.Max(0m, remainingPrincipal + remainingInterest + remainingExpenses - overpaymentCredit));

        var totalOverdueDays = timeline
            .Where(t => t.Days > 0)
            .Sum(t => t.Days);

        var weightedAvgRate = weightedRateDenominator > 0m
            ? Math.Round(weightedRateNumerator / weightedRateDenominator, 4, MidpointRounding.AwayFromZero)
            : (input.RateType == InterestRateType.ContractualFixed ? (input.CustomAnnualRatePct ?? 0m) : 0m);

        return new InterestStatementResult(
            CaseId: input.CaseId,
            CaseNumber: input.CaseNumber,
            Title: input.Title,
            CreditorName: input.CreditorName,
            CreditorJib: input.CreditorJib,
            CreditorAddress: input.CreditorAddress,
            PartnerName: input.PartnerName,
            PartnerJib: input.PartnerJib,
            PartnerAddress: input.PartnerAddress,
            Currency: input.Currency,
            CalculationDate: input.CalculationDate,
            RateType: input.RateType,
            CustomAnnualRatePct: input.CustomAnnualRatePct,
            Method: input.Method,
            DayCount: input.DayCount,
            AllocationOrder: input.AllocationOrder,
            CapInterestAtPrincipal: input.CapInterestAtPrincipal,
            TotalInvoiced: totalInvoiced,
            TotalExpenses: totalExpenses,
            TotalPaid: totalPaid,
            PaidPrincipal: paidPrincipal,
            RemainingPrincipal: remainingPrincipal,
            PaidExpenses: paidExpenses,
            RemainingExpenses: remainingExpenses,
            TotalAccruedInterest: totalAccruedInterest,
            TotalCappedReduction: totalCappedReduction,
            PaidInterest: paidInterest,
            RemainingInterest: remainingInterest,
            OverpaymentCredit: Round2(overpaymentCredit),
            GrandTotalDue: grandTotalDue,
            TotalOverdueDays: totalOverdueDays,
            WeightedAverageRatePct: weightedAvgRate,
            InvoiceSummaries: invoiceSummaries,
            TimelineRows: timeline,
            ComputedAt: DateTimeOffset.UtcNow);
    }

    private sealed record SubPeriod(DateOnly From, DateOnly To, int Days, decimal RatePct, int DaysInYear, bool IsRateChangeBoundary);

    private static List<SubPeriod> SplitSubPeriods(
        DateOnly startExclusive,
        DateOnly endInclusive,
        InterestRateType rateType,
        decimal? customRatePct,
        DayCountConvention dayCount,
        IReadOnlyList<InterestRatePeriodInput> orderedRates)
    {
        var cutPoints = new SortedSet<DateOnly> { startExclusive, endInclusive };

        // Granice promjene zakonskih stopa (EffectFrom - 1 je kraj starog perioda)
        if (rateType != InterestRateType.ContractualFixed)
        {
            foreach (var r in orderedRates)
            {
                var beforeStart = r.EffectiveFrom.AddDays(-1);
                if (beforeStart > startExclusive && beforeStart < endInclusive)
                    cutPoints.Add(beforeStart);
                if (r.EffectiveTo.HasValue && r.EffectiveTo.Value > startExclusive && r.EffectiveTo.Value < endInclusive)
                    cutPoints.Add(r.EffectiveTo.Value);
            }
        }

        // Granice kalendarske godine za Actual/Actual (prestupne godine)
        if (dayCount == DayCountConvention.ActualActual)
        {
            for (var year = startExclusive.Year; year < endInclusive.Year; year++)
            {
                var dec31 = new DateOnly(year, 12, 31);
                if (dec31 > startExclusive && dec31 < endInclusive)
                    cutPoints.Add(dec31);
            }
        }

        var points = cutPoints.ToList();
        var result = new List<SubPeriod>(points.Count - 1);
        decimal? lastRate = null;

        for (var i = 0; i < points.Count - 1; i++)
        {
            var fromExcl = points[i];
            var toIncl = points[i + 1];
            var days = toIncl.DayNumber - fromExcl.DayNumber;
            if (days <= 0) continue;

            var firstAccrualDay = fromExcl.AddDays(1);
            var rate = GetRateForDate(firstAccrualDay, rateType, customRatePct, orderedRates);
            var daysInYear = GetDaysInYear(firstAccrualDay, dayCount);
            var isRateBoundary = lastRate.HasValue && lastRate.Value != rate;
            lastRate = rate;

            result.Add(new SubPeriod(firstAccrualDay, toIncl, days, rate, daysInYear, isRateBoundary));
        }

        return result;
    }

    private static decimal GetRateForDate(
        DateOnly date,
        InterestRateType rateType,
        decimal? customRatePct,
        IReadOnlyList<InterestRatePeriodInput> orderedRates)
    {
        if (rateType == InterestRateType.ContractualFixed)
            return customRatePct ?? 0m;

        var match = orderedRates.LastOrDefault(r => r.EffectiveFrom <= date && (r.EffectiveTo is null || date <= r.EffectiveTo.Value));
        if (match is not null)
            return match.AnnualRatePct;

        // Ako je datum prije najstarije evidentirane stope, koristi najstariju dostupnu
        return orderedRates.First().AnnualRatePct;
    }

    private static int GetDaysInYear(DateOnly date, DayCountConvention dayCount) => dayCount switch
    {
        DayCountConvention.Actual365 => 365,
        DayCountConvention.Actual360 => 360,
        DayCountConvention.ActualActual => DateTime.IsLeapYear(date.Year) ? 366 : 365,
        _ => 365
    };

    private static decimal ComputeInterest(
        decimal principal,
        decimal annualRatePct,
        int days,
        int daysInYear,
        InterestCalculationMethod method)
    {
        if (principal <= 0m || annualRatePct <= 0m || days <= 0)
            return 0m;

        if (method == InterestCalculationMethod.Proportional)
        {
            return principal * (annualRatePct / 100m) * days / daysInYear;
        }

        // Konformni metod: G * ((1 + p/100)^(d/D) - 1)
        var rateDouble = (double)(annualRatePct / 100m);
        var factor = Math.Pow(1.0 + rateDouble, (double)days / daysInYear) - 1.0;
        return principal * (decimal)factor;
    }

    private static decimal Round2(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
