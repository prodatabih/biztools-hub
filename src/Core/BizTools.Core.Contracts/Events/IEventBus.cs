namespace BizTools.Core.Contracts.Events;

/// <summary>
/// Osnovni ugovor za sve domenske događaje koje moduli ili jezgra objavljuju kroz centralni Event Bus.
/// </summary>
public interface IDomainEvent
{
    Guid EventId { get; }
    DateTimeOffset OccurredAt { get; }
    Guid? TenantId { get; }
    string SourceModule { get; }
}

/// <summary>
/// Handler za određeni tip domenskog događaja. Moduli se pretplaćuju bez poznavanja pošiljaoca.
/// </summary>
public interface IDomainEventHandler<in TEvent> where TEvent : IDomainEvent
{
    Task HandleAsync(TEvent domainEvent, CancellationToken cancellationToken = default);
}

/// <summary>
/// Centralni in-process Event Bus sa podrškom za asinhronu obradu domenskih događaja.
/// </summary>
public interface IEventBus
{
    Task PublishAsync<TEvent>(TEvent domainEvent, CancellationToken cancellationToken = default)
        where TEvent : IDomainEvent;
}

/// <summary>
/// Događaj kada se naziv konta promijeni ili dopuni u Kontnom planu firme; moduli (npr. Bilans) ga koriste za propagaciju na otvorene bruto bilanse.
/// </summary>
public sealed record CompanyAccountNameUpdatedEvent(
    Guid TenantId,
    string AccountCode,
    string NewName,
    DateTimeOffset OccurredAt) : IDomainEvent
{
    public Guid EventId { get; } = Guid.NewGuid();
    Guid? IDomainEvent.TenantId => TenantId;
    public string SourceModule => "core";
}
