using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Events;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Partners;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Kamate.Application.Dtos;
using BizTools.Modules.Kamate.Application.Engine;
using BizTools.Modules.Kamate.Domain;
using BizTools.Modules.Kamate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Modules.Kamate.Application.Services;

/// <summary>
/// Aplikacijski servis za Planer kredita, EKS, obrnuti izračun, poređenje ponuda i javni kalkulator.
/// Implementira ILoanScheduleProvider radi izlaganja mjesečnih projekcija otplate drugim modulima (npr. Bilans).
/// </summary>
public sealed class LoanPlanService(
    KamateDbContext db,
    ITenantScopeGuard tenantScope,
    IModuleEntitlementService moduleEntitlements,
    IPartnerService partnerService,
    IEventBus eventBus,
    IAuditWriter audit) : ILoanScheduleProvider
{
    public string ModuleKey => KamatePermissions.ModuleKey;

    private async Task EnsureModuleEnabledAsync(Guid tenantId, CancellationToken ct)
    {
        if (!await moduleEntitlements.IsModuleEnabledAsync(tenantId, KamatePermissions.ModuleKey, ct))
            throw DomainException.Forbidden("module.disabled", "Modul 'Kamatni list i Planer kredita' nije uključen za ovu firmu.");
    }

    // --- Stateless simulacija i obrnuti izračun (za javni kalkulator i Workspace) ---

    public LoanCalculationResult Simulate(SaveLoanPlanRequest request)
    {
        if (request.ExtraPayments is { Count: > 60 } || request.RatePhases is { Count: > 24 })
            throw DomainException.Validation("krediti.too_many_rules", "Maksimalno je podržano 60 vanrednih uplata i 24 kamatne faze.");

        return LoanPlannerEngine.Calculate(BuildInput(null, request, request.BankName ?? "Ponuda banke"));
    }

    public ReverseSolveResult ReverseSolve(LoanReverseSolveRequest request)
    {
        var baseInput = BuildInput(null, request.BasePlan, request.BasePlan.BankName ?? "Ponuda banke");
        var mode = request.Mode?.Trim().ToUpperInvariant() ?? string.Empty;

        return mode switch
        {
            "FROM_EKS" => LoanPlannerEngine.SolveNominalRateFromEks(baseInput, request.TargetValue),
            "FROM_INSTALLMENT" => LoanPlannerEngine.SolveNominalRateFromInstallment(baseInput, request.TargetValue),
            _ => throw DomainException.Validation("krediti.invalid_reverse_mode", "Podržani režimi obrnutog izračuna su FROM_EKS i FROM_INSTALLMENT.")
        };
    }

    // --- Workspace CRUD ---

    public async Task<IReadOnlyList<LoanPlanSummaryDto>> ListPlansAsync(Guid tenantId, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanReadTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        return await db.LoanPlans
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId)
            .OrderByDescending(p => p.UpdatedAt)
            .Select(p => new LoanPlanSummaryDto(
                p.Id, p.TenantId, p.Name, p.BankPartnerId, p.BankName, p.Currency,
                p.DisbursementDate, p.PrincipalAmount, p.TermMonths, p.NominalAnnualRatePct,
                p.BankQuotedEksPct, p.RepaymentType, p.IsApprovedActive, p.UpdatedAt))
            .ToListAsync(ct);
    }

    public async Task<LoanPlanDetailDto> GetPlanAsync(Guid tenantId, Guid planId, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanReadTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var entity = await db.LoanPlans
            .AsNoTracking()
            .Include(p => p.ExtraPayments)
            .Include(p => p.RatePhases)
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == planId, ct)
            ?? throw DomainException.NotFound("krediti.plan_not_found", "Kreditni plan nije pronađen.");

        return MapDetail(entity);
    }

    public async Task<LoanPlanDetailDto> CreatePlanAsync(Guid tenantId, SaveLoanPlanRequest request, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var (bankPartnerId, bankName) = await ResolveBankAsync(tenantId, request, ct);
        ValidatePlanRequest(request, bankName);

        // Provjeri deterministički obračun prije snimanja
        LoanPlannerEngine.Calculate(BuildInput(null, request, bankName), includeStressScenarios: false, includeExtraSavings: false);

        var entity = new LoanPlan
        {
            TenantId = tenantId,
            Name = request.Name.Trim(),
            BankPartnerId = bankPartnerId,
            BankName = bankName,
            Currency = string.IsNullOrWhiteSpace(request.Currency) ? "BAM" : request.Currency.Trim().ToUpperInvariant(),
            DisbursementDate = request.DisbursementDate ?? DateOnly.FromDateTime(DateTime.UtcNow),
            FirstPaymentDate = request.FirstPaymentDate,
            PrincipalAmount = Math.Round(request.PrincipalAmount, 2, MidpointRounding.AwayFromZero),
            TermMonths = request.TermMonths,
            NominalAnnualRatePct = request.NominalAnnualRatePct,
            BankQuotedEksPct = request.BankQuotedEksPct,
            RepaymentType = request.RepaymentType,
            ProcessingFeePct = request.ProcessingFeePct,
            ProcessingFeeFixed = request.ProcessingFeeFixed,
            ProcessingFeeHandling = request.ProcessingFeeHandling,
            MonthlyAccountFee = request.MonthlyAccountFee,
            UpfrontOtherCosts = request.UpfrontOtherCosts,
            InsuranceUpfront = request.InsuranceUpfront,
            InsuranceMonthly = request.InsuranceMonthly,
            InsuranceAnnual = request.InsuranceAnnual,
            GracePeriodMonths = request.GracePeriodMonths,
            GraceMode = request.GraceMode,
            IntercalaryDays = request.IntercalaryDays,
            IsApprovedActive = request.IsApprovedActive,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        foreach (var ex in request.ExtraPayments ?? [])
        {
            entity.ExtraPayments.Add(new LoanExtraPayment
            {
                TenantId = tenantId,
                MonthNumber = ex.MonthNumber,
                Amount = Math.Round(ex.Amount, 2, MidpointRounding.AwayFromZero),
                FeePct = ex.FeePct,
                Effect = ex.Effect,
                Description = ex.Description
            });
        }

        foreach (var ph in request.RatePhases ?? [])
        {
            entity.RatePhases.Add(new LoanRatePhase
            {
                TenantId = tenantId,
                FromMonth = ph.FromMonth,
                AnnualRatePct = ph.AnnualRatePct,
                Description = ph.Description
            });
        }

        db.LoanPlans.Add(entity);
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            KamatePermissions.ModuleKey, "krediti.plan_created", "LoanPlan", entity.Id.ToString(),
            $"Sačuvan kreditni plan '{entity.Name}' ({entity.BankName}, {entity.PrincipalAmount:N2} {entity.Currency}).",
            tenantId: tenantId, ct: ct);

        await eventBus.PublishAsync(
            new LoanPlanSavedEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, tenantId, entity.Id, entity.Name, entity.PrincipalAmount), ct);

        return MapDetail(entity);
    }

    public async Task<LoanPlanDetailDto> UpdatePlanAsync(Guid tenantId, Guid planId, SaveLoanPlanRequest request, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var entity = await db.LoanPlans
            .Include(p => p.ExtraPayments)
            .Include(p => p.RatePhases)
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == planId, ct)
            ?? throw DomainException.NotFound("krediti.plan_not_found", "Kreditni plan nije pronađen.");

        var (bankPartnerId, bankName) = await ResolveBankAsync(tenantId, request, ct);
        ValidatePlanRequest(request, bankName);
        LoanPlannerEngine.Calculate(BuildInput(planId, request, bankName), includeStressScenarios: false, includeExtraSavings: false);

        entity.Name = request.Name.Trim();
        entity.BankPartnerId = bankPartnerId;
        entity.BankName = bankName;
        entity.Currency = string.IsNullOrWhiteSpace(request.Currency) ? "BAM" : request.Currency.Trim().ToUpperInvariant();
        entity.DisbursementDate = request.DisbursementDate ?? entity.DisbursementDate;
        entity.FirstPaymentDate = request.FirstPaymentDate;
        entity.PrincipalAmount = Math.Round(request.PrincipalAmount, 2, MidpointRounding.AwayFromZero);
        entity.TermMonths = request.TermMonths;
        entity.NominalAnnualRatePct = request.NominalAnnualRatePct;
        entity.BankQuotedEksPct = request.BankQuotedEksPct;
        entity.RepaymentType = request.RepaymentType;
        entity.ProcessingFeePct = request.ProcessingFeePct;
        entity.ProcessingFeeFixed = request.ProcessingFeeFixed;
        entity.ProcessingFeeHandling = request.ProcessingFeeHandling;
        entity.MonthlyAccountFee = request.MonthlyAccountFee;
        entity.UpfrontOtherCosts = request.UpfrontOtherCosts;
        entity.InsuranceUpfront = request.InsuranceUpfront;
        entity.InsuranceMonthly = request.InsuranceMonthly;
        entity.InsuranceAnnual = request.InsuranceAnnual;
        entity.GracePeriodMonths = request.GracePeriodMonths;
        entity.GraceMode = request.GraceMode;
        entity.IntercalaryDays = request.IntercalaryDays;
        entity.IsApprovedActive = request.IsApprovedActive;
        entity.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        entity.UpdatedAt = DateTimeOffset.UtcNow;

        if (request.ExtraPayments is not null)
        {
            db.LoanExtraPayments.RemoveRange(entity.ExtraPayments);
            foreach (var ex in request.ExtraPayments)
            {
                db.LoanExtraPayments.Add(new LoanExtraPayment
                {
                    TenantId = tenantId,
                    LoanPlanId = planId,
                    MonthNumber = ex.MonthNumber,
                    Amount = Math.Round(ex.Amount, 2, MidpointRounding.AwayFromZero),
                    FeePct = ex.FeePct,
                    Effect = ex.Effect,
                    Description = ex.Description
                });
            }
        }

        if (request.RatePhases is not null)
        {
            db.LoanRatePhases.RemoveRange(entity.RatePhases);
            foreach (var ph in request.RatePhases)
            {
                db.LoanRatePhases.Add(new LoanRatePhase
                {
                    TenantId = tenantId,
                    LoanPlanId = planId,
                    FromMonth = ph.FromMonth,
                    AnnualRatePct = ph.AnnualRatePct,
                    Description = ph.Description
                });
            }
        }

        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            KamatePermissions.ModuleKey, "krediti.plan_updated", "LoanPlan", entity.Id.ToString(),
            $"Ažuriran kreditni plan '{entity.Name}' ({entity.BankName}).",
            tenantId: tenantId, ct: ct);

        await eventBus.PublishAsync(
            new LoanPlanSavedEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, tenantId, entity.Id, entity.Name, entity.PrincipalAmount), ct);

        return await GetPlanAsync(tenantId, planId, ct);
    }

    public async Task DeletePlanAsync(Guid tenantId, Guid planId, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var entity = await db.LoanPlans.FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == planId, ct)
            ?? throw DomainException.NotFound("krediti.plan_not_found", "Kreditni plan nije pronađen.");

        db.LoanPlans.Remove(entity);
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            KamatePermissions.ModuleKey, "krediti.plan_deleted", "LoanPlan", planId.ToString(),
            $"Obrisan kreditni plan '{entity.Name}'.",
            tenantId: tenantId, ct: ct);
    }

    public async Task<LoanCalculationResult> CalculatePlanAsync(Guid tenantId, Guid planId, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanReadTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var entity = await db.LoanPlans
            .AsNoTracking()
            .Include(p => p.ExtraPayments)
            .Include(p => p.RatePhases)
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == planId, ct)
            ?? throw DomainException.NotFound("krediti.plan_not_found", "Kreditni plan nije pronađen.");

        return LoanPlannerEngine.Calculate(MapToInput(entity));
    }

    public async Task<LoanComparisonResultDto> ComparePlansAsync(Guid tenantId, IReadOnlyList<Guid> planIds, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanReadTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var query = db.LoanPlans
            .AsNoTracking()
            .Include(p => p.ExtraPayments)
            .Include(p => p.RatePhases)
            .Where(p => p.TenantId == tenantId);

        if (planIds.Count > 0)
            query = query.Where(p => planIds.Contains(p.Id));

        var plans = await query.OrderBy(p => p.Name).Take(10).ToListAsync(ct);
        if (plans.Count == 0)
            return new LoanComparisonResultDto([], null, null, "Nema sačuvanih ponuda kredita za poređenje.");

        var calculated = plans.Select(p => (Plan: p, Result: LoanPlannerEngine.Calculate(MapToInput(p), includeStressScenarios: false))).ToList();
        var minCost = calculated.Min(x => x.Result.TotalCreditCost);
        var minEks = calculated.Min(x => x.Result.ComputedEksPct);

        var items = calculated.Select(x => new LoanComparisonItemDto(
            x.Plan.Id,
            x.Plan.Name,
            x.Plan.BankName,
            x.Plan.Currency,
            x.Result.PrincipalAmount,
            x.Result.TermMonths,
            x.Result.ActualMonths,
            x.Result.NominalAnnualRatePct,
            x.Result.ComputedEksPct,
            x.Result.BankQuotedEksPct,
            x.Result.FirstRegularInstallment,
            x.Result.TotalInterest,
            x.Result.TotalFeesAndCosts,
            x.Result.TotalCreditCost,
            x.Result.TotalAmountRepaid,
            Math.Round(x.Result.TotalCreditCost - minCost, 2, MidpointRounding.AwayFromZero),
            x.Result.TotalCreditCost == minCost,
            x.Result.ComputedEksPct == minEks)).ToList();

        var bestCost = items.First(i => i.IsBestByTotalCost);
        var bestEks = items.First(i => i.IsBestByEks);
        var maxSavings = items.Max(i => i.ExtraCostVsBest);

        var summary = items.Count == 1
            ? $"Analizirana ponuda '{bestCost.Name}' ({bestCost.BankName}) ima stvarni EKS {bestCost.ComputedEksPct:0.00} %."
            : $"Najpovoljnija ponuda po ukupnom trošku je '{bestCost.Name}' ({bestCost.BankName}) sa uštedom do {maxSavings:N2} {bestCost.Currency} u odnosu na najskuplju ponudu; najniži EKS ima '{bestEks.Name}' ({bestEks.ComputedEksPct:0.00} %).";

        return new LoanComparisonResultDto(items, bestCost.Name, bestEks.Name, summary);
    }

    // --- ILoanScheduleProvider (za Analizu bilansa i projekcije novčanih tokova) ---

    public async Task<IReadOnlyList<LoanScheduleProjectionDto>> GetMonthlyProjectionsAsync(
        Guid tenantId,
        int fiscalYear,
        CancellationToken ct = default)
    {
        if (!await moduleEntitlements.IsModuleEnabledAsync(tenantId, KamatePermissions.ModuleKey, ct))
            return [];

        var activePlans = await db.LoanPlans
            .AsNoTracking()
            .Include(p => p.ExtraPayments)
            .Include(p => p.RatePhases)
            .Where(p => p.TenantId == tenantId && p.IsApprovedActive)
            .ToListAsync(ct);

        var result = new List<LoanScheduleProjectionDto>();
        foreach (var plan in activePlans)
        {
            var calc = LoanPlannerEngine.Calculate(MapToInput(plan), includeStressScenarios: false, includeExtraSavings: false);
            var yearMonths = calc.Schedule
                .Where(r => r.PaymentDate.Year == fiscalYear)
                .GroupBy(r => new { r.PaymentDate.Year, r.PaymentDate.Month })
                .OrderBy(g => g.Key.Month)
                .Select(g => new LoanScheduleProjectionMonthDto(
                    g.Key.Year,
                    g.Key.Month,
                    Math.Round(g.Sum(x => x.PrincipalPaid + x.ExtraPayment), 2, MidpointRounding.AwayFromZero),
                    Math.Round(g.Sum(x => x.InterestPaid), 2, MidpointRounding.AwayFromZero),
                    Math.Round(g.Sum(x => x.MonthlyFee + x.InsuranceCost + x.ExtraPaymentFee), 2, MidpointRounding.AwayFromZero),
                    Math.Round(g.Sum(x => x.TotalCashOutflow), 2, MidpointRounding.AwayFromZero),
                    g.Last().EndingBalance))
                .ToList();

            if (yearMonths.Count > 0)
            {
                result.Add(new LoanScheduleProjectionDto(plan.Id, plan.Name, plan.BankName, plan.Currency, yearMonths));
            }
        }

        return result;
    }

    // --- Helperi ---

    private async Task<(Guid? BankPartnerId, string BankName)> ResolveBankAsync(Guid tenantId, SaveLoanPlanRequest request, CancellationToken ct)
    {
        if (request.BankPartnerId.HasValue)
        {
            var partner = await partnerService.GetByIdAsync(tenantId, request.BankPartnerId.Value, ct);
            return (partner.Id, string.IsNullOrWhiteSpace(request.BankName) ? partner.Name : request.BankName.Trim());
        }
        return (null, request.BankName?.Trim() ?? string.Empty);
    }

    private static void ValidatePlanRequest(SaveLoanPlanRequest r, string bankName)
    {
        if (string.IsNullOrWhiteSpace(r.Name) || r.Name.Trim().Length > 200)
            throw DomainException.Validation("krediti.invalid_name", "Naziv kreditnog plana je obavezan.");
        if (string.IsNullOrWhiteSpace(bankName))
            throw DomainException.Validation("krediti.bank_required", "Naziv banke je obavezan.");
    }

    private static LoanCalculationInput BuildInput(Guid? planId, SaveLoanPlanRequest r, string bankName) => new(
        PlanId: planId,
        Name: string.IsNullOrWhiteSpace(r.Name) ? "Simulacija kredita" : r.Name.Trim(),
        BankName: bankName,
        Currency: string.IsNullOrWhiteSpace(r.Currency) ? "BAM" : r.Currency.Trim().ToUpperInvariant(),
        DisbursementDate: r.DisbursementDate ?? DateOnly.FromDateTime(DateTime.UtcNow),
        FirstPaymentDate: r.FirstPaymentDate,
        PrincipalAmount: r.PrincipalAmount,
        TermMonths: r.TermMonths,
        NominalAnnualRatePct: r.NominalAnnualRatePct,
        BankQuotedEksPct: r.BankQuotedEksPct,
        RepaymentType: r.RepaymentType,
        ProcessingFeePct: r.ProcessingFeePct,
        ProcessingFeeFixed: r.ProcessingFeeFixed,
        ProcessingFeeHandling: r.ProcessingFeeHandling,
        MonthlyAccountFee: r.MonthlyAccountFee,
        UpfrontOtherCosts: r.UpfrontOtherCosts,
        InsuranceUpfront: r.InsuranceUpfront,
        InsuranceMonthly: r.InsuranceMonthly,
        InsuranceAnnual: r.InsuranceAnnual,
        GracePeriodMonths: r.GracePeriodMonths,
        GraceMode: r.GraceMode,
        IntercalaryDays: r.IntercalaryDays,
        ExtraPayments: r.ExtraPayments,
        RatePhases: r.RatePhases);

    private static LoanCalculationInput MapToInput(LoanPlan p) => new(
        PlanId: p.Id,
        Name: p.Name,
        BankName: p.BankName,
        Currency: p.Currency,
        DisbursementDate: p.DisbursementDate,
        FirstPaymentDate: p.FirstPaymentDate,
        PrincipalAmount: p.PrincipalAmount,
        TermMonths: p.TermMonths,
        NominalAnnualRatePct: p.NominalAnnualRatePct,
        BankQuotedEksPct: p.BankQuotedEksPct,
        RepaymentType: p.RepaymentType,
        ProcessingFeePct: p.ProcessingFeePct,
        ProcessingFeeFixed: p.ProcessingFeeFixed,
        ProcessingFeeHandling: p.ProcessingFeeHandling,
        MonthlyAccountFee: p.MonthlyAccountFee,
        UpfrontOtherCosts: p.UpfrontOtherCosts,
        InsuranceUpfront: p.InsuranceUpfront,
        InsuranceMonthly: p.InsuranceMonthly,
        InsuranceAnnual: p.InsuranceAnnual,
        GracePeriodMonths: p.GracePeriodMonths,
        GraceMode: p.GraceMode,
        IntercalaryDays: p.IntercalaryDays,
        ExtraPayments: p.ExtraPayments.OrderBy(e => e.MonthNumber)
            .Select(e => new LoanExtraPaymentInput(e.MonthNumber, e.Amount, e.FeePct, e.Effect, e.Description)).ToList(),
        RatePhases: p.RatePhases.OrderBy(r => r.FromMonth)
            .Select(r => new LoanRatePhaseInput(r.FromMonth, r.AnnualRatePct, r.Description)).ToList());

    private static LoanPlanDetailDto MapDetail(LoanPlan p) => new(
        p.Id, p.TenantId, p.Name, p.BankPartnerId, p.BankName, p.Currency, p.DisbursementDate, p.FirstPaymentDate,
        p.PrincipalAmount, p.TermMonths, p.NominalAnnualRatePct, p.BankQuotedEksPct, p.RepaymentType,
        p.ProcessingFeePct, p.ProcessingFeeFixed, p.ProcessingFeeHandling, p.MonthlyAccountFee, p.UpfrontOtherCosts,
        p.InsuranceUpfront, p.InsuranceMonthly, p.InsuranceAnnual, p.GracePeriodMonths, p.GraceMode, p.IntercalaryDays,
        p.IsApprovedActive, p.Notes, p.CreatedAt, p.UpdatedAt,
        p.ExtraPayments.OrderBy(e => e.MonthNumber).Select(e => new LoanExtraPaymentDto(e.Id, e.MonthNumber, e.Amount, e.FeePct, e.Effect, e.Description)).ToList(),
        p.RatePhases.OrderBy(r => r.FromMonth).Select(r => new LoanRatePhaseDto(r.Id, r.FromMonth, r.AnnualRatePct, r.Description)).ToList());
}
