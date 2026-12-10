using EventService.Api.Security;
using EventService.Application.Events;
using MediatR;
using Microsoft.Extensions.Options;

namespace EventService.Api.Endpoints;

public sealed record TokenRequest(string Username, string Password);
public sealed record TokenResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAt, string Role);

public static class AuthEndpoints
{
    /// <summary>POST /auth/token — emisor de tokens de demostración (deshabilitable por configuración).</summary>
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/auth/token", (TokenRequest request, IOptions<List<DemoUser>> users, JwtTokenService tokens) =>
            {
                var user = users.Value.FirstOrDefault(u =>
                    string.Equals(u.Username, request.Username, StringComparison.OrdinalIgnoreCase));

                // Respuesta idéntica para usuario inexistente o clave incorrecta (no revela cuál falló)
                if (user is null || !JwtTokenService.SecureEquals(user.Password, request.Password ?? string.Empty))
                    return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Credenciales inválidas.");

                var (token, expiresAt) = tokens.Create(user.Username, user.Role);
                return Results.Ok(new TokenResponse(token, "Bearer", expiresAt, user.Role));
            })
            .WithTags("Auth")
            .AllowAnonymous()
            .RequireRateLimiting("auth");

        return app;
    }
}

public static class EventEndpoints
{
    public static IEndpointRouteBuilder MapEventEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/events")
            .WithTags("Events")
            .RequireRateLimiting("per-client");

        // Crear evento + zonas (transacción) y publicar EventCreated (asíncrono vía outbox)
        group.MapPost("/", async (CreateEventCommand command, ISender sender, CancellationToken ct) =>
            {
                var id = await sender.Send(command, ct);
                return Results.Created($"/events/{id}", new { id });
            })
            .RequireAuthorization(Policies.AdminOnly)
            .Produces(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        // Listado con caché en Redis
        group.MapGet("/", async (ISender sender, CancellationToken ct) => Results.Ok(await sender.Send(new GetEventsQuery(), ct)))
            .RequireAuthorization(Policies.CanRead)
            .Produces<IReadOnlyList<EventSummaryDto>>();

        group.MapGet("/{id:guid}", async (Guid id, ISender sender, CancellationToken ct) =>
                Results.Ok(await sender.Send(new GetEventByIdQuery(id), ct)))
            .RequireAuthorization(Policies.CanRead)
            .Produces<EventDetailDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        // Publicar evento (Draft → Published) y emitir EventPublished
        group.MapPost("/{id:guid}/publish", async (Guid id, ISender sender, CancellationToken ct) =>
            {
                await sender.Send(new PublishEventCommand(id), ct);
                return Results.NoContent();
            })
            .RequireAuthorization(Policies.AdminOnly)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }
}
