using System.Security.Cryptography;
using System.Text.Json;
using EventPlatform.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NotificationService.Domain;

namespace NotificationService.Application;

public interface INotificationJobRepository
{
    Task<NotificationJob?> GetByMessageIdAsync(Guid messageId, CancellationToken ct);
    void Add(NotificationJob job);
    Task<IReadOnlyList<NotificationJob>> ListRecentAsync(int max, CancellationToken ct);
    /// <summary>Lanza <see cref="DuplicateMessageException"/> si otro consumidor ya registró el mismo MessageId.</summary>
    Task SaveChangesAsync(CancellationToken ct);
}

public sealed record EmailMessage(string Subject, string HtmlBody, string TextBody);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct);
}

public sealed class DuplicateMessageException(Guid messageId)
    : Exception($"El mensaje {messageId} ya fue registrado por otro consumidor.");

public enum ProcessingResult
{
    Sent,
    Duplicate
}

/// <summary>
/// Caso de uso: procesar un evento de integración de forma idempotente.
///  1. Si el MessageId ya fue enviado → se ignora (idempotencia).
///  2. Si es nuevo → se registra NotificationJob (Pending) con su hash de payload.
///     La restricción UNIQUE(message_id) resuelve carreras entre consumidores concurrentes.
///  3. Se envía el correo. Si falla, se registra el intento y se relanza la excepción
///     para que MassTransit aplique la política de reintentos y, al agotarla, la DLQ.
/// Garantía resultante: at-least-once en la entrega del broker + deduplicación por MessageId.
/// </summary>
public sealed class NotificationProcessor(
    INotificationJobRepository repository,
    IEmailSender emailSender,
    TimeProvider clock,
    ILogger<NotificationProcessor> logger)
{
    public async Task<ProcessingResult> ProcessAsync<T>(T message, CancellationToken ct) where T : class, IIntegrationEvent
    {
        var job = await repository.GetByMessageIdAsync(message.MessageId, ct);

        if (job is { IsCompleted: true })
        {
            logger.LogInformation("Mensaje {MessageId} ya procesado; se descarta el duplicado", message.MessageId);
            return ProcessingResult.Duplicate;
        }

        if (job is null)
        {
            job = NotificationJob.Create(
                message.MessageId,
                typeof(T).Name,
                message.EventId,
                message.Name,
                message.CorrelationId,
                ComputeHash(message),
                message.OccurredAt,
                clock.GetUtcNow());
            repository.Add(job);

            try
            {
                await repository.SaveChangesAsync(ct);
            }
            catch (DuplicateMessageException)
            {
                logger.LogInformation("Mensaje {MessageId} registrado en paralelo por otra instancia; se descarta", message.MessageId);
                return ProcessingResult.Duplicate;
            }
        }
        else
        {
            job.Reopen();
        }

        try
        {
            await emailSender.SendAsync(EmailTemplates.Build(message), ct);
            job.MarkSent(clock.GetUtcNow());
            await repository.SaveChangesAsync(ct);
            logger.LogInformation("Notificación enviada para {MessageType} {EventId}", typeof(T).Name, message.EventId);
            return ProcessingResult.Sent;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            job.RegisterFailedAttempt($"{ex.GetType().Name}: {ex.Message}");
            await repository.SaveChangesAsync(CancellationToken.None);
            logger.LogWarning(ex, "Falló el envío de la notificación {MessageId} (intento {Attempt})", message.MessageId, job.Attempts);
            throw; // MassTransit reintenta y luego mueve a la DLQ
        }
    }

    /// <summary>Se agotaron los reintentos: marca el job como Failed para auditoría y reproceso manual.</summary>
    public async Task MarkFailedAsync(Guid messageId, string error, CancellationToken ct)
    {
        var job = await repository.GetByMessageIdAsync(messageId, ct);
        if (job is null || job.IsCompleted)
            return;

        job.MarkFailed(error, clock.GetUtcNow());
        await repository.SaveChangesAsync(ct);
        logger.LogError("Notificación {MessageId} marcada como Failed tras agotar reintentos", messageId);
    }

    public static string ComputeHash<T>(T message)
        => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(message))).ToLowerInvariant();
}

public static class EmailTemplates
{
    public static EmailMessage Build(IIntegrationEvent message)
    {
        var (action, venue, startsAt) = message switch
        {
            EventCreated c => ("creado", c.Venue, c.StartsAt),
            EventPublished p => ("publicado", p.Venue, p.StartsAt),
            _ => ("actualizado", "-", message.OccurredAt)
        };

        var name = System.Net.WebUtility.HtmlEncode(message.Name);
        var safeVenue = System.Net.WebUtility.HtmlEncode(venue);
        var date = startsAt.ToString("yyyy-MM-dd HH:mm 'UTC'");

        return new EmailMessage(
            Subject: $"Evento {action}: {message.Name}",
            HtmlBody: $"""
                <h2>Evento {action}</h2>
                <ul>
                  <li><b>Nombre:</b> {name}</li>
                  <li><b>Lugar:</b> {safeVenue}</li>
                  <li><b>Fecha:</b> {date}</li>
                  <li><b>Id:</b> {message.EventId}</li>
                </ul>
                <p style="color:#888">correlationId: {message.CorrelationId}</p>
                """,
            TextBody: $"Evento {action}: {message.Name}\nLugar: {venue}\nFecha: {date}\nId: {message.EventId}\ncorrelationId: {message.CorrelationId}");
    }
}

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<NotificationProcessor>();
        return services;
    }
}
