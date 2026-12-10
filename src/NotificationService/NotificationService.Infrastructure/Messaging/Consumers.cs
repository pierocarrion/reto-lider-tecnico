using EventPlatform.Contracts;
using MassTransit;
using Microsoft.Extensions.Logging;
using NotificationService.Application;

namespace NotificationService.Infrastructure.Messaging;

public sealed class EventCreatedConsumer(NotificationProcessor processor, ILogger<EventCreatedConsumer> logger)
    : IConsumer<EventCreated>
{
    public async Task Consume(ConsumeContext<EventCreated> context)
    {
        using var _ = logger.BeginScope(new Dictionary<string, object>
        {
            ["CorrelationId"] = context.Message.CorrelationId,
            ["MessageId"] = context.Message.MessageId
        });
        await processor.ProcessAsync(context.Message, context.CancellationToken);
    }
}

public sealed class EventPublishedConsumer(NotificationProcessor processor, ILogger<EventPublishedConsumer> logger)
    : IConsumer<EventPublished>
{
    public async Task Consume(ConsumeContext<EventPublished> context)
    {
        using var _ = logger.BeginScope(new Dictionary<string, object>
        {
            ["CorrelationId"] = context.Message.CorrelationId,
            ["MessageId"] = context.Message.MessageId
        });
        await processor.ProcessAsync(context.Message, context.CancellationToken);
    }
}

/// <summary>
/// Cuando MassTransit agota los reintentos, mueve el mensaje a la cola *_error (DLQ)
/// y publica Fault&lt;T&gt;. Aquí se marca el NotificationJob como Failed para que quede trazado.
/// </summary>
public sealed class NotificationFaultConsumer(NotificationProcessor processor)
    : IConsumer<Fault<EventCreated>>, IConsumer<Fault<EventPublished>>
{
    public Task Consume(ConsumeContext<Fault<EventCreated>> context)
        => processor.MarkFailedAsync(context.Message.Message.MessageId, Describe(context.Message), context.CancellationToken);

    public Task Consume(ConsumeContext<Fault<EventPublished>> context)
        => processor.MarkFailedAsync(context.Message.Message.MessageId, Describe(context.Message), context.CancellationToken);

    private static string Describe(Fault fault)
    {
        var ex = fault.Exceptions.FirstOrDefault();
        return ex is null ? "Reintentos agotados" : $"Reintentos agotados - {ex.ExceptionType}: {ex.Message}";
    }
}

/// <summary>Política de reintentos con backoff para los consumidores de notificación.</summary>
public sealed class NotificationConsumerDefinition<TConsumer> : ConsumerDefinition<TConsumer>
    where TConsumer : class, IConsumer
{
    public NotificationConsumerDefinition()
    {
        ConcurrentMessageLimit = 8;
    }

    protected override void ConfigureConsumer(
        IReceiveEndpointConfigurator endpointConfigurator,
        IConsumerConfigurator<TConsumer> consumerConfigurator,
        IRegistrationContext context)
    {
        // 3 reintentos (1 s, 5 s, 15 s). Los mensajes con datos inválidos no se reintentan.
        endpointConfigurator.UseMessageRetry(r =>
        {
            r.Intervals(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15));
            r.Ignore<ArgumentException>();
            r.Ignore<FormatException>();
        });
    }
}
