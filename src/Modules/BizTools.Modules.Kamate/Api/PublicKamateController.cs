using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Mcp;
using BizTools.Modules.Kamate.Application.Dtos;
using BizTools.Modules.Kamate.Application.Engine;
using BizTools.Modules.Kamate.Application.Services;
using BizTools.Modules.Kamate.Infrastructure.Exports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BizTools.Modules.Kamate.Api;

/// <summary>
/// Javni stateless kalkulatori (bez prijave, bez pristupa tenant podacima, strogi IP rate-limit 60/min).
/// </summary>
[ApiController]
[Route("api/v1/public/kamate")]
[AllowAnonymous]
[EnableRateLimiting("public-calc")]
public sealed class PublicKamateController(
    InterestCaseService interestService,
    InterestStatementExporter interestExporter,
    LoanPlanService loanService,
    IRegulatoryRateService regulatoryRates) : ControllerBase
{
    [HttpPost("interest/calculate")]
    [NoMcp("Javni kalkulator zatezne kamate bez prijave — autentifikovani AI klijenti koriste MCP alat modula.")]
    public async Task<ActionResult<InterestStatementResult>> CalculatePublicInterest(
        [FromBody] PublicInterestCalcRequest request,
        CancellationToken ct = default) =>
        Ok(await interestService.CalculatePublicAsync(request, ct));

    [HttpPost("interest/export/pdf")]
    [NoMcp("Javni binarni PDF izvoz kamatnog lista za štampu bez prijave.")]
    public async Task<IActionResult> ExportPublicInterestPdf(
        [FromBody] PublicInterestCalcRequest request,
        CancellationToken ct = default)
    {
        var result = await interestService.CalculatePublicAsync(request, ct);
        var bytes = interestExporter.ExportToPdf(result);
        return File(bytes, "application/pdf", $"kamatni_list_{result.CalculationDate:yyyyMMdd}.pdf");
    }

    [HttpPost("loans/simulate")]
    [NoMcp("Javni kalkulator kredita i EKS-a bez prijave — autentifikovani AI klijenti koriste alat kredit_simulacija.")]
    public ActionResult<LoanCalculationResult> SimulatePublicLoan([FromBody] SaveLoanPlanRequest request) =>
        Ok(loanService.Simulate(request));

    [HttpPost("loans/reverse-solve")]
    [NoMcp("Javni obrnuti izračun NKS bez prijave — autentifikovani AI klijenti koriste alat kredit_obrnuti_izracun.")]
    public ActionResult<ReverseSolveResult> ReverseSolvePublicLoan([FromBody] LoanReverseSolveRequest request) =>
        Ok(loanService.ReverseSolve(request));

    [HttpGet("rates")]
    [NoMcp("Javni pregled aktuelnih zakonskih stopa zatezne kamate BiH za javni kalkulator.")]
    public async Task<ActionResult<IReadOnlyList<RegulatoryRateDto>>> ListPublicStatutoryRates(
        [FromQuery] Jurisdiction? jurisdiction = null,
        CancellationToken ct = default) =>
        Ok(await regulatoryRates.ListRatesAsync(jurisdiction, RegulatoryRateCategory.StatutoryInterest, ct));
}
