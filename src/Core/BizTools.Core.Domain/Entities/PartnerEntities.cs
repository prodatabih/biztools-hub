namespace BizTools.Core.Domain.Entities;

/// <summary>
/// Centralni šifarnik poslovnih partnera firme (zajednički za sve module, izolovan putem TenantId + RLS).
/// Jedinstven JIB po firmi sprječava duplikate kada isti partner ima više uloga (kupac, dobavljač, banka, institucija).
/// </summary>
public sealed class Partner
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Tenant Tenant { get; set; } = null!;

    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? TaxIdJib { get; set; }
    public string? VatNumber { get; set; }

    public bool IsCustomer { get; set; }
    public bool IsSupplier { get; set; }
    public bool IsBank { get; set; }
    public bool IsInstitution { get; set; }

    public string? Address { get; set; }
    public string? City { get; set; }
    public string? Country { get; set; } = "BiH";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public int? DefaultPaymentTermsDays { get; set; }
    public string? ExternalErpCode { get; set; }
    public string? InternalNotes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<PartnerBankAccount> BankAccounts { get; set; } = new List<PartnerBankAccount>();
}

/// <summary>
/// Bankovni / žiro račun poslovnog partnera (sa TenantId radi RLS izolacije).
/// </summary>
public sealed class PartnerBankAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid PartnerId { get; set; }
    public Partner Partner { get; set; } = null!;

    public string BankName { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
    public string? Iban { get; set; }
    public string? Swift { get; set; }
    public string Currency { get; set; } = "BAM";
    public bool IsPrimary { get; set; }
    public bool IsActive { get; set; } = true;
}
