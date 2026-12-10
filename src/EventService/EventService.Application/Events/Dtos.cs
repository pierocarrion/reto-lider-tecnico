namespace EventService.Application.Events;

public sealed record ZoneInput(string Name, decimal Price, int Capacity);

public sealed record EventSummaryDto(
    Guid Id,
    string Name,
    DateTimeOffset StartsAt,
    string Venue,
    string Status,
    int ZoneCount,
    int TotalCapacity,
    decimal MinPrice);

public sealed record ZoneDto(Guid Id, string Name, decimal Price, int Capacity);

public sealed record EventDetailDto(
    Guid Id,
    string Name,
    DateTimeOffset StartsAt,
    string Venue,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PublishedAt,
    IReadOnlyList<ZoneDto> Zones);
