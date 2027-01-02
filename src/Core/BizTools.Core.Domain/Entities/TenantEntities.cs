using BizTools.Core.Contracts.Common;

namespace BizTools.Core.Domain.Entities;

/// <summary>
/// Jedinstveni registar pravnih lica / firmi (objedinjuje potrebe svih modula, zaštićen PostgreSQL RLS-om).
/// </summary>
public sealed class Tenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string TaxIdJib { get; set; } = string.Empty;
    public Jurisdiction Jurisdiction { get; set; } = Jurisdiction.FBiH;
    public EntitySizeCategory SizeCategory { get; set; } = EntitySizeCategory.Small;
    public bool IsVatPayer { get; set; } = true;
    public string Currency { get; set; } = "BAM";
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? RegistrationNumberMb { get; set; }
    public string? ActivityCodeKd { get; set; }
    public string? Municipality { get; set; }
    public string? DirectorName { get; set; }
    public string? AccountantName { get; set; }
    public string? AccountantLicenseNumber { get; set; }
    public string? BankAccountNumber { get; set; }
    public bool IsVip { get; set; }
    public bool IsActive { get; set; } = true;
    public string? InternalNotes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<UserTenantAccess> UserAccesses { get; set; } = new List<UserTenantAccess>();
    public ICollection<TenantModuleEntitlement> ModuleEntitlements { get; set; } = new List<TenantModuleEntitlement>();
    public ICollection<Partner> Partners { get; set; } = new List<Partner>();
    public ICollection<CompanyAccount> Accounts { get; set; } = new List<CompanyAccount>();
}

/// <summary>
/// Dodjela pristupa korisnika konkretnoj firmi (uz opciono ograničenje na fiskalnu godinu za revizora).
/// </summary>
public sealed class UserTenantAccess
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public AppUser User { get; set; } = null!;
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public TenantAccessLevel AccessLevel { get; set; } = TenantAccessLevel.Full;
    public int? AllowedFiscalYear { get; set; }
    public DateTimeOffset AssignedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Aktivacija pojedinog modula za konkretnu firmu (Module Entitlement).
/// </summary>
public sealed class TenantModuleEntitlement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;
    public string ModuleKey { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? UpdatedByUserId { get; set; }
}
