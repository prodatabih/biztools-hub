using BizTools.Core.Contracts.Mcp;

namespace BizTools.Core.Contracts.Partners;

public sealed record PartnerBankAccountDto(
    Guid Id,
    string BankName,
    string AccountNumber,
    string? Iban,
    string? Swift,
    string Currency,
    bool IsPrimary,
    bool IsActive);

public sealed record PartnerSummaryDto(
    Guid Id,
    Guid TenantId,
    string Code,
    string Name,
    string? TaxIdJib,
    string? VatNumber,
    bool IsCustomer,
    bool IsSupplier,
    bool IsBank,
    bool IsInstitution,
    string? City,
    string? Country,
    int? DefaultPaymentTermsDays,
    string? ExternalErpCode,
    bool IsActive);

public sealed record PartnerDetailDto(
    Guid Id,
    Guid TenantId,
    string Code,
    string Name,
    string? TaxIdJib,
    string? VatNumber,
    bool IsCustomer,
    bool IsSupplier,
    bool IsBank,
    bool IsInstitution,
    string? Address,
    string? City,
    string? Country,
    string? Email,
    string? Phone,
    int? DefaultPaymentTermsDays,
    string? ExternalErpCode,
    [property: NotForChat] string? InternalNotes,
    bool IsActive,
    DateTimeOffset CreatedAt,
    IReadOnlyList<PartnerBankAccountDto> BankAccounts);

public sealed record PartnerFilter(
    string? Search = null,
    bool? IsCustomer = null,
    bool? IsSupplier = null,
    bool? IsBank = null,
    bool? IsInstitution = null,
    bool IncludeInactive = false);

public sealed record SavePartnerRequest(
    string Code,
    string Name,
    string? TaxIdJib,
    string? VatNumber,
    bool IsCustomer,
    bool IsSupplier,
    bool IsBank,
    bool IsInstitution,
    string? Address,
    string? City,
    string? Country,
    string? Email,
    string? Phone,
    int? DefaultPaymentTermsDays,
    string? ExternalErpCode,
    string? InternalNotes,
    bool IsActive = true);

public sealed record SavePartnerBankAccountRequest(
    string BankName,
    string AccountNumber,
    string? Iban,
    string? Swift,
    string Currency = "BAM",
    bool IsPrimary = false);

public sealed record ResolvePartnerRequest(
    string? TaxIdJib,
    string? ExternalErpCode,
    string? Name,
    bool CreateIfMissing = false,
    bool IsCustomer = false,
    bool IsSupplier = false);

/// <summary>
/// Centralni servis za poslovne partnere firme (core.partners). Moduli ga koriste umjesto dupliranja šifarnika.
/// </summary>
public interface IPartnerService
{
    Task<IReadOnlyList<PartnerSummaryDto>> ListAsync(Guid tenantId, PartnerFilter? filter = null, CancellationToken ct = default);
    Task<PartnerDetailDto> GetByIdAsync(Guid tenantId, Guid partnerId, CancellationToken ct = default);
    Task<PartnerSummaryDto?> FindByJibAsync(Guid tenantId, string taxIdJib, CancellationToken ct = default);
    Task<PartnerDetailDto> CreateAsync(Guid tenantId, SavePartnerRequest request, CancellationToken ct = default);
    Task<PartnerDetailDto> UpdateAsync(Guid tenantId, Guid partnerId, SavePartnerRequest request, CancellationToken ct = default);
    Task DeactivateAsync(Guid tenantId, Guid partnerId, CancellationToken ct = default);
    Task<PartnerBankAccountDto> AddBankAccountAsync(Guid tenantId, Guid partnerId, SavePartnerBankAccountRequest request, CancellationToken ct = default);
    Task RemoveBankAccountAsync(Guid tenantId, Guid partnerId, Guid bankAccountId, CancellationToken ct = default);
}

public sealed record ResolvePartnerBatchItem(
    string Key,
    string? TaxIdJib,
    string? ExternalErpCode,
    string? Name,
    bool CreateIfMissing = false,
    bool IsCustomer = false,
    bool IsSupplier = false);

/// <summary>
/// Uparivanje partnera pri uvozu podataka iz ERP-a (JIB -> ExternalErpCode -> Naziv).
/// </summary>
public interface IPartnerResolver
{
    Task<PartnerSummaryDto?> ResolveAsync(Guid tenantId, ResolvePartnerRequest request, CancellationToken ct = default);

    /// <summary>
    /// Masovno uparivanje i kreiranje partnera u 2 SQL upita (bez N+1 petlji — za milionske uvoze glavne knjige).
    /// </summary>
    Task<IReadOnlyDictionary<string, PartnerSummaryDto>> ResolveBatchAsync(
        Guid tenantId,
        IReadOnlyList<ResolvePartnerBatchItem> items,
        CancellationToken ct = default);
}
