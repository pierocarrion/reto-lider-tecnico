namespace NotificationService.Domain;

public enum NotificationStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2
}

/// <summary>
/// Registro de auditoría + control de idempotencia de cada mensaje consumido.
/// MessageId es único: el mismo mensaje nunca genera dos notificaciones.
/// </summary>
public sealed class NotificationJob
{
    public const int MaxErrorLength = 1000;

    public Guid Id { get; private set; }
    public Guid MessageId { get; private set; }
    public string MessageType { get; private set; } = default!;
    public Guid EventId { get; private set; }
    public string EventName { get; private set; } = default!;
    public Guid CorrelationId { get; private set; }
    public string PayloadHash { get; private set; } = default!;
    public DateTimeOffset OccurredAt { get; private set; }
    public DateTimeOffset ReceivedAt { get; private set; }
    public NotificationStatus Status { get; private set; }
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }
    public DateTimeOffset? ProcessedAt { get; private set; }

    private NotificationJob() { } // EF Core

    public static NotificationJob Create(
        Guid messageId,
        string messageType,
        Guid eventId,
        string eventName,
        Guid correlationId,
        string payloadHash,
        DateTimeOffset occurredAt,
        DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        MessageId = messageId,
        MessageType = messageType,
        EventId = eventId,
        EventName = eventName,
        CorrelationId = correlationId,
        PayloadHash = payloadHash,
        OccurredAt = occurredAt.ToUniversalTime(),
        ReceivedAt = now,
        Status = NotificationStatus.Pending
    };

    public bool IsCompleted => Status == NotificationStatus.Sent;

    public void MarkSent(DateTimeOffset now)
    {
        Attempts++;
        Status = NotificationStatus.Sent;
        LastError = null;
        ProcessedAt = now;
    }

    public void RegisterFailedAttempt(string error)
    {
        Attempts++;
        LastError = Truncate(error);
    }

    /// <summary>Se agotaron los reintentos: el mensaje quedó en la cola de errores (DLQ).</summary>
    public void MarkFailed(string error, DateTimeOffset now)
    {
        Status = NotificationStatus.Failed;
        LastError = Truncate(error);
        ProcessedAt = now;
    }

    /// <summary>Un operador re-encoló el mensaje desde la DLQ: se permite un nuevo ciclo de reintentos.</summary>
    public void Reopen()
    {
        if (Status == NotificationStatus.Failed)
            Status = NotificationStatus.Pending;
    }

    private static string Truncate(string value)
        => value.Length <= MaxErrorLength ? value : value[..MaxErrorLength];
}
