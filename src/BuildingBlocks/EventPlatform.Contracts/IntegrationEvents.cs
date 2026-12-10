namespace EventPlatform.Contracts;

/// <summary>
/// Contrato común de los mensajes de integración que viajan por el broker.
/// Los campos obligatorios siguen el formato mínimo del reto:
/// messageId, eventId, name, occurredAt, correlationId, version.
/// </summary>
public interface IIntegrationEvent
{
    Guid MessageId { get; }
    Guid EventId { get; }
    string Name { get; }
    DateTimeOffset OccurredAt { get; }
    Guid CorrelationId { get; }
    int Version { get; }
}

/// <summary>
/// Se publica cuando un organizador/admin registra un evento con sus zonas.
/// Venue, StartsAt y ZoneCount son campos aditivos (compatibles con version 1)
/// que permiten armar el correo sin consultar de vuelta al EventService.
/// </summary>
public sealed record EventCreated(
    Guid MessageId,
    Guid EventId,
    string Name,
    DateTimeOffset OccurredAt,
    Guid CorrelationId,
    int Version,
    string Venue,
    DateTimeOffset StartsAt,
    int ZoneCount) : IIntegrationEvent;

/// <summary>
/// Se publica cuando un evento pasa de Draft a Published (visible para la venta).
/// </summary>
public sealed record EventPublished(
    Guid MessageId,
    Guid EventId,
    string Name,
    DateTimeOffset OccurredAt,
    Guid CorrelationId,
    int Version,
    string Venue,
    DateTimeOffset StartsAt) : IIntegrationEvent;
