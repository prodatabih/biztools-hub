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
