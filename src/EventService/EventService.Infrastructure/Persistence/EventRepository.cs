using EventService.Application.Abstractions;
using EventService.Application.Events;
using EventService.Domain.Events;
using Microsoft.EntityFrameworkCore;

namespace EventService.Infrastructure.Persistence;

internal sealed class EventRepository(EventsDbContext db) : IEventRepository
{
    public void Add(Event @event) => db.Events.Add(@event);

    public Task<Event?> GetByIdAsync(Guid id, CancellationToken ct)
        => db.Events.Include(e => e.Zones).FirstOrDefaultAsync(e => e.Id == id, ct);

    public async Task<IReadOnlyList<EventSummaryDto>> ListSummariesAsync(int max, CancellationToken ct)
    {
        // Proyección directa (sin tracking ni carga de entidades completas)
        var rows = await db.Events
            .AsNoTracking()
            .OrderBy(e => e.StartsAt)
            .Take(max)
            .Select(e => new
            {
                e.Id,
                e.Name,
                e.StartsAt,
                e.Venue,
                e.Status,
                ZoneCount = e.Zones.Count(),
                TotalCapacity = e.Zones.Sum(z => (int?)z.Capacity) ?? 0,
                MinPrice = e.Zones.Min(z => (decimal?)z.Price)
            })
            .ToListAsync(ct);

        return rows
            .Select(r => new EventSummaryDto(
                r.Id, r.Name, r.StartsAt, r.Venue, r.Status.ToString(),
                r.ZoneCount, r.TotalCapacity, r.MinPrice ?? 0m))
            .ToList();
    }

    public async Task<EventDetailDto?> GetDetailAsync(Guid id, CancellationToken ct)
    {
        var e = await db.Events.AsNoTracking().Include(x => x.Zones).FirstOrDefaultAsync(x => x.Id == id, ct);
        return e is null
            ? null
            : new EventDetailDto(
                e.Id, e.Name, e.StartsAt, e.Venue, e.Status.ToString(), e.CreatedAt, e.PublishedAt,
                e.Zones.OrderBy(z => z.Price).Select(z => new ZoneDto(z.Id, z.Name, z.Price, z.Capacity)).ToList());
    }
}
