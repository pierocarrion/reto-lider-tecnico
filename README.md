# Reto Técnico — Líder Técnico · Plataforma de Eventos Online

Postulante: **Piero Carrión**

| Entregable | Ubicación |
|---|---|
| **A) Diagrama de arquitectura** (componentes, microservicios, flujos sync/async, seguridad, sustento) | [`docs/architecture.md`](docs/architecture.md) |
| **B) Backlog y Roadmap** (Scrum, sprints de 2 semanas, equipo, áreas de soporte, entornos, documentos) | [`docs/backlog-roadmap.xlsx`](docs/backlog-roadmap.xlsx) |
| **C) Código fuente** del MVP (2 APIs .NET 9 + React + Docker Compose + scripts de BD) | `src/`, `frontend/`, `db/`, `docker-compose.yml` |

---

## MVP en una imagen

```
React (Registrar evento) ──POST /events + JWT──▶ EventService (.NET 9)
                                                   │ 1 transacción: events + zones + OutboxMessage
                                                   ▼
                                           PostgreSQL · eventsdb        Redis (cache GET /events)
                                                   │ outbox delivery
                                                   ▼
                                               RabbitMQ ──EventCreated / EventPublished──▶ NotificationService (.NET 9)
                                                   │                                        │ notification_jobs (UNIQUE message_id)
                                    3 reintentos fallidos                                   ▼
                                                   ▼                              PostgreSQL · notificationsdb
                                 notification-event-created_error (DLQ)          SMTP (MailKit) ──▶ Mailpit
```

## Stack

- **Backend:** .NET 9, ASP.NET Core Minimal APIs, EF Core 9 (Npgsql), MassTransit 8 (RabbitMQ + EF Outbox),
  MediatR, FluentValidation, Polly, MailKit, StackExchange.Redis, JWT Bearer.
- **Frontend:** React 18 + TypeScript + Vite (CSS propio, sin dependencias de UI).
- **Infra local:** Docker Compose con PostgreSQL 16, RabbitMQ 3.13 (management), Redis 7 y Mailpit.

## Estructura

```
├── docker-compose.yml
├── db/
│   ├── init.sql                 # crea eventsdb / notificationsdb y sus usuarios (database-per-service)
│   └── schema/                  # DDL de referencia + datos semilla (revisión del área de BD)
├── docs/
│   ├── architecture.md          # arquitectura objetivo AWS/híbrida + diagramas Mermaid
│   └── backlog-roadmap.xlsx     # backlog, roadmap, entornos, documentos, RACI
├── frontend/                    # pantalla "Registrar evento" (React + TS)
└── src/
    ├── EventPlatform.sln
    ├── BuildingBlocks/EventPlatform.Contracts      # contratos de mensajes (EventCreated, EventPublished)
    ├── EventService/
    │   ├── EventService.Domain          # agregado Event + Zone, invariantes, eventos de dominio
    │   ├── EventService.Application     # casos de uso (MediatR), validación, puertos
    │   ├── EventService.Infrastructure  # EF Core, outbox MassTransit, Redis, repositorio
    │   └── EventService.Api             # endpoints, JWT/roles, rate limiting, ProblemDetails
    ├── NotificationService/
    │   ├── NotificationService.Domain          # NotificationJob (auditoría + idempotencia)
    │   ├── NotificationService.Application     # NotificationProcessor (idempotente), plantillas
    │   ├── NotificationService.Infrastructure  # consumidores, reintentos, DLQ, EF Core, MailKit
    │   └── NotificationService.Api             # host, /health, GET /notifications
    └── Tests/EventPlatform.UnitTests            # pruebas del dominio y de la idempotencia
```

Cada servicio sigue **Arquitectura Limpia**: las dependencias apuntan hacia el dominio;
`Domain` no referencia ningún framework; `Application` define puertos (`IEventRepository`,
`IIntegrationEventPublisher`, `IEventListCache`) que `Infrastructure` implementa.

---

## Cómo ejecutar

### Opción 1 — Todo con Docker (recomendada)

Requisitos: Docker Desktop o Podman Desktop.

```bash
docker compose up --build
# con Podman:  podman compose up --build
```

| Servicio | URL |
|---|---|
| Frontend (Registrar evento) | http://localhost:5173 |
| EventService · Swagger | http://localhost:5001/swagger |
| NotificationService · health | http://localhost:5002/health |
| RabbitMQ (guest / guest) | http://localhost:15672 |
| Mailpit (correos enviados) | http://localhost:8025 |

### Opción 2 — APIs desde el IDE

```bash
docker compose up -d postgres rabbitmq redis mailpit
dotnet run --project src/EventService/EventService.Api
dotnet run --project src/NotificationService/NotificationService.Api
cd frontend && npm install && npm run dev
```

Los `appsettings.json` ya apuntan a `localhost`. Al usar `dotnet run`, revise el puerto que muestra
la consola; el frontend usa `VITE_API_URL` (por defecto `http://localhost:5001`).

### Pruebas unitarias

```bash
dotnet test src/EventPlatform.sln
```

Cubren las invariantes del agregado `Event` (fechas, zonas, precios, capacidad, publicación) y la
idempotencia del `NotificationProcessor` (duplicados, carrera concurrente, reintento y estado `Failed`).

---

## Probar el flujo completo

1. **Obtener token** (usuarios demo definidos en `appsettings.json`):

   ```bash
   curl -s -X POST http://localhost:5001/auth/token \
     -H "Content-Type: application/json" \
     -d '{"username":"admin","password":"Admin123!"}'
   ```

   | Usuario | Clave | Rol | Permisos |
   |---|---|---|---|
   | `admin` | `Admin123!` | Admin | `POST /events`, `POST /events/{id}/publish`, `GET /events` |
   | `user` | `User123!` | User | `GET /events`, `GET /events/{id}` |

2. **Crear evento** (o use la pantalla en http://localhost:5173):

   ```bash
   curl -i -X POST http://localhost:5001/events \
     -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
     -H "X-Correlation-Id: 0b6a1c64-1111-4c1e-9e51-4c9b0d3a2f10" \
     -d '{
       "name": "Rock en el Parque",
       "startsAt": "2027-03-20T20:00:00-05:00",
       "venue": "Parque de la Exposición, Lima",
       "zones": [
         { "name": "General", "price": 120, "capacity": 5000 },
         { "name": "VIP", "price": 350, "capacity": 800 }
       ]
     }'
   ```

   Respuesta `201 Created` con el `id`. En la misma transacción se guardan el evento, sus zonas y el
   mensaje `EventCreated` en la tabla de outbox.

3. **Verificar la mensajería:** el correo aparece en **Mailpit** y el registro en
   `GET http://localhost:5002/notifications` (token Admin) con `status = Sent`, `payloadHash` y el mismo
   `correlationId` enviado en el paso 2.

4. **Listar con caché:** `GET /events` — la primera llamada lee PostgreSQL y guarda en Redis
   (`eventservice:events:list:v1`, TTL 60 s); las siguientes salen de Redis. Crear o publicar invalida la entrada.

5. **Publicar:** `POST /events/{id}/publish` → `EventPublished` → segundo correo.

### Probar reintentos, DLQ e idempotencia

- **Reintentos + DLQ:** detenga Mailpit (`docker compose stop mailpit`) y cree un evento.
  NotificationService reintenta 3 veces (1 s, 5 s, 15 s); luego el mensaje pasa a la cola
  `notification-event-created_error` (visible en la consola de RabbitMQ) y el job queda `Failed`
  con el error registrado. Vuelva a levantar Mailpit y mueva el mensaje desde la DLQ a la cola
  original (*Move messages* en la consola): se procesa y el job pasa a `Sent`.
- **Idempotencia:** cada mensaje se registra con su `messageId` bajo un índice único
  (`ux_notification_jobs_message_id`). Si el broker reentrega un mensaje ya enviado (por ejemplo,
  tras un reinicio del consumidor antes del ack), se descarta y se registra
  `Mensaje ... ya procesado` en los logs; ante dos réplicas que lo reciben a la vez, la restricción
  única resuelve la carrera. Los escenarios están automatizados en
  `NotificationProcessorTests` (`Same_message_twice_sends_only_one_email`,
  `Concurrent_duplicate_detected_by_unique_index_is_discarded`).
- **Outbox:** detenga RabbitMQ y cree un evento: la API responde `201` igual; al volver RabbitMQ,
  el mensaje pendiente se entrega solo.

---

## Base de datos

- `db/init.sql` (montado en `docker-entrypoint-initdb.d`) crea **una base y un usuario por servicio**:
  `eventsdb`/`events_app` y `notificationsdb`/`notifications_app`.
- Al arrancar, cada servicio crea su esquema con EF Core (`EnsureCreated`, con reintentos Polly
  mientras PostgreSQL levanta) e incluye las tablas del outbox de MassTransit. EventService carga un
  evento de ejemplo si la tabla está vacía (`Database:Seed`).
- `db/schema/*.sql` contiene el DDL equivalente (tablas, índices, checks) y datos semilla, para
  revisión del área de Base de Datos.

**Migraciones para QA / Staging / Producción** (en lugar de `EnsureCreated`):

```bash
dotnet tool install --global dotnet-ef
dotnet ef migrations add InitialCreate \
  --project src/EventService/EventService.Infrastructure \
  --startup-project src/EventService/EventService.Api
dotnet ef migrations bundle --project src/EventService/EventService.Infrastructure \
  --startup-project src/EventService/EventService.Api -o efbundle   # se ejecuta en el pipeline
```

(Ídem para NotificationService.) El pipeline ejecuta el *bundle* antes del despliegue, con aprobación del área de BD.

---

## Decisiones técnicas

| Tema | Decisión | Motivo |
|---|---|---|
| Consistencia evento ↔ mensaje | **Transactional Outbox** (MassTransit EF Outbox) | Sin 2PC; no se pierde ni se inventa un `EventCreated` si falla la BD o el broker |
| Idempotencia | Tabla `notification_jobs` con `UNIQUE(message_id)` | Garantía en la base de datos, válida con varias réplicas del consumidor |
| Reintentos | Intervalos 1 s / 5 s / 15 s; sin reintento para errores de formato | Errores transitorios se recuperan; los permanentes van rápido a la DLQ |
| DLQ | Cola `*_error` + `Fault<T>` → job `Failed` | Trazabilidad y reproceso manual controlado |
| Caché | Cache-aside en Redis, TTL corto e invalidación al escribir | Lectura rápida; si Redis cae, la API sigue con PostgreSQL |
| Concurrencia | Concurrencia optimista con `xmin` (PostgreSQL) | Dos administradores no pueden publicar/modificar el mismo evento a la vez |
| Seguridad | JWT con roles, rate limiting (100/min por usuario; 10/min en `/auth/token`), ProblemDetails sin detalles internos, CORS restringido, contenedores sin root | Requisitos de seguridad del reto |
| Fechas | Se persisten en UTC (`timestamptz`) | Evita ambigüedad entre zonas horarias |
| Trazabilidad | `X-Correlation-Id` de punta a punta + logs JSON | Seguir una operación desde la API hasta el correo |

### Fuera del alcance del MVP (contemplado en la arquitectura)

IdP OIDC real (Cognito/Keycloak), despliegue en AWS (ECS Fargate, SNS/SQS, Aurora, ElastiCache) con
Terraform, OpenTelemetry/X-Ray, inventario y compras con sala de espera. Ver `docs/architecture.md`.

> El endpoint `/auth/token` y las claves de `appsettings.json` son **solo para la demo local**.
> En otros entornos se deshabilita (`Auth:EnableDemoTokenEndpoint=false`) y los secretos se leen de
> AWS Secrets Manager.
