using EventService.Application.Abstractions;
using EventService.Domain.Events;
using MassTransit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EventService.Infrastructure.Persistence;

/// <summary>
/// Base de datos propia del EventService (database-per-service).
/// Incluye las tablas del Transactional Outbox de MassTransit para que el
/// evento de negocio y el mensaje de integración se confirmen juntos.
/// </summary>
public sealed class EventsDbContext(DbContextOptions<EventsDbContext> options) : DbContext(options), IUnitOfWork
{
    public DbSet<Event> Events => Set<Event>();
    public DbSet<Zone> Zones => Set<Zone>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfiguration(new EventConfiguration());
        modelBuilder.ApplyConfiguration(new ZoneConfiguration());

        // Tablas del outbox/inbox de MassTransit
        modelBuilder.AddInboxStateEntity();
        modelBuilder.AddOutboxMessageEntity();
        modelBuilder.AddOutboxStateEntity();
    }
}

internal sealed class EventConfiguration : IEntityTypeConfiguration<Event>
{
    public void Configure(EntityTypeBuilder<Event> builder)
    {
        builder.ToTable("events");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(e => e.Name).HasColumnName("name").HasMaxLength(Event.MaxNameLength).IsRequired();
        builder.Property(e => e.StartsAt).HasColumnName("starts_at").IsRequired();
        builder.Property(e => e.Venue).HasColumnName("venue").HasMaxLength(Event.MaxVenueLength).IsRequired();
        builder.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(e => e.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(e => e.CreatedBy).HasColumnName("created_by").HasMaxLength(100).IsRequired();
        builder.Property(e => e.PublishedAt).HasColumnName("published_at");

        // Concurrencia optimista con la columna de sistema xmin de PostgreSQL
        // (evita que dos admins publiquen/modifiquen el mismo evento a la vez).
        builder.Property<uint>("RowVersion").IsRowVersion();

        builder.HasMany(e => e.Zones)
            .WithOne()
            .HasForeignKey(z => z.EventId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(e => e.Zones).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Ignore(e => e.DomainEvents);
        builder.Ignore(e => e.TotalCapacity);

        builder.HasIndex(e => new { e.Status, e.StartsAt }).HasDatabaseName("ix_events_status_starts_at");
    }
}

internal sealed class ZoneConfiguration : IEntityTypeConfiguration<Zone>
{
    public void Configure(EntityTypeBuilder<Zone> builder)
    {
        builder.ToTable("zones", t =>
        {
            t.HasCheckConstraint("ck_zones_price", "price >= 0");
            t.HasCheckConstraint("ck_zones_capacity", "capacity > 0");
        });
        builder.HasKey(z => z.Id);
        builder.Property(z => z.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(z => z.EventId).HasColumnName("event_id");
        builder.Property(z => z.Name).HasColumnName("name").HasMaxLength(Zone.MaxNameLength).IsRequired();
        builder.Property(z => z.Price).HasColumnName("price").HasPrecision(12, 2);
        builder.Property(z => z.Capacity).HasColumnName("capacity");

        builder.HasIndex(z => new { z.EventId, z.Name }).IsUnique().HasDatabaseName("ux_zones_event_name");
    }
}
