using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using NotificationService.Application;
using NotificationService.Infrastructure;
using NotificationService.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(o =>
{
    o.IncludeScopes = true;
    o.UseUtcTimestamp = true;
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// Mismo emisor/audiencia que EventService: el endpoint de consulta solo es para administradores.
var jwt = builder.Configuration.GetSection("Jwt");
var signingKey = jwt["SigningKey"] ?? throw new InvalidOperationException("Falta Jwt:SigningKey");
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt["Issuer"],
            ValidAudience = jwt["Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "name",
            RoleClaimType = "role"
        };
    });
builder.Services.AddAuthorizationBuilder().AddPolicy("AdminOnly", p => p.RequireRole("Admin"));

builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddDbContextCheck<NotificationsDbContext>("postgres");

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();

// Observabilidad funcional: últimos registros de notificación (auditoría/idempotencia/fallos)
app.MapGet("/notifications", async (INotificationJobRepository repository, CancellationToken ct) =>
        (await repository.ListRecentAsync(50, ct)).Select(j => new
        {
            j.Id,
            j.MessageId,
            j.MessageType,
            j.EventId,
            j.EventName,
            j.CorrelationId,
            j.PayloadHash,
            Status = j.Status.ToString(),
            j.Attempts,
            j.LastError,
            j.ReceivedAt,
            j.ProcessedAt
        }))
    .RequireAuthorization("AdminOnly");

await app.Services.InitializeDatabaseAsync();

app.Run();
