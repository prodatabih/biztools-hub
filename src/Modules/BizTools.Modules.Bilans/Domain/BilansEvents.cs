using BizTools.Core.Contracts.Events;

namespace BizTools.Modules.Bilans.Domain;

/// <summary>
/// Domenski događaji koje Modul 1 (Analiza bilansa) objavljuje na platformski Event Bus.
/// </summary>
public sealed record TrialBalanceImportedEvent(
    Guid? TenantId,
    Guid FiscalPeriodId,
    Guid ImportId,
    int LineCount,
    bool IsBalanced,
    DateTimeOffset OccurredAt) : IDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public string SourceModule => BilansPermissions.ModuleKey;
}

public sealed record LedgerImportedEvent(
    Guid? TenantId,
    Guid FiscalPeriodId,
    int EntryCount,
    int MatchedPartnersCount,
    DateTimeOffset OccurredAt) : IDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public string SourceModule => BilansPermissions.ModuleKey;
}

public sealed record FiscalPeriodLockedEvent(
    Guid? TenantId,
    Guid FiscalPeriodId,
    int Year,
    int Month,
    DateTimeOffset OccurredAt) : IDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public string SourceModule => BilansPermissions.ModuleKey;
}

public sealed record AnomalyDetectedEvent(
    Guid? TenantId,
    Guid FiscalPeriodId,
    int CriticalCount,
    int WarningCount,
    DateTimeOffset OccurredAt) : IDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    public string SourceModule => BilansPermissions.ModuleKey;
}
