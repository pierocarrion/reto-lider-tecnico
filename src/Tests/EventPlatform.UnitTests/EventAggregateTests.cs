using EventService.Domain.Common;
using EventService.Domain.Events;

namespace EventPlatform.UnitTests;

public class EventAggregateTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 15, 0, 0, TimeSpan.Zero);

    private static Event NewEvent(params NewZone[] zones) => Event.Create(
        "Festival de verano", Now.AddDays(20), "Arena Lima",
        zones.Length > 0 ? zones : [new NewZone("General", 100m, 1000)], "admin", Now);

    [Fact]
    public void Create_valid_event_starts_as_draft_with_zones_and_raises_domain_event()
    {
        var e = NewEvent(new NewZone("General", 100m, 1000), new NewZone("VIP", 300m, 200));

        Assert.Equal(EventStatus.Draft, e.Status);
        Assert.Equal(2, e.Zones.Count);
        Assert.Equal(1200, e.TotalCapacity);
        Assert.All(e.Zones, z => Assert.Equal(e.Id, z.EventId));
        Assert.IsType<EventCreatedDomainEvent>(Assert.Single(e.DomainEvents));
    }

    [Fact]
    public void Create_stores_date_in_utc()
    {
        var local = new DateTimeOffset(2027, 2, 1, 20, 0, 0, TimeSpan.FromHours(-5));
        var e = Event.Create("Concierto", local, "Lima", [new NewZone("General", 50m, 10)], "admin", Now);

        Assert.Equal(TimeSpan.Zero, e.StartsAt.Offset);
        Assert.Equal(local.UtcDateTime, e.StartsAt.UtcDateTime);
    }

    [Fact]
    public void Create_without_zones_is_rejected()
        => Assert.Throws<DomainException>(() =>
            Event.Create("Sin zonas", Now.AddDays(1), "Lima", [], "admin", Now));

    [Fact]
    public void Create_in_the_past_is_rejected()
        => Assert.Throws<DomainException>(() =>
            Event.Create("Pasado", Now.AddMinutes(-1), "Lima", [new NewZone("General", 10m, 10)], "admin", Now));

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(10, 0)]
    [InlineData(10, -5)]
    public void Zone_with_negative_price_or_non_positive_capacity_is_rejected(double price, int capacity)
        => Assert.Throws<DomainException>(() => NewEvent(new NewZone("General", (decimal)price, capacity)));

    [Fact]
    public void Duplicated_zone_names_are_rejected_case_insensitive()
        => Assert.Throws<DomainException>(() =>
            NewEvent(new NewZone("VIP", 100m, 10), new NewZone(" vip ", 200m, 10)));

    [Fact]
    public void Publish_moves_draft_to_published_once()
    {
        var e = NewEvent();
        e.ClearDomainEvents();

        e.Publish(Now.AddHours(1));

        Assert.Equal(EventStatus.Published, e.Status);
        Assert.NotNull(e.PublishedAt);
        Assert.IsType<EventPublishedDomainEvent>(Assert.Single(e.DomainEvents));
        Assert.Throws<DomainException>(() => e.Publish(Now.AddHours(2)));
    }
}
