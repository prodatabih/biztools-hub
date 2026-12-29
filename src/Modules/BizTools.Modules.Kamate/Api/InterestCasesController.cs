using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Contracts.Modules;
using BizTools.Core.Contracts.Security;
using BizTools.Modules.Kamate.Application.Dtos;
using BizTools.Modules.Kamate.Application.Engine;
using BizTools.Modules.Kamate.Application.Services;
using BizTools.Modules.Kamate.Domain;
using BizTools.Modules.Kamate.Infrastructure.Exports;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BizTools.Modules.Kamate.Api;

[ApiController]
[Route("api/v1/tenants/{tenantId:guid}/kamate/cases")]
[RequiresModule(KamatePermissions.ModuleKey)]
public sealed class InterestCasesController(
    InterestCaseService service,
    InterestStatementExporter exporter) : ControllerBase
{
    [HttpGet]
    [HasAnyPermission(KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead)]
    public async Task<ActionResult<IReadOnlyList<InterestCaseSummaryDto>>> List(
        Guid tenantId,
        [FromQuery] string? search = null,
        CancellationToken ct = default) =>
        Ok(await service.ListCasesAsync(tenantId, search, ct));

    [HttpGet("{caseId:guid}")]
    [HasAnyPermission(KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead)]
    public async Task<ActionResult<InterestCaseDetailDto>> GetById(
        Guid tenantId,
        Guid caseId,
        CancellationToken ct = default) =>
        Ok(await service.GetCaseAsync(tenantId, caseId, ct));

    [HttpPost]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    public async Task<ActionResult<InterestCaseDetailDto>> Create(
        Guid tenantId,
        [FromBody] SaveInterestCaseRequest request,
        CancellationToken ct = default)
    {
        var created = await service.CreateCaseAsync(tenantId, request, ct);
        return CreatedAtAction(nameof(GetById), new { tenantId, caseId = created.Id }, created);
    }

    [HttpPut("{caseId:guid}")]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    public async Task<ActionResult<InterestCaseDetailDto>> Update(
        Guid tenantId,
        Guid caseId,
        [FromBody] SaveInterestCaseRequest request,
        CancellationToken ct = default) =>
        Ok(await service.UpdateCaseAsync(tenantId, caseId, request, ct));

    [HttpDelete("{caseId:guid}")]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    public async Task<IActionResult> Delete(Guid tenantId, Guid caseId, CancellationToken ct = default)
    {
        await service.DeleteCaseAsync(tenantId, caseId, ct);
        return NoContent();
    }

    [HttpPost("{caseId:guid}/invoices")]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    public async Task<ActionResult<InterestInvoiceDto>> AddInvoice(
        Guid tenantId,
        Guid caseId,
        [FromBody] SaveInterestInvoiceRequest request,
        CancellationToken ct = default) =>
        Ok(await service.AddInvoiceAsync(tenantId, caseId, request, ct));

    [HttpDelete("{caseId:guid}/invoices/{invoiceId:guid}")]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    public async Task<IActionResult> DeleteInvoice(
        Guid tenantId,
        Guid caseId,
        Guid invoiceId,
        CancellationToken ct = default)
    {
        await service.DeleteInvoiceAsync(tenantId, caseId, invoiceId, ct);
        return NoContent();
    }

    [HttpPost("{caseId:guid}/payments")]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    public async Task<ActionResult<InterestPaymentDto>> AddPayment(
        Guid tenantId,
        Guid caseId,
        [FromBody] SaveInterestPaymentRequest request,
        CancellationToken ct = default) =>
        Ok(await service.AddPaymentAsync(tenantId, caseId, request, ct));

    [HttpDelete("{caseId:guid}/payments/{paymentId:guid}")]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    public async Task<IActionResult> DeletePayment(
        Guid tenantId,
        Guid caseId,
        Guid paymentId,
        CancellationToken ct = default)
    {
        await service.DeletePaymentAsync(tenantId, caseId, paymentId, ct);
        return NoContent();
    }

    [HttpPost("{caseId:guid}/expenses")]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    public async Task<ActionResult<InterestExpenseDto>> AddExpense(
        Guid tenantId,
        Guid caseId,
        [FromBody] SaveInterestExpenseRequest request,
        CancellationToken ct = default) =>
        Ok(await service.AddExpenseAsync(tenantId, caseId, request, ct));

    [HttpDelete("{caseId:guid}/expenses/{expenseId:guid}")]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    public async Task<IActionResult> DeleteExpense(
        Guid tenantId,
        Guid caseId,
        Guid expenseId,
        CancellationToken ct = default)
    {
        await service.DeleteExpenseAsync(tenantId, caseId, expenseId, ct);
        return NoContent();
    }

    [HttpGet("{caseId:guid}/calculate")]
    [HasAnyPermission(KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead)]
    public async Task<ActionResult<InterestStatementResult>> Calculate(
        Guid tenantId,
        Guid caseId,
        [FromQuery] DateOnly? calculationDate = null,
        CancellationToken ct = default) =>
        Ok(await service.CalculateCaseAsync(tenantId, caseId, calculationDate, ct));

    [HttpGet("open-items-providers")]
    [HasAnyPermission(KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead)]
    public async Task<ActionResult<IReadOnlyList<OpenItemsProviderDescriptorDto>>> ListOpenItemsProviders(
        Guid tenantId,
        CancellationToken ct = default) =>
        Ok(await service.ListAvailableOpenItemsProvidersAsync(tenantId, ct));

    [HttpGet("{caseId:guid}/open-items/preview")]
    [HasAnyPermission(KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead)]
    public async Task<ActionResult<IReadOnlyList<OpenItemPreviewRowDto>>> PreviewOpenItems(
        Guid tenantId,
        Guid caseId,
        [FromQuery] string sourceModule,
        [FromQuery] Guid? partnerId = null,
        [FromQuery] string? partnerJib = null,
        [FromQuery] DateOnly? dateFrom = null,
        [FromQuery] DateOnly? dateTo = null,
        CancellationToken ct = default) =>
        Ok(await service.PreviewOpenItemsFromProviderAsync(tenantId, caseId, sourceModule, partnerId, partnerJib, dateFrom, dateTo, ct));

    [HttpPost("{caseId:guid}/open-items/import")]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    public async Task<ActionResult<InterestBulkImportResultDto>> ImportOpenItems(
        Guid tenantId,
        Guid caseId,
        [FromBody] ImportFromProviderRequest request,
        CancellationToken ct = default) =>
        Ok(await service.ImportOpenItemsFromProviderAsync(tenantId, caseId, request, ct));

    [HttpPost("{caseId:guid}/import")]
    [HasAnyPermission(KamatePermissions.InterestAssignedWrite, KamatePermissions.InterestAllWrite)]
    [NoMcp("Binarni upload Excel/CSV fajla — za unos stavki kroz chat koriste se alati kamate_dodaj_racun i kamate_dodaj_uplatu.")]
    public async Task<ActionResult<InterestBulkImportResultDto>> ImportFile(
        Guid tenantId,
        Guid caseId,
        IFormFile file,
        CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { detail = "Odaberite XLSX ili CSV fajl za uvoz." });

        using var ms = new MemoryStream();
        await file.CopyToAsync(ms, ct);
        return Ok(await service.ImportFromFileAsync(tenantId, caseId, file.FileName, ms.ToArray(), ct));
    }

    [HttpGet("import-template")]
    [HasAnyPermission(KamatePermissions.InterestAssignedRead, KamatePermissions.InterestAllRead)]
    [NoMcp("Preuzimanje binarnog Excel šablona za masovni uvoz stavki u web aplikaciji.")]
    public IActionResult DownloadImportTemplate(Guid tenantId)
    {
        var bytes = exporter.ExportImportTemplateExcel();
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "kamatni_list_sablon.xlsx");
    }

    [HttpGet("{caseId:guid}/export/pdf")]
    [HasAnyPermission(KamatePermissions.InterestAssignedExport, KamatePermissions.InterestAllRead)]
    [NoMcp("Binarni PDF izvoz kamatnog lista; strukturisani obračun dostupan je kroz alat kamate_obracun.")]
    public async Task<IActionResult> ExportPdf(
        Guid tenantId,
        Guid caseId,
        [FromQuery] DateOnly? calculationDate = null,
        CancellationToken ct = default)
    {
        var result = await service.CalculateCaseAsync(tenantId, caseId, calculationDate, ct);
        var bytes = exporter.ExportToPdf(result);
        return File(bytes, "application/pdf", $"kamatni_list_{result.CaseNumber}.pdf");
    }

    [HttpGet("{caseId:guid}/export/xlsx")]
    [HasAnyPermission(KamatePermissions.InterestAssignedExport, KamatePermissions.InterestAllRead)]
    [NoMcp("Binarni Excel izvoz kamatnog lista; strukturisani obračun dostupan je kroz alat kamate_obracun.")]
    public async Task<IActionResult> ExportExcel(
        Guid tenantId,
        Guid caseId,
        [FromQuery] DateOnly? calculationDate = null,
        CancellationToken ct = default)
    {
        var result = await service.CalculateCaseAsync(tenantId, caseId, calculationDate, ct);
        var bytes = exporter.ExportToExcel(result);
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"kamatni_list_{result.CaseNumber}.xlsx");
    }
}
