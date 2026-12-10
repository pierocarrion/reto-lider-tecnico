using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NotificationService.Application;
using NotificationService.Infrastructure.Email;
using NotificationService.Infrastructure.Messaging;
using NotificationService.Infrastructure.Persistence;
using Polly;
using Polly.Retry;

namespace NotificationService.Infrastructure;

public sealed class RabbitMqOptions
{
    public string Host { get; set; } = "localhost";
    public string VirtualHost { get; set; } = "/";
    public string Username { get; set; } = "guest";
    public string Password { get; set; } = "guest";
}

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var dbConnection = configuration.GetConnectionString("NotificationsDb")
                           ?? throw new InvalidOperationException("Falta ConnectionStrings:NotificationsDb");
        var rabbit = configuration.GetSection("RabbitMq").Get<RabbitMqOptions>() ?? new RabbitMqOptions();
        var smtp = configuration.GetSection("Smtp").Get<SmtpOptions>() ?? new SmtpOptions();

        services.AddDbContext<NotificationsDbContext>(o => o.UseNpgsql(dbConnection));
        services.AddScoped<INotificationJobRepository, NotificationJobRepository>();
        services.AddSingleton(smtp);
        services.AddSingleton<IEmailSender, SmtpEmailSender>();

        services.AddMassTransit(x =>
        {
            x.SetKebabCaseEndpointNameFormatter();

            // Una cola por consumidor: notification-event-created, notification-event-published.
            // Al agotar reintentos MassTransit mueve el mensaje a <cola>_error (DLQ).
            x.AddConsumer<EventCreatedConsumer, NotificationConsumerDefinition<EventCreatedConsumer>>()
                .Endpoint(e => e.Name = "notification-event-created");
            x.AddConsumer<EventPublishedConsumer, NotificationConsumerDefinition<EventPublishedConsumer>>()
                .Endpoint(e => e.Name = "notification-event-published");
            x.AddConsumer<NotificationFaultConsumer>()
                .Endpoint(e => e.Name = "notification-faults");

            x.UsingRabbitMq((context, cfg) =>
            {
                cfg.Host(rabbit.Host, rabbit.VirtualHost, h =>
                {
                    h.Username(rabbit.Username);
                    h.Password(rabbit.Password);
                });
                cfg.PrefetchCount = 16;
                cfg.ConfigureEndpoints(context);
            });
        });

        return services;
    }

    public static async Task InitializeDatabaseAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbInitializer");

        var pipeline = new ResiliencePipelineBuilder()
            .AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = 8,
                Delay = TimeSpan.FromSeconds(1),
                BackoffType = DelayBackoffType.Exponential,
                MaxDelay = TimeSpan.FromSeconds(10),
                OnRetry = args =>
                {
                    logger.LogWarning("Base de datos no disponible (intento {Attempt}); reintentando", args.AttemptNumber + 1);
                    return ValueTask.CompletedTask;
                }
            })
            .Build();

        await pipeline.ExecuteAsync(async token => await db.Database.EnsureCreatedAsync(token), ct);
    }
}
