using BizTools.Core.Contracts.Common;

namespace BizTools.Core.Domain.Entities;

/// <summary>
/// Globalni / sistemski registar zakonskih sintetičkih kontnih okvira BiH (FBiH, RS, Brčko distrikt) — bez TenantId.
/// Predstavlja Sloj 1 dvoslojnog modela kontnog plana.
/// </summary>
public sealed class ChartOfAccountsTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Jurisdiction Jurisdiction { get; set; }
    public string AccountCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int ClassDigit { get; set; }
    public string GroupCode { get; set; } = string.Empty;
    public AccountNaturalSide NaturalSide { get; set; }
    public AccountCategory Category { get; set; }
    public bool IsSystem { get; set; } = true;
}

/// <summary>
/// Analitički kontni plan firme (Sloj 2, sa TenantId + RLS).
/// Pri kreiranju firme automatski nasljeđuje zakonski okvir jurisdikcije, a nadopunjuje se ručno ili iz ERP uvoza.
/// </summary>
public sealed class CompanyAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;

    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int ClassDigit { get; set; }
    public string GroupCode { get; set; } = string.Empty;
    public string? ParentCode { get; set; }
    public AccountNaturalSide NaturalSide { get; set; }
    public AccountCategory Category { get; set; }
    public bool IsSynthetic { get; set; }
    public bool IsFromTemplate { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
