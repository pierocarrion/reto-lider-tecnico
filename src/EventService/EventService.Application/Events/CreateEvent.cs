using EventPlatform.Contracts;
using EventService.Application.Abstractions;
using EventService.Domain.Events;
using FluentValidation;
using MediatR;
using Microsoft.Extensions.Logging;

namespace EventService.Application.Events;

public sealed record CreateEventCommand(
    string Name,
    DateTimeOffset StartsAt,
    string Venue,
    IReadOnlyList<ZoneInput> Zones) : IRequest<Guid>;

public sealed class CreateEventValidator : AbstractValidator<CreateEventCommand>
{
    public CreateEventValidator(TimeProvider clock)
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(Event.MaxNameLength);
        RuleFor(x => x.Venue).NotEmpty().MaximumLength(Event.MaxVenueLength);
        RuleFor(x => x.StartsAt)
            .Must(d => d > clock.GetUtcNow())
            .WithMessage("La fecha del evento debe ser futura.");
        RuleFor(x => x.Zones).NotEmpty().WithMessage("Debe registrar al menos una zona.");
        RuleForEach(x => x.Zones).ChildRules(zone =>
        {
            zone.RuleFor(z => z.Name).NotEmpty().MaximumLength(Zone.MaxNameLength);
            zone.RuleFor(z => z.Price).GreaterThanOrEqualTo(0);
            zone.RuleFor(z => z.Capacity).GreaterThan(0);
        });
    }
}

/// <summary>
/// Crea el evento + zonas y publica EventCreated en la MISMA transacción
/// (MassTransit Bus Outbox sobre EF Core): o se guarda todo o no se guarda nada,
/// y el mensaje se entrega al broker aunque RabbitMQ esté caído en ese momento.
/// </summary>
public sealed class CreateEventHandler(
    IEventRepository repository,
    IUnitOfWork unitOfWork,
    IIntegrationEventPublisher publisher,
    IEventListCache cache,
    ICurrentUser currentUser,
    ICorrelationContext correlation,
    TimeProvider clock,
    ILogger<CreateEventHandler> logger) : IRequestHandler<CreateEventCommand, Guid>
{
    public async Task<Guid> Handle(CreateEventCommand request, CancellationToken ct)
    {
        var now = clock.GetUtcNow();

        var @event = Event.Create(
            request.Name,
            request.StartsAt,
            request.Venue,
            request.Zones.Select(z => new NewZone(z.Name, z.Price, z.Capacity)).ToList(),
            currentUser.UserName,
            now);

        repository.Add(@event);

        await publisher.PublishAsync(new EventCreated(
            MessageId: Guid.NewGuid(),
            EventId: @event.Id,
            Name: @event.Name,
            OccurredAt: now,
            CorrelationId: correlation.CorrelationId,
            Version: 1,
            Venue: @event.Venue,
            StartsAt: @event.StartsAt,
            ZoneCount: @event.Zones.Count), ct);

        @event.ClearDomainEvents();
        await unitOfWork.SaveChangesAsync(ct);
        await cache.InvalidateAsync(ct);

        logger.LogInformation("Evento {EventId} creado con {ZoneCount} zonas", @event.Id, @event.Zones.Count);
        return @event.Id;
    }
}
