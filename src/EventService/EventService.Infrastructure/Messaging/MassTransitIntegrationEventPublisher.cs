using EventPlatform.Contracts;
using EventService.Application.Abstractions;
using MassTransit;

namespace EventService.Infrastructure.Messaging;

/// <summary>
/// Con el Bus Outbox activo, IPublishEndpoint NO envía al broker en este momento:
/// guarda el mensaje en la tabla OutboxMessage dentro del DbContext y se confirma
/// junto con el SaveChanges. Un servicio en segundo plano lo entrega luego a RabbitMQ.
/// </summary>
internal sealed class MassTransitIntegrationEventPublisher(IPublishEndpoint publishEndpoint) : IIntegrationEventPublisher
{
    public Task PublishAsync<T>(T integrationEvent, CancellationToken ct) where T : class, IIntegrationEvent
        => publishEndpoint.Publish(integrationEvent, context =>
        {
            context.MessageId = integrationEvent.MessageId;
            context.CorrelationId = integrationEvent.CorrelationId;
        }, ct);
}
