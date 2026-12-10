using System.Text.Json;
using EventService.Application.Abstractions;
using EventService.Application.Events;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace EventService.Infrastructure.Caching;

/// <summary>
/// Cache-aside del listado de eventos en Redis con TTL corto.
/// Degradación elegante: si Redis no responde se registra un warning
/// y la API sigue sirviendo desde PostgreSQL.
/// </summary>
internal sealed class RedisEventListCache(IDistributedCache cache, ILogger<RedisEventListCache> logger) : IEventListCache
{
    private const string Key = "events:list:v1";
    private static readonly DistributedCacheEntryOptions EntryOptions = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(60)
    };

    public async Task<IReadOnlyList<EventSummaryDto>?> GetAsync(CancellationToken ct)
    {
        try
        {
            var bytes = await cache.GetAsync(Key, ct);
            return bytes is null ? null : JsonSerializer.Deserialize<List<EventSummaryDto>>(bytes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Redis no disponible al leer {CacheKey}; se consulta la base de datos", Key);
            return null;
        }
    }

    public async Task SetAsync(IReadOnlyList<EventSummaryDto> events, CancellationToken ct)
    {
        try
        {
            await cache.SetAsync(Key, JsonSerializer.SerializeToUtf8Bytes(events), EntryOptions, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "No se pudo escribir {CacheKey} en Redis", Key);
        }
    }

    public async Task InvalidateAsync(CancellationToken ct)
    {
        try
        {
            await cache.RemoveAsync(Key, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // El TTL de 60 s acota la ventana de datos desactualizados si la invalidación falla.
            logger.LogWarning(ex, "No se pudo invalidar {CacheKey} en Redis", Key);
        }
    }
}
