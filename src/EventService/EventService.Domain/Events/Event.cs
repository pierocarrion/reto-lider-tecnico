using EventService.Domain.Common;

namespace EventService.Domain.Events;

public enum EventStatus
{
    Draft = 0,
    Published = 1,
    Cancelled = 2
}

/// <summary>Datos de entrada para crear una zona dentro del agregado.</summary>
public sealed record NewZone(string Name, decimal Price, int Capacity);

/// <summary>
/// Agregado Event. Contiene sus zonas y protege las invariantes:
/// nombre y lugar obligatorios, fecha futura, al menos una zona,
/// nombres de zona únicos, precio &gt;= 0 y capacidad &gt; 0.
/// </summary>
public sealed class Event : AggregateRoot
{
    public const int MaxNameLength = 200;
    public const int MaxVenueLength = 200;

    private readonly List<Zone> _zones = [];

    public string Name { get; private set; } = default!;
    public DateTimeOffset StartsAt { get; private set; }
    public string Venue { get; private set; } = default!;
    public EventStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string CreatedBy { get; private set; } = default!;
    public DateTimeOffset? PublishedAt { get; private set; }

    public IReadOnlyCollection<Zone> Zones => _zones.AsReadOnly();

    public int TotalCapacity => _zones.Sum(z => z.Capacity);

    private Event() { } // EF Core

    public static Event Create(
        string name,
        DateTimeOffset startsAt,
        string venue,
        IReadOnlyCollection<NewZone> zones,
        string createdBy,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainException("El nombre del evento es obligatorio.");
        if (name.Trim().Length > MaxNameLength)
            throw new DomainException($"El nombre no puede superar {MaxNameLength} caracteres.");
        if (string.IsNullOrWhiteSpace(venue))
            throw new DomainException("El lugar del evento es obligatorio.");
        if (startsAt <= now)
            throw new DomainException("La fecha del evento debe ser futura.");
        if (zones is null || zones.Count == 0)
            throw new DomainException("El evento debe tener al menos una zona.");

        var duplicated = zones
            .GroupBy(z => z.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicated is not null)
            throw new DomainException($"La zona '{duplicated.Key}' está repetida.");

        var @event = new Event
        {
            Id = Guid.NewGuid(),
            Name = name.Trim(),
            StartsAt = startsAt.ToUniversalTime(), // se persiste siempre en UTC (timestamptz)
            Venue = venue.Trim(),
            Status = EventStatus.Draft,
            CreatedAt = now,
            CreatedBy = createdBy
        };

        foreach (var zone in zones)
            @event._zones.Add(Zone.Create(@event.Id, zone.Name, zone.Price, zone.Capacity));

        @event.Raise(new EventCreatedDomainEvent(@event.Id, now));
        return @event;
    }

    public void Publish(DateTimeOffset now)
    {
        if (Status != EventStatus.Draft)
            throw new DomainException($"Solo se puede publicar un evento en estado Draft (estado actual: {Status}).");
        if (StartsAt <= now)
            throw new DomainException("No se puede publicar un evento cuya fecha ya pasó.");

        Status = EventStatus.Published;
        PublishedAt = now;
        Raise(new EventPublishedDomainEvent(Id, now));
    }
}

public sealed class Zone : Entity
{
    public const int MaxNameLength = 100;

    public Guid EventId { get; private set; }
    public string Name { get; private set; } = default!;
    public decimal Price { get; private set; }
    public int Capacity { get; private set; }

    private Zone() { } // EF Core

    internal static Zone Create(Guid eventId, string name, decimal price, int capacity)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainException("El nombre de la zona es obligatorio.");
        if (name.Trim().Length > MaxNameLength)
            throw new DomainException($"El nombre de la zona no puede superar {MaxNameLength} caracteres.");
        if (price < 0)
            throw new DomainException($"El precio de la zona '{name}' no puede ser negativo.");
        if (capacity <= 0)
            throw new DomainException($"La capacidad de la zona '{name}' debe ser mayor a 0.");

        return new Zone
        {
            Id = Guid.NewGuid(),
            EventId = eventId,
            Name = name.Trim(),
            Price = decimal.Round(price, 2),
            Capacity = capacity
        };
    }
}

public sealed record EventCreatedDomainEvent(Guid EventId, DateTimeOffset OccurredAt) : IDomainEvent;

public sealed record EventPublishedDomainEvent(Guid EventId, DateTimeOffset OccurredAt) : IDomainEvent;
