using EventPlatform.Contracts;
using EventService.Application.Events;
using EventService.Domain.Events;

namespace EventService.Application.Abstractions;

/// <summary>Puerto de persistencia del agregado Event.</summary>
public interface IEventRepository
{
    void Add(Event @event);
    Task<Event?> GetByIdAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<EventSummaryDto>> ListSummariesAsync(int max, CancellationToken ct);
    Task<EventDetailDto?> GetDetailAsync(Guid id, CancellationToken ct);
}

/// <summary>
/// Confirma en UNA transacción los cambios del agregado y los mensajes
/// pendientes del outbox (patrón Transactional Outbox).
/// </summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken ct);
}

/// <summary>Puerto de publicación de eventos de integración (implementado con MassTransit).</summary>
public interface IIntegrationEventPublisher
{
    Task PublishAsync<T>(T integrationEvent, CancellationToken ct) where T : class, IIntegrationEvent;
}

/// <summary>Cache-aside del listado de eventos (Redis). Las fallas del caché no deben tumbar la API.</summary>
public interface IEventListCache
{
    Task<IReadOnlyList<EventSummaryDto>?> GetAsync(CancellationToken ct);
    Task SetAsync(IReadOnlyList<EventSummaryDto> events, CancellationToken ct);
    Task InvalidateAsync(CancellationToken ct);
}

public interface ICurrentUser
{
    string UserName { get; }
}

public interface ICorrelationContext
{
    Guid CorrelationId { get; }
}
