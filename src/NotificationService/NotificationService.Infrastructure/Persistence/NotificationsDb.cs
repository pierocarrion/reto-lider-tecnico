using Microsoft.EntityFrameworkCore;
using Npgsql;
using NotificationService.Application;
using NotificationService.Domain;

namespace NotificationService.Infrastructure.Persistence;

/// <summary>Base de datos propia del NotificationService (database-per-service).</summary>
public sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : DbContext(options)
{
    public DbSet<NotificationJob> NotificationJobs => Set<NotificationJob>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var job = modelBuilder.Entity<NotificationJob>();
        job.ToTable("notification_jobs");
        job.HasKey(j => j.Id);
        job.Property(j => j.Id).HasColumnName("id").ValueGeneratedNever();
        job.Property(j => j.MessageId).HasColumnName("message_id");
        job.Property(j => j.MessageType).HasColumnName("message_type").HasMaxLength(100).IsRequired();
        job.Property(j => j.EventId).HasColumnName("event_id");
        job.Property(j => j.EventName).HasColumnName("event_name").HasMaxLength(200).IsRequired();
        job.Property(j => j.CorrelationId).HasColumnName("correlation_id");
        job.Property(j => j.PayloadHash).HasColumnName("payload_hash").HasMaxLength(64).IsRequired();
        job.Property(j => j.OccurredAt).HasColumnName("occurred_at");
        job.Property(j => j.ReceivedAt).HasColumnName("received_at");
        job.Property(j => j.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        job.Property(j => j.Attempts).HasColumnName("attempts");
        job.Property(j => j.LastError).HasColumnName("last_error").HasMaxLength(NotificationJob.MaxErrorLength);
        job.Property(j => j.ProcessedAt).HasColumnName("processed_at");
        job.Property<uint>("RowVersion").IsRowVersion();
        job.Ignore(j => j.IsCompleted);

        // Idempotencia garantizada por la base de datos
        job.HasIndex(j => j.MessageId).IsUnique().HasDatabaseName("ux_notification_jobs_message_id");
        job.HasIndex(j => j.EventId).HasDatabaseName("ix_notification_jobs_event_id");
        job.HasIndex(j => j.Status).HasDatabaseName("ix_notification_jobs_status");
    }
}

internal sealed class NotificationJobRepository(NotificationsDbContext db) : INotificationJobRepository
{
    private const string UniqueViolation = "23505";

    public Task<NotificationJob?> GetByMessageIdAsync(Guid messageId, CancellationToken ct)
        => db.NotificationJobs.FirstOrDefaultAsync(j => j.MessageId == messageId, ct);

    public void Add(NotificationJob job) => db.NotificationJobs.Add(job);

    public async Task<IReadOnlyList<NotificationJob>> ListRecentAsync(int max, CancellationToken ct)
        => await db.NotificationJobs.AsNoTracking().OrderByDescending(j => j.ReceivedAt).Take(max).ToListAsync(ct);

    public async Task SaveChangesAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: UniqueViolation } pg
                                           && pg.ConstraintName == "ux_notification_jobs_message_id")
        {
            var messageId = ex.Entries.Select(e => e.Entity).OfType<NotificationJob>().FirstOrDefault()?.MessageId ?? Guid.Empty;
            throw new DuplicateMessageException(messageId);
        }
    }
}
