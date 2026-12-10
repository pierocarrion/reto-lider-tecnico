using EventPlatform.Contracts;
using EventService.Application.Abstractions;
using EventService.Application.Common;
using MediatR;
using Microsoft.Extensions.Logging;

namespace EventService.Application.Events;

public sealed record PublishEventCommand(Guid EventId) : IRequest;

public sealed class PublishEventHandler(
    IEventRepository repository,
    IUnitOfWork unitOfWork,
    IIntegrationEventPublisher publisher,
    IEventListCache cache,
    ICorrelationContext correlation,
    TimeProvider clock,
    ILogger<PublishEventHandler> logger) : IRequestHandler<PublishEventCommand>
{
    public async Task Handle(PublishEventCommand request, CancellationToken ct)
    {
        var @event = await repository.GetByIdAsync(request.EventId, ct)
                     ?? throw new NotFoundException("Evento", request.EventId);

        var now = clock.GetUtcNow();
        @event.Publish(now);

        await publisher.PublishAsync(new EventPublished(
            MessageId: Guid.NewGuid(),
            EventId: @event.Id,
            Name: @event.Name,
            OccurredAt: now,
            CorrelationId: correlation.CorrelationId,
            Version: 1,
            Venue: @event.Venue,
            StartsAt: @event.StartsAt), ct);

        @event.ClearDomainEvents();
        await unitOfWork.SaveChangesAsync(ct);
        await cache.InvalidateAsync(ct);

        logger.LogInformation("Evento {EventId} publicado", @event.Id);
    }
}
