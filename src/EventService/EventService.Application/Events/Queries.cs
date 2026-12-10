using EventService.Application.Abstractions;
using EventService.Application.Common;
using MediatR;

namespace EventService.Application.Events;

public sealed record GetEventsQuery : IRequest<IReadOnlyList<EventSummaryDto>>;

/// <summary>Cache-aside: Redis primero, base de datos si no hay entrada (o si Redis falla).</summary>
public sealed class GetEventsHandler(IEventRepository repository, IEventListCache cache)
    : IRequestHandler<GetEventsQuery, IReadOnlyList<EventSummaryDto>>
{
    private const int MaxItems = 200;

    public async Task<IReadOnlyList<EventSummaryDto>> Handle(GetEventsQuery request, CancellationToken ct)
    {
        var cached = await cache.GetAsync(ct);
        if (cached is not null)
            return cached;

        var events = await repository.ListSummariesAsync(MaxItems, ct);
        await cache.SetAsync(events, ct);
        return events;
    }
}

public sealed record GetEventByIdQuery(Guid Id) : IRequest<EventDetailDto>;

public sealed class GetEventByIdHandler(IEventRepository repository)
    : IRequestHandler<GetEventByIdQuery, EventDetailDto>
{
    public async Task<EventDetailDto> Handle(GetEventByIdQuery request, CancellationToken ct)
        => await repository.GetDetailAsync(request.Id, ct)
           ?? throw new NotFoundException("Evento", request.Id);
}
