using System.Globalization;
using BizTools.Core.Contracts.Integration;
using BizTools.Core.Contracts.Partners;
using BizTools.Modules.Bilans.Application.Abstractions;
using BizTools.Modules.Bilans.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Modules.Bilans.Application.Services;

/// <summary>
/// Izlaže standardizovane otvorene račune i uplate iz uvezenih analitičkih kartica konta (kupci/dobavljači)
/// kroz centralni ugovor IOpenItemsProvider — bez ikakve zavisnosti na modul Kamate ili buduće konzumente.
/// </summary>
public sealed class BilansOpenItemsProvider(
    IBilansDbContext db,
    IBilansTenantScope tenantScope,
    IPartnerService partnerService) : IOpenItemsProvider
{
    public string ModuleKey => BilansPermissions.ModuleKey;
    public string ProviderDisplayName => "Analiza bilansa — kartice konta";

    public async Task<IReadOnlyList<OpenItemRecordDto>> GetOpenItemsAsync(OpenItemsQuery query, CancellationToken ct = default)
    {
        if (!await tenantScope.CanAccessTenantAsync(query.TenantId, ct))
            return [];

        var tenant = await tenantScope.GetTenantHeaderAsync(query.TenantId, ct);

        var recPrefixes = LedgerService.GetPartnerAccountPrefixes(tenant.Jurisdiction, isReceivables: true);
        var payPrefixes = LedgerService.GetPartnerAccountPrefixes(tenant.Jurisdiction, isReceivables: false);

        // Opciono razriješi partnera iz core.partners radi poklapanja po CorePartnerId, JIB-u, ERP šifri i nazivu
        Guid? resolvedPartnerId = query.PartnerId;
        string? resolvedJib = string.IsNullOrWhiteSpace(query.PartnerJib) ? null : query.PartnerJib.Trim();
        string? resolvedErpCode = null;
        string? resolvedName = null;

        if (resolvedPartnerId.HasValue)
        {
            try
            {
                var p = await partnerService.GetByIdAsync(query.TenantId, resolvedPartnerId.Value, ct);
                resolvedJib ??= p.TaxIdJib;
                resolvedErpCode = p.ExternalErpCode;
                resolvedName = p.Name;
            }
            catch
            {
                // Partner nije pronađen u core.partners — nastavi sa JIB filterom ako postoji
            }
        }
        else if (!string.IsNullOrWhiteSpace(resolvedJib))
        {
            var p = await partnerService.FindByJibAsync(query.TenantId, resolvedJib, ct);
            if (p is not null)
            {
                resolvedPartnerId = p.Id;
                resolvedErpCode = p.ExternalErpCode;
                resolvedName = p.Name;
            }
        }

        var entriesQuery = db.LedgerEntries.AsNoTracking()
            .Where(e => e.TenantId == query.TenantId);

        if (query.DateFrom.HasValue)
            entriesQuery = entriesQuery.Where(e => e.PostingDate >= query.DateFrom.Value);

        if (query.DateTo.HasValue)
            entriesQuery = entriesQuery.Where(e => e.PostingDate <= query.DateTo.Value);

        var allowedYear = await tenantScope.GetAllowedFiscalYearAsync(query.TenantId, ct);
        if (allowedYear.HasValue)
            entriesQuery = entriesQuery.Where(e => e.PostingDate.Year == allowedYear.Value);

        var rawEntries = await entriesQuery
            .OrderBy(e => e.PostingDate)
            .ThenBy(e => e.AccountCode)
            .ThenBy(e => e.DocumentNumber)
            .ThenBy(e => e.Id)
            .ToListAsync(ct);

        var results = new List<OpenItemRecordDto>();
        var occurrenceTracker = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in rawEntries)
        {
            var isReceivableAcc = recPrefixes.Any(p => entry.AccountCode.StartsWith(p, StringComparison.Ordinal));
            var isPayableAcc = payPrefixes.Any(p => entry.AccountCode.StartsWith(p, StringComparison.Ordinal));

            if (!isReceivableAcc && !isPayableAcc)
                continue;

            var direction = isReceivableAcc ? OpenItemDirection.Receivable : OpenItemDirection.Payable;
            if (query.Direction.HasValue && query.Direction.Value != direction)
                continue;

            if (resolvedPartnerId.HasValue || resolvedJib is not null)
            {
                var matches =
                    (resolvedPartnerId.HasValue && entry.CorePartnerId == resolvedPartnerId.Value) ||
                    (!string.IsNullOrWhiteSpace(resolvedJib) && string.Equals(entry.PartnerId?.Trim(), resolvedJib, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(resolvedErpCode) && string.Equals(entry.PartnerId?.Trim(), resolvedErpCode, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(resolvedName) && !string.IsNullOrWhiteSpace(entry.PartnerName) &&
                     string.Equals(entry.PartnerName.Trim(), resolvedName.Trim(), StringComparison.OrdinalIgnoreCase));

                if (!matches)
                    continue;
            }

            // Za kupce (Receivable): Debit = faktura/zaduženje, Credit = uplata/razduženje.
            // Za dobavljače (Payable): Credit = faktura/obaveza, Debit = isplata/razduženje.
            var invoiceAmount = direction == OpenItemDirection.Receivable ? entry.Debit : entry.Credit;
            var paymentAmount = direction == OpenItemDirection.Receivable ? entry.Credit : entry.Debit;

            var docNumber = string.IsNullOrWhiteSpace(entry.DocumentNumber)
                ? $"KNJ-{entry.PostingDate:yyyyMMdd}-{entry.AccountCode}"
                : entry.DocumentNumber.Trim();

            var partnerJib = resolvedJib ?? (LooksLikeJib(entry.PartnerId) ? entry.PartnerId : null);

            if (invoiceAmount > 0m)
            {
                var docId = BuildStableDocId(occurrenceTracker, entry.AccountCode, entry.PostingDate, docNumber, "INV", invoiceAmount);
                results.Add(new OpenItemRecordDto(
                    SourceModule: ModuleKey,
                    SourceDocumentId: docId,
                    ItemType: OpenItemType.Invoice,
                    Direction: direction,
                    DocumentNumber: docNumber,
                    DocumentDate: entry.DocumentDate ?? entry.PostingDate,
                    DueDate: entry.DueDate ?? entry.DocumentDate ?? entry.PostingDate,
                    Amount: Math.Round(invoiceAmount, 2, MidpointRounding.AwayFromZero),
                    Currency: tenant.Currency,
                    PartnerId: entry.CorePartnerId ?? resolvedPartnerId,
                    PartnerName: entry.PartnerName ?? resolvedName,
                    PartnerJib: partnerJib,
                    AccountCode: entry.AccountCode,
                    Description: entry.Description));
            }

            if (paymentAmount > 0m)
            {
                var docId = BuildStableDocId(occurrenceTracker, entry.AccountCode, entry.PostingDate, docNumber, "PAY", paymentAmount);
                results.Add(new OpenItemRecordDto(
                    SourceModule: ModuleKey,
                    SourceDocumentId: docId,
                    ItemType: OpenItemType.Payment,
                    Direction: direction,
                    DocumentNumber: docNumber,
                    DocumentDate: entry.PostingDate,
                    DueDate: null,
                    Amount: Math.Round(paymentAmount, 2, MidpointRounding.AwayFromZero),
                    Currency: tenant.Currency,
                    PartnerId: entry.CorePartnerId ?? resolvedPartnerId,
                    PartnerName: entry.PartnerName ?? resolvedName,
                    PartnerJib: partnerJib,
                    AccountCode: entry.AccountCode,
                    Description: entry.Description));
            }
        }

        return results;
    }

    private static string BuildStableDocId(
        Dictionary<string, int> tracker,
        string accountCode,
        DateOnly postingDate,
        string docNumber,
        string kind,
        decimal amount)
    {
        var baseKey = $"{accountCode.Trim()}|{postingDate:yyyyMMdd}|{docNumber.Trim()}|{kind}|{amount.ToString("0.00", CultureInfo.InvariantCulture)}";
        var count = tracker.TryGetValue(baseKey, out var prev) ? prev + 1 : 1;
        tracker[baseKey] = count;
        return count == 1 ? baseKey : $"{baseKey}#{count}";
    }

    private static bool LooksLikeJib(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Trim().Length is >= 12 and <= 13 && value.Trim().All(char.IsDigit);
}
