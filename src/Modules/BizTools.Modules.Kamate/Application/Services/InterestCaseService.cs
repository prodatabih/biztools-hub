using BizTools.Core.Contracts.Common;
using BizTools.Core.Contracts.Events;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Partners;
using BizTools.Core.Contracts.Platform;
using BizTools.Modules.Kamate.Application.Dtos;
using BizTools.Modules.Kamate.Application.Engine;
using BizTools.Modules.Kamate.Domain;
using BizTools.Modules.Kamate.Infrastructure.Ingestion;
using BizTools.Modules.Kamate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Modules.Kamate.Application.Services;

/// <summary>
/// Aplikacijski servis za Kamatni list (Workspace CRUD, obračun, Excel/CSV uvoz,
/// konzumacija IOpenItemsProvider uz graceful degradation i javni stateless kalkulator).
/// </summary>
public sealed class InterestCaseService(
    KamateDbContext db,
    ITenantScopeGuard tenantScope,
    IModuleEntitlementService moduleEntitlements,
    IPartnerService partnerService,
    IRegulatoryRateService regulatoryRates,
    IEnumerable<IOpenItemsProvider> openItemsProviders,
    InterestItemsFileParser fileParser,
    IEventBus eventBus,
    IAuditWriter audit)
{
    public const int PublicMaxItems = 50;

    private async Task EnsureModuleEnabledAsync(Guid tenantId, CancellationToken ct)
    {
        if (!await moduleEntitlements.IsModuleEnabledAsync(tenantId, KamatePermissions.ModuleKey, ct))
            throw DomainException.Forbidden("module.disabled", "Modul 'Kamatni list i Planer kredita' nije uključen za ovu firmu.");
    }

    // --- Javni stateless kalkulator (bez pristupa tenant podacima) ---

    public async Task<InterestStatementResult> CalculatePublicAsync(PublicInterestCalcRequest request, CancellationToken ct = default)
    {
        var invoices = request.Invoices ?? [];
        var payments = request.Payments ?? [];
        var expenses = request.Expenses ?? [];

        if (invoices.Count == 0)
            throw DomainException.Validation("kamate.no_invoices", "Unesite bar jedan račun za obračun kamate.");

        if (invoices.Count > PublicMaxItems || payments.Count > PublicMaxItems || expenses.Count > PublicMaxItems)
            throw DomainException.Validation("kamate.public_limit_exceeded", $"Brzi javni kalkulator podržava najviše {PublicMaxItems} stavki po vrsti. Prijavite se u radni prostor za masovni uvoz.");

        var schedule = await LoadStatutoryScheduleAsync(request.RateType, ct);

        var input = new InterestStatementInput(
            CaseId: null,
            CaseNumber: "KAMATNI-LIST",
            Title: string.IsNullOrWhiteSpace(request.CaseTitle) ? "Obračun zatezne kamate" : request.CaseTitle.Trim(),
            CreditorName: string.IsNullOrWhiteSpace(request.CreditorName) ? "Povjerilac" : request.CreditorName.Trim(),
            CreditorJib: "—",
            CreditorAddress: null,
            PartnerName: string.IsNullOrWhiteSpace(request.DebtorName) ? "Dužnik" : request.DebtorName.Trim(),
            PartnerJib: null,
            PartnerAddress: null,
            Currency: string.IsNullOrWhiteSpace(request.Currency) ? "BAM" : request.Currency.Trim().ToUpperInvariant(),
            CalculationDate: request.CalculationDate,
            RateType: request.RateType,
            CustomAnnualRatePct: request.CustomAnnualRatePct,
            Method: request.Method,
            DayCount: request.DayCount,
            AllocationOrder: request.AllocationOrder,
            CapInterestAtPrincipal: request.CapInterestAtPrincipal,
            RateSchedule: schedule,
            Invoices: invoices.Select(i => new InterestInvoiceInput(Guid.NewGuid(), i.InvoiceNumber, i.IssueDate, i.DueDate, i.Amount, null)).ToList(),
            Payments: payments.Select(p => new InterestPaymentInput(Guid.NewGuid(), p.ReferenceNumber, p.PaymentDate, p.Amount, null, null)).ToList(),
            Expenses: expenses.Select(e => new InterestExpenseInput(Guid.NewGuid(), e.ExpenseDate, e.Amount, e.Description)).ToList());

        return InterestStatementEngine.Calculate(input);
    }

    // --- Workspace CRUD ---

    public async Task<IReadOnlyList<InterestCaseSummaryDto>> ListCasesAsync(Guid tenantId, string? search = null, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanReadTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var query = db.InterestCases
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(c =>
                c.CaseNumber.ToLower().Contains(term) ||
                c.Title.ToLower().Contains(term) ||
                c.PartnerName.ToLower().Contains(term) ||
                (c.PartnerJib != null && c.PartnerJib.ToLower().Contains(term)));
        }

        return await query
            .OrderByDescending(c => c.UpdatedAt)
            .Select(c => new InterestCaseSummaryDto(
                c.Id,
                c.TenantId,
                c.CaseNumber,
                c.Title,
                c.PartnerId,
                c.PartnerName,
                c.PartnerJib,
                c.Currency,
                c.CalculationDate,
                c.RateType,
                c.CustomAnnualRatePct,
                c.Invoices.Count,
                c.Payments.Count,
                c.Invoices.Sum(i => (decimal?)i.Amount) ?? 0m,
                c.Payments.Sum(p => (decimal?)p.Amount) ?? 0m,
                c.UpdatedAt))
            .ToListAsync(ct);
    }

    public async Task<InterestCaseDetailDto> GetCaseAsync(Guid tenantId, Guid caseId, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanReadTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var entity = await db.InterestCases
            .AsNoTracking()
            .Include(c => c.Invoices)
            .Include(c => c.Payments)
            .Include(c => c.Expenses)
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == caseId, ct)
            ?? throw DomainException.NotFound("kamate.case_not_found", "Predmet kamatnog lista nije pronađen.");

        return MapDetail(entity);
    }

    public async Task<InterestCaseDetailDto> CreateCaseAsync(Guid tenantId, SaveInterestCaseRequest request, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var (partnerId, partnerName, partnerJib, partnerAddress) = await ResolvePartnerSnapshotAsync(tenantId, request, ct);
        ValidateCaseRequest(request, partnerName);

        var caseNumber = request.CaseNumber.Trim().ToUpperInvariant();
        if (await db.InterestCases.AnyAsync(c => c.TenantId == tenantId && c.CaseNumber == caseNumber, ct))
            throw DomainException.Conflict("kamate.case_number_exists", $"Broj predmeta '{caseNumber}' već postoji — izaberite drugi.");

        var entity = new InterestCase
        {
            TenantId = tenantId,
            CaseNumber = caseNumber,
            Title = request.Title.Trim(),
            PartnerId = partnerId,
            PartnerName = partnerName,
            PartnerJib = partnerJib,
            PartnerAddress = partnerAddress,
            Currency = string.IsNullOrWhiteSpace(request.Currency) ? "BAM" : request.Currency.Trim().ToUpperInvariant(),
            CalculationDate = request.CalculationDate ?? DateOnly.FromDateTime(DateTime.UtcNow),
            RateType = request.RateType,
            CustomAnnualRatePct = request.RateType == InterestRateType.ContractualFixed ? request.CustomAnnualRatePct : null,
            Method = request.Method,
            DayCount = request.DayCount,
            AllocationOrder = request.AllocationOrder,
            CapInterestAtPrincipal = request.CapInterestAtPrincipal,
            Notes = NormalizeOptional(request.Notes),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        db.InterestCases.Add(entity);
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            KamatePermissions.ModuleKey, "kamate.case_created", "InterestCase", entity.Id.ToString(),
            $"Kreiran kamatni list '{entity.CaseNumber} — {entity.Title}' ({entity.PartnerName}).",
            tenantId: tenantId, ct: ct);

        await eventBus.PublishAsync(new InterestCaseUpdatedEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, tenantId, entity.Id, entity.CaseNumber), ct);

        return MapDetail(entity);
    }

    public async Task<InterestCaseDetailDto> UpdateCaseAsync(Guid tenantId, Guid caseId, SaveInterestCaseRequest request, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var entity = await db.InterestCases
            .Include(c => c.Invoices)
            .Include(c => c.Payments)
            .Include(c => c.Expenses)
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == caseId, ct)
            ?? throw DomainException.NotFound("kamate.case_not_found", "Predmet kamatnog lista nije pronađen.");

        var (partnerId, partnerName, partnerJib, partnerAddress) = await ResolvePartnerSnapshotAsync(tenantId, request, ct);
        ValidateCaseRequest(request, partnerName);

        var caseNumber = request.CaseNumber.Trim().ToUpperInvariant();
        if (!string.Equals(entity.CaseNumber, caseNumber, StringComparison.OrdinalIgnoreCase) &&
            await db.InterestCases.AnyAsync(c => c.TenantId == tenantId && c.CaseNumber == caseNumber && c.Id != caseId, ct))
        {
            throw DomainException.Conflict("kamate.case_number_exists", $"Broj predmeta '{caseNumber}' već postoji — izaberite drugi.");
        }

        entity.CaseNumber = caseNumber;
        entity.Title = request.Title.Trim();
        entity.PartnerId = partnerId;
        entity.PartnerName = partnerName;
        entity.PartnerJib = partnerJib;
        entity.PartnerAddress = partnerAddress;
        entity.Currency = string.IsNullOrWhiteSpace(request.Currency) ? "BAM" : request.Currency.Trim().ToUpperInvariant();
        entity.CalculationDate = request.CalculationDate ?? entity.CalculationDate;
        entity.RateType = request.RateType;
        entity.CustomAnnualRatePct = request.RateType == InterestRateType.ContractualFixed ? request.CustomAnnualRatePct : null;
        entity.Method = request.Method;
        entity.DayCount = request.DayCount;
        entity.AllocationOrder = request.AllocationOrder;
        entity.CapInterestAtPrincipal = request.CapInterestAtPrincipal;
        entity.Notes = NormalizeOptional(request.Notes);
        entity.UpdatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            KamatePermissions.ModuleKey, "kamate.case_updated", "InterestCase", entity.Id.ToString(),
            $"Ažuriran kamatni list '{entity.CaseNumber} — {entity.Title}'.",
            tenantId: tenantId, ct: ct);

        await eventBus.PublishAsync(new InterestCaseUpdatedEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, tenantId, entity.Id, entity.CaseNumber), ct);

        return MapDetail(entity);
    }

    public async Task DeleteCaseAsync(Guid tenantId, Guid caseId, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var entity = await db.InterestCases
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == caseId, ct)
            ?? throw DomainException.NotFound("kamate.case_not_found", "Predmet kamatnog lista nije pronađen.");

        db.InterestCases.Remove(entity);
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            KamatePermissions.ModuleKey, "kamate.case_deleted", "InterestCase", caseId.ToString(),
            $"Obrisan kamatni list '{entity.CaseNumber} — {entity.Title}'.",
            tenantId: tenantId, ct: ct);
    }

    // --- Stavke predmeta (Računi, Uplate, Troškovi) ---

    public async Task<InterestInvoiceDto> AddInvoiceAsync(Guid tenantId, Guid caseId, SaveInterestInvoiceRequest request, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        if (string.IsNullOrWhiteSpace(request.InvoiceNumber))
            throw DomainException.Validation("kamate.invoice_number_required", "Broj računa je obavezan.");
        if (request.Amount <= 0m)
            throw DomainException.Validation("kamate.invalid_amount", "Iznos računa mora biti veći od 0.");

        var parent = await db.InterestCases.FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == caseId, ct)
            ?? throw DomainException.NotFound("kamate.case_not_found", "Predmet kamatnog lista nije pronađen.");

        var item = new InterestInvoice
        {
            TenantId = tenantId,
            InterestCaseId = caseId,
            InvoiceNumber = request.InvoiceNumber.Trim(),
            IssueDate = request.IssueDate,
            DueDate = request.DueDate,
            Amount = Math.Round(request.Amount, 2, MidpointRounding.AwayFromZero),
            Description = NormalizeOptional(request.Description)
        };

        db.InterestInvoices.Add(item);
        parent.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        return MapInvoice(item);
    }

    public async Task DeleteInvoiceAsync(Guid tenantId, Guid caseId, Guid invoiceId, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var item = await db.InterestInvoices
            .FirstOrDefaultAsync(i => i.TenantId == tenantId && i.InterestCaseId == caseId && i.Id == invoiceId, ct)
            ?? throw DomainException.NotFound("kamate.invoice_not_found", "Račun nije pronađen.");

        db.InterestInvoices.Remove(item);
        await db.SaveChangesAsync(ct);
    }

    public async Task<InterestPaymentDto> AddPaymentAsync(Guid tenantId, Guid caseId, SaveInterestPaymentRequest request, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        if (request.Amount <= 0m)
            throw DomainException.Validation("kamate.invalid_amount", "Iznos uplate mora biti veći od 0.");

        var parent = await db.InterestCases.FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == caseId, ct)
            ?? throw DomainException.NotFound("kamate.case_not_found", "Predmet kamatnog lista nije pronađen.");

        var item = new InterestPayment
        {
            TenantId = tenantId,
            InterestCaseId = caseId,
            ReferenceNumber = string.IsNullOrWhiteSpace(request.ReferenceNumber) ? "UPLATA" : request.ReferenceNumber.Trim(),
            PaymentDate = request.PaymentDate,
            Amount = Math.Round(request.Amount, 2, MidpointRounding.AwayFromZero),
            LinkedInvoiceId = request.LinkedInvoiceId,
            Description = NormalizeOptional(request.Description)
        };

        db.InterestPayments.Add(item);
        parent.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        return MapPayment(item);
    }

    public async Task DeletePaymentAsync(Guid tenantId, Guid caseId, Guid paymentId, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var item = await db.InterestPayments
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.InterestCaseId == caseId && p.Id == paymentId, ct)
            ?? throw DomainException.NotFound("kamate.payment_not_found", "Uplata nije pronađena.");

        db.InterestPayments.Remove(item);
        await db.SaveChangesAsync(ct);
    }

    public async Task<InterestExpenseDto> AddExpenseAsync(Guid tenantId, Guid caseId, SaveInterestExpenseRequest request, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        if (request.Amount <= 0m)
            throw DomainException.Validation("kamate.invalid_amount", "Iznos troška mora biti veći od 0.");
        if (string.IsNullOrWhiteSpace(request.Description))
            throw DomainException.Validation("kamate.expense_desc_required", "Opis troška je obavezan.");

        var parent = await db.InterestCases.FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == caseId, ct)
            ?? throw DomainException.NotFound("kamate.case_not_found", "Predmet kamatnog lista nije pronađen.");

        var item = new InterestExpense
        {
            TenantId = tenantId,
            InterestCaseId = caseId,
            ExpenseDate = request.ExpenseDate,
            Amount = Math.Round(request.Amount, 2, MidpointRounding.AwayFromZero),
            Description = request.Description.Trim()
        };

        db.InterestExpenses.Add(item);
        parent.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        return MapExpense(item);
    }

    public async Task DeleteExpenseAsync(Guid tenantId, Guid caseId, Guid expenseId, CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var item = await db.InterestExpenses
            .FirstOrDefaultAsync(e => e.TenantId == tenantId && e.InterestCaseId == caseId && e.Id == expenseId, ct)
            ?? throw DomainException.NotFound("kamate.expense_not_found", "Trošak nije pronađen.");

        db.InterestExpenses.Remove(item);
        await db.SaveChangesAsync(ct);
    }

    // --- Excel / CSV masovni uvoz ---

    public async Task<InterestBulkImportResultDto> ImportFromFileAsync(
        Guid tenantId,
        Guid caseId,
        string fileName,
        byte[] content,
        CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var parent = await db.InterestCases
            .Include(c => c.Invoices)
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == caseId, ct)
            ?? throw DomainException.NotFound("kamate.case_not_found", "Predmet kamatnog lista nije pronađen.");

        var parsed = fileParser.Parse(fileName, content);
        var invoicesByNum = parent.Invoices
            .GroupBy(i => i.InvoiceNumber, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

        int invAdded = 0, payAdded = 0, expAdded = 0;

        foreach (var row in parsed.Rows.Where(r => r.RowType == "RACUN"))
        {
            var inv = new InterestInvoice
            {
                TenantId = tenantId,
                InterestCaseId = caseId,
                InvoiceNumber = row.ReferenceNumber,
                IssueDate = row.Date,
                DueDate = row.DueDate,
                Amount = Math.Round(row.Amount, 2, MidpointRounding.AwayFromZero),
                Description = row.Description
            };
            db.InterestInvoices.Add(inv);
            invoicesByNum.TryAdd(inv.InvoiceNumber, inv.Id);
            invAdded++;
        }

        foreach (var row in parsed.Rows.Where(r => r.RowType == "UPLATA"))
        {
            Guid? linkedId = null;
            if (!string.IsNullOrWhiteSpace(row.LinkedInvoiceNumber) &&
                invoicesByNum.TryGetValue(row.LinkedInvoiceNumber, out var foundId))
            {
                linkedId = foundId;
            }

            db.InterestPayments.Add(new InterestPayment
            {
                TenantId = tenantId,
                InterestCaseId = caseId,
                ReferenceNumber = row.ReferenceNumber,
                PaymentDate = row.Date,
                Amount = Math.Round(row.Amount, 2, MidpointRounding.AwayFromZero),
                LinkedInvoiceId = linkedId,
                Description = row.Description
            });
            payAdded++;
        }

        foreach (var row in parsed.Rows.Where(r => r.RowType == "TROSAK"))
        {
            db.InterestExpenses.Add(new InterestExpense
            {
                TenantId = tenantId,
                InterestCaseId = caseId,
                ExpenseDate = row.Date,
                Amount = Math.Round(row.Amount, 2, MidpointRounding.AwayFromZero),
                Description = string.IsNullOrWhiteSpace(row.Description) ? row.ReferenceNumber : row.Description
            });
            expAdded++;
        }

        parent.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            KamatePermissions.ModuleKey, "kamate.file_imported", "InterestCase", caseId.ToString(),
            $"Uvezen fajl '{fileName}' ({invAdded} računa, {payAdded} uplata, {expAdded} troškova).",
            tenantId: tenantId, ct: ct);

        return new InterestBulkImportResultDto(invAdded, payAdded, expAdded, 0, parsed.Warnings);
    }

    // --- Konzumacija IOpenItemsProvider (Graceful Degradation kada lista bude prazna) ---

    public async Task<IReadOnlyList<OpenItemsProviderDescriptorDto>> ListAvailableOpenItemsProvidersAsync(
        Guid tenantId,
        CancellationToken ct = default)
    {
        await tenantScope.EnsureCanReadTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var enabled = await moduleEntitlements.GetEnabledModuleKeysAsync(tenantId, ct);
        return openItemsProviders
            .Where(p => enabled.Contains(p.ModuleKey))
            .Select(p => new OpenItemsProviderDescriptorDto(p.ModuleKey, p.ProviderDisplayName))
            .OrderBy(p => p.DisplayName)
            .ToList();
    }

    public async Task<IReadOnlyList<OpenItemPreviewRowDto>> PreviewOpenItemsFromProviderAsync(
        Guid tenantId,
        Guid caseId,
        string sourceModule,
        Guid? partnerId = null,
        string? partnerJib = null,
        DateOnly? dateFrom = null,
        DateOnly? dateTo = null,
        CancellationToken ct = default)
    {
        await tenantScope.EnsureCanReadTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var provider = await ResolveActiveProviderAsync(tenantId, sourceModule, ct);

        var existingCase = await db.InterestCases
            .AsNoTracking()
            .Include(c => c.Invoices)
            .Include(c => c.Payments)
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == caseId, ct)
            ?? throw DomainException.NotFound("kamate.case_not_found", "Predmet kamatnog lista nije pronađen.");

        var importedInvoiceKeys = existingCase.Invoices
            .Where(i => string.Equals(i.SourceModule, provider.ModuleKey, StringComparison.OrdinalIgnoreCase) && i.SourceDocumentId is not null)
            .Select(i => i.SourceDocumentId!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var importedPaymentKeys = existingCase.Payments
            .Where(p => string.Equals(p.SourceModule, provider.ModuleKey, StringComparison.OrdinalIgnoreCase) && p.SourceDocumentId is not null)
            .Select(p => p.SourceDocumentId!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var effectivePartnerId = partnerId ?? existingCase.PartnerId;
        var effectiveJib = partnerJib ?? existingCase.PartnerJib;

        var items = await provider.GetOpenItemsAsync(
            new OpenItemsQuery(tenantId, effectivePartnerId, effectiveJib, dateFrom, dateTo), ct);

        return items.Select(item =>
        {
            var already = item.ItemType == OpenItemType.Invoice
                ? importedInvoiceKeys.Contains(item.SourceDocumentId)
                : importedPaymentKeys.Contains(item.SourceDocumentId);

            return new OpenItemPreviewRowDto(
                item.SourceModule,
                item.SourceDocumentId,
                item.ItemType.ToString(),
                item.Direction.ToString(),
                item.DocumentNumber,
                item.DocumentDate,
                item.DueDate,
                item.Amount,
                item.Currency,
                item.PartnerName,
                item.PartnerJib,
                item.Description,
                already);
        }).ToList();
    }

    public async Task<InterestBulkImportResultDto> ImportOpenItemsFromProviderAsync(
        Guid tenantId,
        Guid caseId,
        ImportFromProviderRequest request,
        CancellationToken ct = default)
    {
        await tenantScope.EnsureCanWriteTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var provider = await ResolveActiveProviderAsync(tenantId, request.SourceModule, ct);

        var existingCase = await db.InterestCases
            .Include(c => c.Invoices)
            .Include(c => c.Payments)
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == caseId, ct)
            ?? throw DomainException.NotFound("kamate.case_not_found", "Predmet kamatnog lista nije pronađen.");

        var importedInvoiceKeys = existingCase.Invoices
            .Where(i => string.Equals(i.SourceModule, provider.ModuleKey, StringComparison.OrdinalIgnoreCase) && i.SourceDocumentId is not null)
            .Select(i => i.SourceDocumentId!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var importedPaymentKeys = existingCase.Payments
            .Where(p => string.Equals(p.SourceModule, provider.ModuleKey, StringComparison.OrdinalIgnoreCase) && p.SourceDocumentId is not null)
            .Select(p => p.SourceDocumentId!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var selectedSet = request.SelectedDocumentIds is { Count: > 0 }
            ? request.SelectedDocumentIds.ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;

        var items = await provider.GetOpenItemsAsync(
            new OpenItemsQuery(
                tenantId,
                request.PartnerId ?? existingCase.PartnerId,
                request.PartnerJib ?? existingCase.PartnerJib,
                request.DateFrom,
                request.DateTo), ct);

        int invAdded = 0, payAdded = 0, skipped = 0;

        foreach (var item in items)
        {
            if (selectedSet is not null && !selectedSet.Contains(item.SourceDocumentId))
                continue;

            if (item.Amount <= 0m) continue;

            if (item.ItemType == OpenItemType.Invoice)
            {
                if (!importedInvoiceKeys.Add(item.SourceDocumentId))
                {
                    skipped++;
                    continue;
                }

                db.InterestInvoices.Add(new InterestInvoice
                {
                    TenantId = tenantId,
                    InterestCaseId = caseId,
                    InvoiceNumber = item.DocumentNumber,
                    IssueDate = item.DocumentDate,
                    DueDate = item.DueDate ?? item.DocumentDate,
                    Amount = Math.Round(item.Amount, 2, MidpointRounding.AwayFromZero),
                    Description = item.Description,
                    SourceModule = provider.ModuleKey,
                    SourceDocumentId = item.SourceDocumentId
                });
                invAdded++;
            }
            else if (item.ItemType is OpenItemType.Payment or OpenItemType.CreditNote)
            {
                if (!importedPaymentKeys.Add(item.SourceDocumentId))
                {
                    skipped++;
                    continue;
                }

                db.InterestPayments.Add(new InterestPayment
                {
                    TenantId = tenantId,
                    InterestCaseId = caseId,
                    ReferenceNumber = item.DocumentNumber,
                    PaymentDate = item.DocumentDate,
                    Amount = Math.Round(item.Amount, 2, MidpointRounding.AwayFromZero),
                    Description = item.Description,
                    SourceModule = provider.ModuleKey,
                    SourceDocumentId = item.SourceDocumentId
                });
                payAdded++;
            }
        }

        if (invAdded > 0 || payAdded > 0)
        {
            existingCase.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);

            await audit.WriteAsync(
                KamatePermissions.ModuleKey, "kamate.open_items_imported", "InterestCase", caseId.ToString(),
                $"Povučene stavke iz modula '{provider.ModuleKey}': {invAdded} računa, {payAdded} uplata (preskočeno duplikata: {skipped}).",
                tenantId: tenantId, ct: ct);
        }

        return new InterestBulkImportResultDto(invAdded, payAdded, 0, skipped, []);
    }

    // --- Obračun kamatnog lista ---

    public async Task<InterestStatementResult> CalculateCaseAsync(
        Guid tenantId,
        Guid caseId,
        DateOnly? overrideCalculationDate = null,
        CancellationToken ct = default)
    {
        await tenantScope.EnsureCanReadTenantAsync(tenantId, ct);
        await EnsureModuleEnabledAsync(tenantId, ct);

        var header = await tenantScope.GetTenantHeaderAsync(tenantId, ct);

        var entity = await db.InterestCases
            .AsNoTracking()
            .Include(c => c.Invoices)
            .Include(c => c.Payments)
            .Include(c => c.Expenses)
            .FirstOrDefaultAsync(c => c.TenantId == tenantId && c.Id == caseId, ct)
            ?? throw DomainException.NotFound("kamate.case_not_found", "Predmet kamatnog lista nije pronađen.");

        var schedule = await LoadStatutoryScheduleAsync(entity.RateType, ct);

        var input = new InterestStatementInput(
            CaseId: entity.Id,
            CaseNumber: entity.CaseNumber,
            Title: entity.Title,
            CreditorName: header.Name,
            CreditorJib: header.TaxIdJib,
            CreditorAddress: string.Join(", ", new[] { header.Address, header.City }.Where(s => !string.IsNullOrWhiteSpace(s))),
            PartnerName: entity.PartnerName,
            PartnerJib: entity.PartnerJib,
            PartnerAddress: entity.PartnerAddress,
            Currency: entity.Currency,
            CalculationDate: overrideCalculationDate ?? entity.CalculationDate,
            RateType: entity.RateType,
            CustomAnnualRatePct: entity.CustomAnnualRatePct,
            Method: entity.Method,
            DayCount: entity.DayCount,
            AllocationOrder: entity.AllocationOrder,
            CapInterestAtPrincipal: entity.CapInterestAtPrincipal,
            RateSchedule: schedule,
            Invoices: entity.Invoices.Select(i => new InterestInvoiceInput(i.Id, i.InvoiceNumber, i.IssueDate, i.DueDate, i.Amount, i.Description)).ToList(),
            Payments: entity.Payments.Select(p => new InterestPaymentInput(p.Id, p.ReferenceNumber, p.PaymentDate, p.Amount, p.LinkedInvoiceId, p.Description)).ToList(),
            Expenses: entity.Expenses.Select(e => new InterestExpenseInput(e.Id, e.ExpenseDate, e.Amount, e.Description)).ToList());

        var result = InterestStatementEngine.Calculate(input);

        await eventBus.PublishAsync(
            new InterestCaseCalculatedEvent(Guid.NewGuid(), DateTimeOffset.UtcNow, tenantId, entity.Id, entity.CaseNumber, result.GrandTotalDue), ct);

        return result;
    }

    // --- Helper metode ---

    private async Task<IReadOnlyList<InterestRatePeriodInput>> LoadStatutoryScheduleAsync(InterestRateType rateType, CancellationToken ct)
    {
        if (rateType == InterestRateType.ContractualFixed)
            return [];

        var jurisdiction = rateType switch
        {
            InterestRateType.StatutoryFBiH => Jurisdiction.FBiH,
            InterestRateType.StatutoryRS => Jurisdiction.RS,
            InterestRateType.StatutoryBrcko => Jurisdiction.BrckoDistrikt,
            _ => Jurisdiction.FBiH
        };

        var rates = await regulatoryRates.ListRatesAsync(jurisdiction, RegulatoryRateCategory.StatutoryInterest, ct);
        return rates
            .Where(r => r.RatePct.HasValue)
            .OrderBy(r => r.EffectiveFrom)
            .Select(r => new InterestRatePeriodInput(r.EffectiveFrom, r.EffectiveTo, r.RatePct!.Value, r.LegalBasis))
            .ToList();
    }

    private async Task<IOpenItemsProvider> ResolveActiveProviderAsync(Guid tenantId, string sourceModule, CancellationToken ct)
    {
        var key = sourceModule?.Trim().ToLowerInvariant() ?? string.Empty;
        var enabled = await moduleEntitlements.GetEnabledModuleKeysAsync(tenantId, ct);

        var provider = openItemsProviders.FirstOrDefault(p =>
            string.Equals(p.ModuleKey, key, StringComparison.OrdinalIgnoreCase) && enabled.Contains(p.ModuleKey));

        if (provider is null)
            throw DomainException.NotFound("kamate.provider_unavailable", $"Izvor otvorenih stavki '{sourceModule}' nije dostupan ili nije aktiviran za ovu firmu.");

        return provider;
    }

    private async Task<(Guid? PartnerId, string PartnerName, string? PartnerJib, string? PartnerAddress)> ResolvePartnerSnapshotAsync(
        Guid tenantId,
        SaveInterestCaseRequest request,
        CancellationToken ct)
    {
        if (request.PartnerId.HasValue)
        {
            var partner = await partnerService.GetByIdAsync(tenantId, request.PartnerId.Value, ct);
            var snapshotAddr = string.Join(", ", new[] { partner.Address, partner.City }.Where(s => !string.IsNullOrWhiteSpace(s)));
            return (
                partner.Id,
                string.IsNullOrWhiteSpace(request.PartnerName) ? partner.Name : request.PartnerName.Trim(),
                NormalizeOptional(request.PartnerJib) ?? partner.TaxIdJib,
                NormalizeOptional(request.PartnerAddress) ?? (string.IsNullOrWhiteSpace(snapshotAddr) ? null : snapshotAddr));
        }

        return (
            null,
            request.PartnerName?.Trim() ?? string.Empty,
            NormalizeOptional(request.PartnerJib),
            NormalizeOptional(request.PartnerAddress));
    }

    private static void ValidateCaseRequest(SaveInterestCaseRequest r, string resolvedPartnerName)
    {
        if (string.IsNullOrWhiteSpace(r.CaseNumber) || r.CaseNumber.Trim().Length > 64)
            throw DomainException.Validation("kamate.invalid_case_number", "Broj predmeta je obavezan (maksimalno 64 znaka).");

        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Trim().Length > 250)
            throw DomainException.Validation("kamate.invalid_title", "Naziv predmeta je obavezan.");

        if (string.IsNullOrWhiteSpace(resolvedPartnerName))
            throw DomainException.Validation("kamate.partner_required", "Odaberite poslovnog partnera ili unesite naziv dužnika.");

        if (r.RateType == InterestRateType.ContractualFixed &&
            (r.CustomAnnualRatePct is null || r.CustomAnnualRatePct < 0m || r.CustomAnnualRatePct > 200m))
        {
            throw DomainException.Validation("kamate.invalid_custom_rate", "Ugovorna fiksna kamatna stopa mora biti između 0 % i 200 %.");
        }
    }

    private static InterestCaseDetailDto MapDetail(InterestCase c) => new(
        c.Id, c.TenantId, c.CaseNumber, c.Title, c.PartnerId, c.PartnerName, c.PartnerJib, c.PartnerAddress,
        c.Currency, c.CalculationDate, c.RateType, c.CustomAnnualRatePct, c.Method, c.DayCount, c.AllocationOrder,
        c.CapInterestAtPrincipal, c.Notes, c.CreatedAt, c.UpdatedAt,
        c.Invoices.OrderBy(i => i.DueDate).ThenBy(i => i.InvoiceNumber).Select(MapInvoice).ToList(),
        c.Payments.OrderBy(p => p.PaymentDate).Select(MapPayment).ToList(),
        c.Expenses.OrderBy(e => e.ExpenseDate).Select(MapExpense).ToList());

    private static InterestInvoiceDto MapInvoice(InterestInvoice i) => new(
        i.Id, i.InvoiceNumber, i.IssueDate, i.DueDate, i.Amount, i.Description, i.SourceModule, i.SourceDocumentId);

    private static InterestPaymentDto MapPayment(InterestPayment p) => new(
        p.Id, p.ReferenceNumber, p.PaymentDate, p.Amount, p.LinkedInvoiceId, p.Description, p.SourceModule, p.SourceDocumentId);

    private static InterestExpenseDto MapExpense(InterestExpense e) => new(
        e.Id, e.ExpenseDate, e.Amount, e.Description);

    private static string? NormalizeOptional(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}
