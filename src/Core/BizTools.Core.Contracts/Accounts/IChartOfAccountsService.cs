using BizTools.Core.Contracts.Common;

namespace BizTools.Core.Contracts.Accounts;

public sealed record CompanyAccountDto(
    Guid Id,
    Guid TenantId,
    string Code,
    string Name,
    int ClassDigit,
    string GroupCode,
    string? ParentCode,
    AccountNaturalSide NaturalSide,
    AccountCategory Category,
    bool IsSynthetic,
    bool IsFromTemplate,
    bool IsActive);

public sealed record ChartOfAccountsTemplateDto(
    Guid Id,
    Jurisdiction Jurisdiction,
    string AccountCode,
    string Name,
    int ClassDigit,
    string GroupCode,
    AccountNaturalSide NaturalSide,
    AccountCategory Category);

public sealed record SaveCompanyAccountRequest(
    string Code,
    string Name,
    AccountNaturalSide? NaturalSide = null,
    AccountCategory? Category = null,
    bool IsSynthetic = false,
    bool IsActive = true);

public sealed record RegisterImportedAccountItem(
    string Code,
    string Name,
    AccountNaturalSide? NaturalSide = null,
    AccountCategory? Category = null);

public sealed record AccountFilter(
    string? Search = null,
    int? ClassDigit = null,
    string? CodePrefix = null,
    bool? IsSynthetic = null,
    bool IncludeInactive = false);

/// <summary>
/// Centralni dvoslojni kontni plan firme (core.company_accounts):
/// Sloj 1 = zakonski sintetički kontni okvir jurisdikcije; Sloj 2 = analitička konta firme.
/// </summary>
public interface IChartOfAccountsService
{
    Task<IReadOnlyList<CompanyAccountDto>> ListAsync(Guid tenantId, AccountFilter? filter = null, CancellationToken ct = default);
    Task<CompanyAccountDto> CreateAsync(Guid tenantId, SaveCompanyAccountRequest request, CancellationToken ct = default);
    Task<CompanyAccountDto> UpdateAsync(Guid tenantId, Guid accountId, SaveCompanyAccountRequest request, CancellationToken ct = default);
    Task DeactivateAsync(Guid tenantId, Guid accountId, CancellationToken ct = default);

    /// <summary>
    /// Idempotentno registruje nova analitička konta otkrivena pri uvozu bruto bilansa ili analitičkih kartica.
    /// </summary>
    Task<int> EnsureAccountsExistAsync(
        Guid tenantId,
        IEnumerable<RegisterImportedAccountItem> accounts,
        CancellationToken ct = default);
}
