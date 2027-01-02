using System.Globalization;
using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Modules.Bilans.Application.Engine;
using BizTools.Modules.Bilans.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Modules.Bilans.Application.Services;

public sealed record OfficialStatutoryHeaderDto(
    Guid TenantId,
    string TenantName,
    string TaxIdJib,
    string? RegistrationNumberMb,
    string? ActivityCodeKd,
    string? Address,
    string? City,
    string? Municipality,
    string? BankAccountNumber,
    string? DirectorName,
    string? AccountantName,
    string? AccountantLicenseNumber,
    Jurisdiction Jurisdiction,
    EntitySizeCategory SizeCategory,
    string Currency,
    Guid FiscalPeriodId,
    string PeriodLabel,
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    Guid? CompareFiscalPeriodId,
    string? ComparePeriodLabel,
    string AuthorityName,
    string LegalBasis);

public sealed record OfficialStatutoryAccountDto(
    string AccountCode,
    string AccountName,
    decimal GrossAmount,
    decimal AllowanceAmount,
    decimal NetAmount,
    decimal PriorAmount);

public sealed record OfficialStatutoryLineDto(
    string AopCode,
    string Label,
    string AccountGroupNote,
    string Section,
    OfficialLineKind Kind,
    int IndentLevel,
    decimal GrossAmount,
    decimal AllowanceAmount,
    decimal NetAmount,
    decimal? PriorAmount,
    decimal? ChangeAmount,
    decimal? ChangePercent,
    string? FormulaExpression,
    int? ExcelRow,
    IReadOnlyList<OfficialStatutoryAccountDto> Accounts);

public sealed record OfficialStatutoryStatementResult(
    string SchemaCode,
    string OfficialFormTitle,
    StatementType StatementType,
    Jurisdiction Jurisdiction,
    bool HasGrossAllowanceColumns,
    OfficialStatutoryHeaderDto Header,
    IReadOnlyList<OfficialStatutoryLineDto> Lines,
    decimal? TotalAssets,
    decimal? TotalLiabilitiesAndEquity,
    decimal? BalanceDifference,
    bool IsBalanced,
    bool OverdraftReclassified,
    decimal OverdraftReclassifiedAmount,
    bool UnclosedResultApplied,
    decimal? UnclosedNetResultAmount,
    bool CompareFromOpeningBalance,
    int UnmappedAccountsCount,
    IReadOnlyList<UnmappedAccountDto> UnmappedAccounts,
    IReadOnlyList<StatementValidationWarningDto> Warnings,
    DateTimeOffset ComputedAt);

public sealed record OfficialStatutoryPackageResult(
    OfficialStatutoryStatementResult BalanceSheet,
    OfficialStatutoryStatementResult IncomeStatement);

/// <summary>
/// Deterministički obračun punih zvaničnih zakonskih finansijskih izvještaja za sve tri jurisdikcije u BiH:
/// FBiH (FIA), Republika Srpska (APIF) i Brčko distrikt BiH (DFBD).
/// Radi direktno nad aktivnim bruto bilansom bez izmjene analitičkih sažetih šema.
/// </summary>
public sealed class OfficialStatutoryReportService(
    IBilansDbContext db,
    IBilansTenantScope tenantScope)
{
    private static readonly NumberFormatInfo BosnianNumberFormat = new()
    {
        NumberDecimalSeparator = ",",
        NumberGroupSeparator = ".",
        NumberDecimalDigits = 2,
        NumberGroupSizes = [3],
        NumberNegativePattern = 1
    };

    public async Task<OfficialStatutoryStatementResult> ComputeOfficialStatementAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        StatementType statementType,
        Guid? compareFiscalPeriodId = null,
        bool? reclassifyOverdraft = null,
        CancellationToken ct = default)
    {
        if (statementType is not (StatementType.BalanceSheet or StatementType.IncomeStatement))
            throw DomainException.Validation("official.unsupported_statement", "Zvanični zakonski obrasci su podržani za Bilans stanja i Bilans uspjeha.");

        if (!await tenantScope.CanAccessTenantAsync(tenantId, ct))
            throw DomainException.NotFound("TENANT_NOT_FOUND", "Firma nije pronađena.");

        var tenant = await tenantScope.GetTenantHeaderAsync(tenantId, ct);

        var period = await db.FiscalPeriods
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == fiscalPeriodId && p.TenantId == tenantId, ct)
            ?? throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(tenantId, ct);
        if (allowedYear.HasValue && period.Year != allowedYear.Value)
            throw DomainException.NotFound("PERIOD_NOT_FOUND", "Fiskalni period nije pronađen.");

        var activeImport = await db.TrialBalanceImports
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.TenantId == tenantId && i.FiscalPeriodId == fiscalPeriodId && i.IsActiveVersion, ct)
            ?? throw DomainException.PreconditionFailed(
                "NO_TRIAL_BALANCE",
                $"Za period '{period.DisplayLabel}' ne postoji aktivan bruto bilans. Prvo uvezite bruto bilans ili kartice konta.");

        var currentLines = await db.TrialBalanceLines
            .AsNoTracking()
            .Where(l => l.ImportId == activeImport.Id)
            .ToListAsync(ct);

        List<TrialBalanceLine>? compareLines = null;
        Guid? effectiveComparePeriodId = null;
        string? comparePeriodLabel = null;
        bool comparePeriodExplicitlyRequestedButEmpty = false;

        if (compareFiscalPeriodId.HasValue)
        {
            var comparePeriod = await db.FiscalPeriods
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == compareFiscalPeriodId.Value && p.TenantId == tenantId, ct);
            if (comparePeriod is not null && (!allowedYear.HasValue || comparePeriod.Year == allowedYear.Value))
            {
                var compareImport = await db.TrialBalanceImports
                    .AsNoTracking()
                    .FirstOrDefaultAsync(i => i.TenantId == tenantId && i.FiscalPeriodId == comparePeriod.Id && i.IsActiveVersion, ct);

                if (compareImport is not null)
                {
                    var cmpRows = await db.TrialBalanceLines
                        .AsNoTracking()
                        .Where(l => l.ImportId == compareImport.Id)
                        .ToListAsync(ct);
                    if (cmpRows.Count > 0)
                    {
                        compareLines = cmpRows;
                        effectiveComparePeriodId = comparePeriod.Id;
                        comparePeriodLabel = comparePeriod.DisplayLabel;
                    }
                    else
                    {
                        comparePeriodExplicitlyRequestedButEmpty = true;
                    }
                }
                else
                {
                    comparePeriodExplicitlyRequestedButEmpty = true;
                }
            }
        }

        var effectiveReclassify = reclassifyOverdraft ?? false;
        var schema = OfficialStatutorySchemas.GetSchema(tenant.Jurisdiction, statementType);

        // Za Bilans stanja, izračunaj i zvanični Bilans uspjeha radi eventualnog prenosa nezaključenog rezultata klasa 5/6/7
        decimal? computedBuNetResult = null;
        decimal? computedPriorBuNetResult = null;
        if (statementType == StatementType.BalanceSheet)
        {
            var buSchema = OfficialStatutorySchemas.GetSchema(tenant.Jurisdiction, StatementType.IncomeStatement);
            var buCur = EvaluateSingleSet(buSchema, currentLines, useOpening: false, reclassifyOverdraft: false, buNetCarryOver: null);
            var pAop = buSchema.NetProfitBuAop!;
            var lAop = buSchema.NetLossBuAop!;
            computedBuNetResult = buCur.NetValues.GetValueOrDefault(pAop) - buCur.NetValues.GetValueOrDefault(lAop);

            if (compareLines is not null && compareLines.Count > 0)
            {
                var buPrev = EvaluateSingleSet(buSchema, compareLines, useOpening: false, reclassifyOverdraft: false, buNetCarryOver: null);
                computedPriorBuNetResult = buPrev.NetValues.GetValueOrDefault(pAop) - buPrev.NetValues.GetValueOrDefault(lAop);
            }
        }

        var currentEval = EvaluateSingleSet(schema, currentLines, useOpening: false, effectiveReclassify, computedBuNetResult);

        // Uporedna kolona: iz eksplicitnog uporednog perioda, ili automatski iz Početnog stanja za Bilans stanja
        SingleSetEval? priorEval = null;
        var compareFromOpening = false;
        if (compareLines is not null && compareLines.Count > 0)
        {
            priorEval = EvaluateSingleSet(schema, compareLines, useOpening: false, effectiveReclassify, computedPriorBuNetResult);
        }
        else if (statementType == StatementType.BalanceSheet && !comparePeriodExplicitlyRequestedButEmpty)
        {
            var hasOpening = currentLines.Any(l => l.OpenDebit != 0m || l.OpenCredit != 0m);
            if (hasOpening)
            {
                priorEval = EvaluateSingleSet(schema, currentLines, useOpening: true, effectiveReclassify, buNetCarryOver: null);
                compareFromOpening = true;
                comparePeriodLabel = "Početno stanje";
            }
        }

        // Sastavi DTO linije
        var dtoLines = new List<OfficialStatutoryLineDto>(schema.Lines.Count);
        foreach (var def in schema.Lines)
        {
            var gross = currentEval.GrossValues.GetValueOrDefault(def.AopCode);
            var allow = currentEval.AllowanceValues.GetValueOrDefault(def.AopCode);
            var net = currentEval.NetValues.GetValueOrDefault(def.AopCode);
            decimal? prior = priorEval is not null ? priorEval.NetValues.GetValueOrDefault(def.AopCode) : null;
            decimal? change = prior.HasValue ? Math.Round(net - prior.Value, 2, MidpointRounding.AwayFromZero) : null;
            decimal? changePct = prior.HasValue && prior.Value != 0m
                ? Math.Round((net - prior.Value) / Math.Abs(prior.Value) * 100m, 2, MidpointRounding.AwayFromZero)
                : null;

            var accounts = BuildAccountBreakdown(def.AopCode, currentEval, priorEval);

            dtoLines.Add(new OfficialStatutoryLineDto(
                def.AopCode,
                def.Label,
                def.AccountGroupNote,
                def.Section,
                def.Kind,
                def.IndentLevel,
                gross,
                allow,
                net,
                prior,
                change,
                changePct,
                def.FormulaExpression,
                def.ExcelRow,
                accounts));
        }

        decimal? totalAssets = null;
        decimal? totalLiabEq = null;
        decimal? diff = null;
        var isBalanced = true;
        if (statementType == StatementType.BalanceSheet && schema.TotalAssetsAop is not null && schema.TotalLiabilitiesAndEquityAop is not null)
        {
            totalAssets = currentEval.NetValues.GetValueOrDefault(schema.TotalAssetsAop);
            totalLiabEq = currentEval.NetValues.GetValueOrDefault(schema.TotalLiabilitiesAndEquityAop);
            diff = Math.Round(totalAssets.Value - totalLiabEq.Value, 2, MidpointRounding.AwayFromZero);
            isBalanced = Math.Abs(diff.Value) <= 0.05m;
        }

        var (periodStart, periodEnd) = ResolvePeriodBounds(period);

        var header = new OfficialStatutoryHeaderDto(
            tenant.Id,
            tenant.Name,
            tenant.TaxIdJib,
            tenant.RegistrationNumberMb,
            tenant.ActivityCodeKd,
            tenant.Address,
            tenant.City,
            tenant.Municipality,
            tenant.BankAccountNumber,
            tenant.DirectorName,
            tenant.AccountantName,
            tenant.AccountantLicenseNumber,
            tenant.Jurisdiction,
            tenant.SizeCategory,
            tenant.Currency,
            period.Id,
            period.DisplayLabel,
            periodStart,
            periodEnd,
            effectiveComparePeriodId,
            comparePeriodLabel,
            schema.AuthorityName,
            schema.LegalBasis);

        var warnings = BuildPreSubmissionWarnings(
            schema,
            header,
            currentEval,
            totalAssets,
            totalLiabEq,
            diff,
            isBalanced,
            compareFromOpening,
            comparePeriodExplicitlyRequestedButEmpty);

        return new OfficialStatutoryStatementResult(
            schema.Code,
            schema.OfficialFormTitle,
            statementType,
            tenant.Jurisdiction,
            schema.HasGrossAllowanceColumns,
            header,
            dtoLines,
            totalAssets,
            totalLiabEq,
            diff,
            isBalanced,
            currentEval.OverdraftReclassified,
            currentEval.OverdraftReclassifiedAmount,
            currentEval.UnclosedResultApplied,
            currentEval.UnclosedNetResultAmount,
            compareFromOpening,
            currentEval.UnmappedAccounts.Count,
            currentEval.UnmappedAccounts,
            warnings,
            DateTimeOffset.UtcNow);
    }

    public async Task<OfficialStatutoryPackageResult> ComputeOfficialPackageAsync(
        Guid tenantId,
        Guid fiscalPeriodId,
        Guid? compareFiscalPeriodId = null,
        bool? reclassifyOverdraft = null,
        CancellationToken ct = default)
    {
        var bs = await ComputeOfficialStatementAsync(tenantId, fiscalPeriodId, StatementType.BalanceSheet, compareFiscalPeriodId, reclassifyOverdraft, ct);
        var bu = await ComputeOfficialStatementAsync(tenantId, fiscalPeriodId, StatementType.IncomeStatement, compareFiscalPeriodId, reclassifyOverdraft, ct);
        return new OfficialStatutoryPackageResult(bs, bu);
    }

    private sealed class SingleSetEval
    {
        public Dictionary<string, decimal> GrossValues { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, decimal> AllowanceValues { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, decimal> NetValues { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<(string Code, string Name, decimal Gross, decimal Allow, decimal Net)>> AccountsByAop { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<UnmappedAccountDto> UnmappedAccounts { get; } = [];
        public bool OverdraftReclassified { get; set; }
        public decimal OverdraftReclassifiedAmount { get; set; }
        public bool UnclosedResultApplied { get; set; }
        public decimal? UnclosedNetResultAmount { get; set; }
    }

    private static SingleSetEval EvaluateSingleSet(
        OfficialStatutorySchema schema,
        IReadOnlyCollection<TrialBalanceLine> tbLines,
        bool useOpening,
        bool reclassifyOverdraft,
        decimal? buNetCarryOver)
    {
        var eval = new SingleSetEval();
        var defByAop = schema.Lines.ToDictionary(l => l.AopCode, StringComparer.OrdinalIgnoreCase);
        var orderedAops = schema.Lines.Select(l => l.AopCode).ToList();

        // Inicijalizuj sve AOP pozicije na 0m kako prazne pozicije u formulama uvijek imaju vrijednost 0
        foreach (var def in schema.Lines)
        {
            eval.GrossValues[def.AopCode] = 0m;
            eval.AllowanceValues[def.AopCode] = 0m;
            eval.NetValues[def.AopCode] = 0m;
        }

        // Pripremi brzi indeks prefiksa samo za detaljne i vanbilansne linije
        var matchableDefs = schema.Lines
            .Where(l => l.AccountPatterns.Length > 0 && string.IsNullOrWhiteSpace(l.FormulaExpression))
            .ToList();

        foreach (var line in tbLines)
        {
            var code = line.AccountCode?.Trim() ?? string.Empty;
            if (code.Length == 0) continue;

            // Klasa 9 (interni obračun) nikad ne ulazi u zakonski BS/BU
            if (code[0] == '9') continue;

            // Za BU: samo klase 5, 6 i 72x; za BS: samo klase 0, 1, 2, 3, 4 i 88/89
            if (schema.StatementType == StatementType.BalanceSheet)
            {
                if (code[0] is '5' or '6' or '7') continue;
            }
            else
            {
                if (code[0] is '0' or '1' or '2' or '3' or '4' or '8') continue;
                if (code[0] == '7' && !code.StartsWith("72", StringComparison.Ordinal)) continue;
            }

            var debit = useOpening ? line.OpenDebit : line.CloseDebit;
            var credit = useOpening ? line.OpenCredit : line.CloseCredit;
            if (debit == 0m && credit == 0m) continue;

            var matched = MatchOfficialLine(code, matchableDefs);
            if (matched is null)
            {
                // Ignoriši klase 80-87 (ostale vanbilansne) ako su van 88/89
                if (code[0] != '8')
                    eval.UnmappedAccounts.Add(new UnmappedAccountDto(code, line.AccountName, debit, credit, Math.Round(debit - credit, 2, MidpointRounding.AwayFromZero)));
                continue;
            }

            // Provjera bankovnog prekoračenja (negativna gotovina) na Bilansu stanja
            var isCashAccount = schema.StatementType == StatementType.BalanceSheet
                && code.StartsWith(schema.CashAccountPrefix, StringComparison.Ordinal)
                && !IsContraAccountCode(code);

            if (isCashAccount && reclassifyOverdraft && credit > debit && schema.OverdraftLiabilityAop is not null)
            {
                var overdraftAmt = Math.Round(credit - debit, 2, MidpointRounding.AwayFromZero);
                AddContribution(eval, schema.OverdraftLiabilityAop, code, $"{line.AccountName} (reklasifikovan minus)", 0m, 0m, overdraftAmt);
                eval.OverdraftReclassified = true;
                eval.OverdraftReclassifiedAmount += overdraftAmt;
                continue;
            }

            var (gross, allow, net) = ComputeAccountAmounts(code, debit, credit, matched, schema.HasGrossAllowanceColumns);
            AddContribution(eval, matched.AopCode, code, line.AccountName, gross, allow, net);
        }

        // Neto prikaz parova (MRS/MSFI: npr. pozitivne vs negativne kursne razlike na FBiH i RS BU)
        foreach (var (gainAop, lossAop) in schema.NetPairs)
        {
            var g = eval.NetValues.GetValueOrDefault(gainAop);
            var l = eval.NetValues.GetValueOrDefault(lossAop);
            if (g == 0m || l == 0m) continue;

            if (g >= l)
            {
                eval.NetValues[gainAop] = Math.Round(g - l, 2, MidpointRounding.AwayFromZero);
                eval.NetValues[lossAop] = 0m;
            }
            else
            {
                eval.NetValues[gainAop] = 0m;
                eval.NetValues[lossAop] = Math.Round(l - g, 2, MidpointRounding.AwayFromZero);
            }
        }

        // Prva evaluacija formula (prije prenosa nezaključenog rezultata)
        EvaluateAllFormulas(schema, orderedAops, eval);

        // Prenos nezaključenog neto rezultata klasa 5/6/7 u Bilans stanja (Dobit/Gubitak tekućeg perioda)
        if (schema.StatementType == StatementType.BalanceSheet
            && !useOpening
            && buNetCarryOver.HasValue
            && buNetCarryOver.Value != 0m
            && schema.TotalAssetsAop is not null
            && schema.TotalLiabilitiesAndEquityAop is not null
            && schema.CurrentYearProfitAop is not null
            && schema.CurrentYearLossAop is not null)
        {
            var rawAssets = eval.NetValues.GetValueOrDefault(schema.TotalAssetsAop);
            var rawLiabEq = eval.NetValues.GetValueOrDefault(schema.TotalLiabilitiesAndEquityAop);
            var rawDiff = Math.Round(rawAssets - rawLiabEq, 2, MidpointRounding.AwayFromZero);

            var existingCurrentProfit = eval.NetValues.GetValueOrDefault(schema.CurrentYearProfitAop);
            var existingCurrentLoss = eval.NetValues.GetValueOrDefault(schema.CurrentYearLossAop);

            // Primijeni prenos ako je razlika jednaka rezultatu iz BU ili ako 341/351 još nisu zaključeni
            if (rawDiff != 0m && (Math.Abs(rawDiff - buNetCarryOver.Value) <= 0.05m || (existingCurrentProfit == 0m && existingCurrentLoss == 0m)))
            {
                if (buNetCarryOver.Value > 0m)
                {
                    AddContribution(eval, schema.CurrentYearProfitAop, "KLASA 5/6/7", "Obračunata neto dobit tekućeg perioda (nezaključene klase 5/6/7)", 0m, 0m, buNetCarryOver.Value);
                }
                else
                {
                    var absLoss = Math.Abs(buNetCarryOver.Value);
                    AddContribution(eval, schema.CurrentYearLossAop, "KLASA 5/6/7", "Obračunati neto gubitak tekućeg perioda (nezaključene klase 5/6/7)", 0m, 0m, absLoss);
                }

                eval.UnclosedResultApplied = true;
                eval.UnclosedNetResultAmount = buNetCarryOver.Value;

                // Ponovo izračunaj formule nakon prenosa rezultata
                EvaluateAllFormulas(schema, orderedAops, eval);
            }
        }

        return eval;
    }

    private static void EvaluateAllFormulas(
        OfficialStatutorySchema schema,
        IReadOnlyList<string> orderedAops,
        SingleSetEval eval)
    {
        // 5 prolaza garantuje konvergenciju dubokih hijerarhijskih formula (listovi -> podgrupe -> grupe -> ukupno)
        for (var pass = 0; pass < 5; pass++)
        {
            foreach (var def in schema.Lines)
            {
                if (string.IsNullOrWhiteSpace(def.FormulaExpression))
                    continue;

                eval.NetValues[def.AopCode] = FormulaEvaluator.Evaluate(def.FormulaExpression, eval.NetValues, orderedAops);
                if (schema.HasGrossAllowanceColumns && def.IsAllowanceSensitive)
                {
                    eval.GrossValues[def.AopCode] = FormulaEvaluator.Evaluate(def.FormulaExpression, eval.GrossValues, orderedAops);
                    eval.AllowanceValues[def.AopCode] = FormulaEvaluator.Evaluate(def.FormulaExpression, eval.AllowanceValues, orderedAops);
                }
            }
        }
    }

    private static OfficialStatutoryLineDef? MatchOfficialLine(string accountCode, IReadOnlyList<OfficialStatutoryLineDef> defs)
    {
        OfficialStatutoryLineDef? best = null;
        var bestScore = -1;

        foreach (var def in defs)
        {
            foreach (var rawPattern in def.AccountPatterns)
            {
                var pattern = rawPattern.Trim();
                if (pattern.Length == 0) continue;

                var isPrefix = pattern.EndsWith('*');
                var core = isPrefix ? pattern[..^1] : pattern;
                var matched = isPrefix
                    ? accountCode.StartsWith(core, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(accountCode, core, StringComparison.OrdinalIgnoreCase);

                if (!matched) continue;

                var score = (!isPrefix ? 1000 : 0) + core.Length;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = def;
                }
            }
        }

        return best;
    }

    private static (decimal Gross, decimal Allowance, decimal Net) ComputeAccountAmounts(
        string accountCode,
        decimal debit,
        decimal credit,
        OfficialStatutoryLineDef def,
        bool hasGrossAllowance)
    {
        var sign = def.SignMode;
        if (sign == OfficialSignMode.Auto)
        {
            sign = def.Section switch
            {
                "AKTIVA" => OfficialSignMode.DebitPositive,
                "PASIVA" => OfficialSignMode.CreditPositive,
                "PRIHODI" => OfficialSignMode.CreditPositive,
                "RASHODI" => OfficialSignMode.DebitPositive,
                _ => OfficialSignMode.CreditPositive
            };
        }

        if (hasGrossAllowance && def.IsAllowanceSensitive)
        {
            // Za RS i Brčko distrikt Aktiva razdvaja Bruto i Ispravku vrijednosti (konta ispravke *9 ili pasivni saldo na aktivi)
            if (IsContraAccountCode(accountCode))
            {
                var allowance = Math.Round(credit - debit, 2, MidpointRounding.AwayFromZero);
                return (0m, allowance, -allowance);
            }
            var gross = Math.Round(debit - credit, 2, MidpointRounding.AwayFromZero);
            return (gross, 0m, gross);
        }

        decimal net = sign switch
        {
            OfficialSignMode.DebitPositive => debit - credit,
            OfficialSignMode.CreditPositive => credit - debit,
            OfficialSignMode.SignedDebitMinusCredit => debit - credit,
            OfficialSignMode.SignedCreditMinusDebit => credit - debit,
            _ => debit - credit
        };
        net = Math.Round(net, 2, MidpointRounding.AwayFromZero);
        return (0m, 0m, net);
    }

    /// <summary>
    /// Prepoznaje korektivna (kontra-aktivna) konta ispravke vrijednosti u BiH kontnim okvirima (019, 029, 039, 049, 059, 069, 109, 119, 129, 139, 149, 159, 209, 219, 229, 238, 239, 249).
    /// </summary>
    private static bool IsContraAccountCode(string accountCode)
    {
        if (accountCode.Length < 3) return false;
        var p3 = accountCode[..3];
        return p3 is "019" or "029" or "039" or "049" or "059" or "069" or "079"
            or "109" or "119" or "129" or "139" or "149" or "159"
            or "209" or "219" or "229" or "238" or "239" or "249";
    }

    private static void AddContribution(
        SingleSetEval eval,
        string aopCode,
        string accountCode,
        string accountName,
        decimal gross,
        decimal allow,
        decimal net)
    {
        eval.GrossValues[aopCode] = Math.Round(eval.GrossValues.GetValueOrDefault(aopCode) + gross, 2, MidpointRounding.AwayFromZero);
        eval.AllowanceValues[aopCode] = Math.Round(eval.AllowanceValues.GetValueOrDefault(aopCode) + allow, 2, MidpointRounding.AwayFromZero);
        eval.NetValues[aopCode] = Math.Round(eval.NetValues.GetValueOrDefault(aopCode) + net, 2, MidpointRounding.AwayFromZero);

        if (!eval.AccountsByAop.TryGetValue(aopCode, out var list))
        {
            list = [];
            eval.AccountsByAop[aopCode] = list;
        }
        list.Add((accountCode, accountName, gross, allow, net));
    }

    private static IReadOnlyList<OfficialStatutoryAccountDto> BuildAccountBreakdown(
        string aopCode,
        SingleSetEval cur,
        SingleSetEval? prior)
    {
        cur.AccountsByAop.TryGetValue(aopCode, out var curList);
        List<(string Code, string Name, decimal Gross, decimal Allow, decimal Net)>? prevList = null;
        prior?.AccountsByAop.TryGetValue(aopCode, out prevList);

        if ((curList is null || curList.Count == 0) && (prevList is null || prevList.Count == 0))
            return [];

        var map = new Dictionary<string, (string Name, decimal Gross, decimal Allow, decimal Net, decimal Prior)>(StringComparer.OrdinalIgnoreCase);
        if (curList is not null)
        {
            foreach (var item in curList)
            {
                if (map.TryGetValue(item.Code, out var ex))
                    map[item.Code] = (ex.Name, ex.Gross + item.Gross, ex.Allow + item.Allow, ex.Net + item.Net, ex.Prior);
                else
                    map[item.Code] = (item.Name, item.Gross, item.Allow, item.Net, 0m);
            }
        }
        if (prevList is not null)
        {
            foreach (var item in prevList)
            {
                if (map.TryGetValue(item.Code, out var ex))
                    map[item.Code] = (ex.Name, ex.Gross, ex.Allow, ex.Net, ex.Prior + item.Net);
                else
                    map[item.Code] = (item.Name, 0m, 0m, 0m, item.Net);
            }
        }

        return map
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new OfficialStatutoryAccountDto(kv.Key, kv.Value.Name, kv.Value.Gross, kv.Value.Allow, kv.Value.Net, kv.Value.Prior))
            .ToList();
    }

    private static IReadOnlyList<StatementValidationWarningDto> BuildPreSubmissionWarnings(
        OfficialStatutorySchema schema,
        OfficialStatutoryHeaderDto header,
        SingleSetEval eval,
        decimal? totalAssets,
        decimal? totalLiabEq,
        decimal? diff,
        bool isBalanced,
        bool compareFromOpening,
        bool comparePeriodEmpty)
    {
        var warnings = new List<StatementValidationWarningDto>();

        // 1. Provjera JIB-a
        var cleanJib = header.TaxIdJib?.Trim() ?? string.Empty;
        var isDummyJib = cleanJib.Length != 13 || !cleanJib.All(char.IsDigit) || cleanJib == "1234567890123" || cleanJib.Distinct().Count() <= 2;
        if (isDummyJib)
        {
            warnings.Add(new StatementValidationWarningDto(
                "INVALID_JIB",
                "warning",
                "JIB firme nije ispravan za zvaničnu predaju",
                $"Trenutni JIB ('{cleanJib}') nije validan 13-cifreni identifikacioni broj. Prije predaje {schema.AuthorityName} unesite stvarni JIB firme u modulu Firme."));
        }

        // 2. Provjera zakonskih polja zaglavlja (MB, KD BiH, Općina, Direktor, Certificirani računovođa, Broj licence, Žiro račun)
        var missingFields = new List<string>();
        if (string.IsNullOrWhiteSpace(header.RegistrationNumberMb)) missingFields.Add("Matični broj (MB)");
        if (string.IsNullOrWhiteSpace(header.ActivityCodeKd)) missingFields.Add("Šifra djelatnosti (KD BiH)");
        if (string.IsNullOrWhiteSpace(header.Municipality) && string.IsNullOrWhiteSpace(header.City)) missingFields.Add("Općina / Sjedište");
        if (string.IsNullOrWhiteSpace(header.DirectorName)) missingFields.Add("Odgovorno lice (direktor)");
        if (string.IsNullOrWhiteSpace(header.AccountantName)) missingFields.Add("Certificirani računovođa");
        if (string.IsNullOrWhiteSpace(header.AccountantLicenseNumber)) missingFields.Add("Broj licence računovođe");
        if (string.IsNullOrWhiteSpace(header.BankAccountNumber)) missingFields.Add("Transakcijski račun");

        if (missingFields.Count > 0)
        {
            warnings.Add(new StatementValidationWarningDto(
                "MISSING_STATUTORY_HEADER_FIELDS",
                "warning",
                "Nepotpuni zakonski podaci u zaglavlju firme",
                $"Za potpuno popunjeno zaglavlje obrasca ({schema.AuthorityName}) dopunite u modulu Firme: {string.Join(", ", missingFields)}."));
        }

        // 3. Ravnoteža bilansa stanja
        if (schema.StatementType == StatementType.BalanceSheet && !isBalanced && diff.HasValue)
        {
            warnings.Add(new StatementValidationWarningDto(
                "BALANCE_MISMATCH",
                "error",
                "Bilans stanja nije u ravnoteži (Aktiva ≠ Pasiva)",
                $"Razlika između Aktive ({FormatBs(totalAssets ?? 0m)}) i Pasive ({FormatBs(totalLiabEq ?? 0m)}) iznosi {FormatBs(diff.Value)} {header.Currency}.",
                schema.TotalAssetsAop));
        }

        // 4. Negativna gotovina / prekoračenje po računu
        if (schema.StatementType == StatementType.BalanceSheet && schema.CashAop is not null)
        {
            var cashNet = eval.NetValues.GetValueOrDefault(schema.CashAop);
            if (eval.OverdraftReclassified)
            {
                warnings.Add(new StatementValidationWarningDto(
                    "OVERDRAFT_RECLASSIFIED",
                    "info",
                    "Prekoračenje po bankovnom računu automatski reklasifikovano",
                    $"Negativan saldo na računima gotovine ({FormatBs(eval.OverdraftReclassifiedAmount)} {header.Currency}) preklasifikovan je na kratkoročne finansijske obaveze (AOP {schema.OverdraftLiabilityAop}).",
                    schema.OverdraftLiabilityAop));
            }
            else if (cashNet < 0m)
            {
                warnings.Add(new StatementValidationWarningDto(
                    "NEGATIVE_CASH_OVERDRAFT",
                    "warning",
                    $"Negativan saldo gotovine na AOP {schema.CashAop}",
                    $"Pozicija gotovine iznosi {FormatBs(cashNet)} {header.Currency}. Uključite opciju 'Reklasifikuj minus po računu u kratkoročne obaveze' radi usklađivanja sa MRS 7 / MRS 1.",
                    schema.CashAop));
            }
        }

        // 5. Osnovni kapital = 0
        if (schema.StatementType == StatementType.BalanceSheet && schema.ShareCapitalAops.Length > 0)
        {
            var totalShareCap = schema.ShareCapitalAops.Sum(a => eval.NetValues.GetValueOrDefault(a));
            if (totalShareCap == 0m)
            {
                warnings.Add(new StatementValidationWarningDto(
                    "ZERO_SHARE_CAPITAL",
                    "warning",
                    "Osnovni kapital iznosi 0,00 BAM",
                    "Na računima osnovnog kapitala (grupa 30) nema proknjiženog salda. Provjerite početno stanje ili unos upisanog kapitala.",
                    schema.ShareCapitalAops[0]));
            }
        }

        // 6. Nemapirana konta
        if (eval.UnmappedAccounts.Count > 0)
        {
            var sample = string.Join(", ", eval.UnmappedAccounts.Take(5).Select(u => u.AccountCode));
            warnings.Add(new StatementValidationWarningDto(
                "UNMAPPED_ACCOUNTS",
                "error",
                $"Pronađeno {eval.UnmappedAccounts.Count} nemapiranih konta",
                $"Sljedeća konta nisu obuhvaćena zvaničnom šemom ({sample}{(eval.UnmappedAccounts.Count > 5 ? "..." : "")})."));
        }

        // 7. Uporedni period
        if (comparePeriodEmpty)
        {
            warnings.Add(new StatementValidationWarningDto(
                "COMPARE_PERIOD_NO_DATA",
                "warning",
                "Odabrani uporedni period nema aktivan bruto bilans",
                "Kolona prethodne godine je prazna jer za odabrani uporedni period nije uvezen bruto bilans."));
        }
        else if (compareFromOpening)
        {
            warnings.Add(new StatementValidationWarningDto(
                "COMPARE_FROM_OPENING_BALANCE",
                "info",
                "Kolona prethodne godine popunjena iz početnog stanja",
                "Pošto nije izabran zaseban uporedni period, kolona prethodne godine na Bilansu stanja automatski koristi početno stanje tekućeg bruto bilansa."));
        }

        return warnings;
    }

    private static (DateOnly Start, DateOnly End) ResolvePeriodBounds(FiscalPeriod period)
    {
        if (period.Month is >= 1 and <= 12)
        {
            var start = new DateOnly(period.Year, period.Month, 1);
            var end = new DateOnly(period.Year, period.Month, DateTime.DaysInMonth(period.Year, period.Month));
            return (start, end);
        }
        return (new DateOnly(period.Year, 1, 1), new DateOnly(period.Year, 12, 31));
    }

    private static string FormatBs(decimal value) => value.ToString("N2", BosnianNumberFormat);
}
