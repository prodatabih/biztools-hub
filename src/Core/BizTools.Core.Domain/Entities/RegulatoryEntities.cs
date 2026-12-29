using BizTools.Core.Contracts.Common;

namespace BizTools.Core.Domain.Entities;

/// <summary>
/// Globalni regulatorni registar stopa (zakonske zatezne kamate FBiH/RS/BD, PDV, buduće stope doprinosa i poreza).
/// </summary>
public sealed class RegulatoryRate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Jurisdiction Jurisdiction { get; set; }
    public RegulatoryRateCategory Category { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public decimal? RatePct { get; set; }
    public decimal? FixedAmount { get; set; }
    public string LegalBasis { get; set; } = string.Empty;
    public bool IsSystem { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Globalni kalendar neradnih dana i praznika u BiH (koristi centralni DateInput i obračun rokova).
/// Jurisdiction == null označava praznik za cijelu BiH.
/// </summary>
public sealed class PublicHoliday
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateOnly Date { get; set; }
    public string Name { get; set; } = string.Empty;
    public Jurisdiction? Jurisdiction { get; set; }
    public bool IsSystem { get; set; } = true;
}
