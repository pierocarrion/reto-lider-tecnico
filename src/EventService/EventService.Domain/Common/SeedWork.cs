namespace EventService.Domain.Common;

public abstract class Entity
{
    public Guid Id { get; protected set; }
}

public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}

/// <summary>
/// Raíz de agregado: única puerta de entrada para modificar el agregado
/// y acumulador de eventos de dominio que la capa de aplicación traduce
/// a eventos de integración.
/// </summary>
public abstract class AggregateRoot : Entity
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    public void ClearDomainEvents() => _domainEvents.Clear();
}

/// <summary>Violación de una regla de negocio (invariante del dominio).</summary>
public sealed class DomainException(string message) : Exception(message);
