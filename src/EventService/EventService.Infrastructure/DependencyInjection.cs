using EventService.Application.Abstractions;
using EventService.Domain.Events;
using EventService.Infrastructure.Caching;
using EventService.Infrastructure.Messaging;
using EventService.Infrastructure.Persistence;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.Retry;

namespace EventService.Infrastructure;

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
        var dbConnection = configuration.GetConnectionString("EventsDb")
                           ?? throw new InvalidOperationException("Falta ConnectionStrings:EventsDb");
        var redisConnection = configuration.GetConnectionString("Redis")
                              ?? throw new InvalidOperationException("Falta ConnectionStrings:Redis");
        var rabbit = configuration.GetSection("RabbitMq").Get<RabbitMqOptions>() ?? new RabbitMqOptions();

        services.AddDbContext<EventsDbContext>(o => o.UseNpgsql(dbConnection));
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<EventsDbContext>());
        services.AddScoped<IEventRepository, EventRepository>();

        services.AddStackExchangeRedisCache(o =>
        {
            o.Configuration = redisConnection;
            o.InstanceName = "eventservice:";
        });
        services.AddSingleton<IEventListCache, RedisEventListCache>();

        services.AddScoped<IIntegrationEventPublisher, MassTransitIntegrationEventPublisher>();
        services.AddMassTransit(x =>
        {
            x.SetKebabCaseEndpointNameFormatter();

            x.AddEntityFrameworkOutbox<EventsDbContext>(o =>
            {
                o.UsePostgres();
                o.UseBusOutbox();
                o.QueryDelay = TimeSpan.FromSeconds(1);
                o.DuplicateDetectionWindow = TimeSpan.FromMinutes(30);
            });

            x.UsingRabbitMq((context, cfg) =>
            {
                cfg.Host(rabbit.Host, rabbit.VirtualHost, h =>
                {
                    h.Username(rabbit.Username);
                    h.Password(rabbit.Password);
                });
                cfg.ConfigureEndpoints(context);
            });
        });

        return services;
    }

    /// <summary>
    /// Crea el esquema (EnsureCreated, base de datos propia del servicio) con reintentos
    /// exponenciales mientras PostgreSQL termina de levantar, y carga datos semilla.
    /// Para entornos QA/Staging/Prod se usan migraciones EF (ver README).
    /// </summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, bool seed, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EventsDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DbInitializer");
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();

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

        if (seed && !await db.Events.AnyAsync(ct))
        {
            var now = clock.GetUtcNow();
            db.Events.Add(Event.Create(
                "Concierto de lanzamiento (demo)",
                now.AddDays(30),
                "Estadio Nacional, Lima",
                [new NewZone("General", 120m, 5000), new NewZone("VIP", 350m, 800), new NewZone("Palco", 900m, 60)],
                "seed",
                now));
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Datos semilla cargados");
        }
    }
}
