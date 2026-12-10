# Arquitectura — Plataforma de Eventos Online

> Autor: Piero Carrión · Rol: Líder Técnico · Versión 1.0
>
> Este documento cubre: (1) la arquitectura objetivo completa sobre AWS (con opción híbrida),
> (2) los microservicios, sus datos y su comunicación, (3) seguridad, resiliencia y observabilidad,
> y (4) cómo el MVP entregado en este repositorio materializa esas decisiones.

---

## 1. Drivers de arquitectura

| Atributo de calidad | Escenario concreto | Decisión principal |
|---|---|---|
| **Alta concurrencia** | Apertura de preventa: 50k usuarios en 5 min sobre un evento de 20k entradas | Sala de espera virtual + reservas temporales (holds) con escritura condicional atómica |
| **Consistencia (cero sobreventa)** | Dos clientes compiten por la última entrada de una zona | Inventario con `available >= qty` condicional (DynamoDB) y saga con compensación |
| **Disponibilidad** | El PSP o el proveedor de SMS fallan | Mensajería asíncrona, circuit breaker, colas con DLQ: la falla no tumba la compra ni el catálogo |
| **Auditabilidad** | “¿Quién cambió el precio de VIP y cuándo?” | Eventos de dominio inmutables + servicio de auditoría append-only + correlationId de punta a punta |
| **Rendimiento en búsqueda** | Búsqueda por texto, fecha, ciudad, categoría y precio < 200 ms p95 | Read model en OpenSearch (CQRS) + caché Redis/CloudFront |
| **Evolución** | Agregar promociones, marketplace, BI | Servicios por bounded context, contratos versionados, eventos publicados (pub/sub) |
| **Seguridad y cumplimiento** | PCI DSS, Ley 29733 de Protección de Datos Personales | Tokenización en el PSP (sin datos de tarjeta), OIDC/OAuth 2.0, cifrado, mínimo privilegio |

---

## 2. Contexto (C4 nivel 1)

```mermaid
flowchart LR
    cliente([Cliente final])
    promotor([Organizador / Promotor])
    admin([Administrador])
    staff([Staff de puerta])

    plataforma[["Plataforma de Eventos Online"]]

    psp[(PSP de pagos)]
    msg[(Mensajería: Email / SMS / Push / WhatsApp)]
    fraude[(Antifraude)]
    bi[(BI / CRM)]
    idp[(IdP OIDC)]

    cliente -- busca, compra, descarga ticket --> plataforma
    promotor -- crea eventos, zonas, precios, campañas --> plataforma
    admin -- gobierno, catálogos, fraude, soporte --> plataforma
    staff -- check-in online/offline --> plataforma

    plataforma -- cobros, reembolsos, webhooks --> psp
    plataforma -- notificaciones --> msg
    plataforma -- score de riesgo --> fraude
    plataforma -- eventos de negocio --> bi
    plataforma -- autenticación --> idp
```

---

## 3. Microservicios (bounded contexts)

| # | Servicio | Responsabilidad | Base de datos | Por qué ese motor | Publica | Consume |
|---|---|---|---|---|---|---|
| 1 | **Identity** (Amazon Cognito / Keycloak) | Usuarios, login, MFA, emisión de tokens OIDC | Gestionado por el IdP | No reinventar seguridad | `UserRegistered` | — |
| 2 | **Customer Profile** | Perfil, preferencias, consentimientos (Ley 29733) | Aurora PostgreSQL | Datos relacionales y consentimientos auditables | `ProfileUpdated` | `UserRegistered` |
| 3 | **Event Catalog** *(MVP: EventService)* | Eventos, zonas, precios, aforo, reglas, publicación | Aurora PostgreSQL | Agregado con invariantes y transacciones ACID | `EventCreated`, `EventPublished`, `EventUpdated`, `EventCancelled` | — |
| 4 | **Search** | Búsqueda avanzada y facetas sobre eventos publicados | Amazon OpenSearch + Redis | Full-text, filtros geográficos y facetas en ms | — | `EventPublished`, `EventUpdated`, `InventoryChanged` |
| 5 | **Inventory / Booking** | Disponibilidad por zona, holds temporales (TTL), confirmación/liberación | DynamoDB (+ Redis para la sala de espera) | Escrituras condicionales atómicas a escala, TTL nativo | `SeatsHeld`, `SeatsConfirmed`, `SeatsReleased`, `InventoryChanged` | `EventPublished`, `OrderCancelled`, `PaymentFailed` |
| 6 | **Order** | Carrito, orden, saga de compra (orquestador) | Aurora PostgreSQL | Estado transaccional de la orden y del saga | `OrderPlaced`, `OrderConfirmed`, `OrderCancelled` | `SeatsHeld`, `PaymentAuthorized`, `PaymentFailed` |
| 7 | **Payment** | Integración PSP (adapter), idempotency keys, webhooks, reembolsos, conciliación | Aurora PostgreSQL (ledger) | Exactitud contable, unicidad de operaciones | `PaymentAuthorized`, `PaymentFailed`, `RefundCompleted` | `OrderPlaced`, `RefundRequested` |
| 8 | **Ticketing** | Emisión de tickets con QR firmado (JWS), PDF/Wallet | DynamoDB + S3 | Lectura por clave a gran escala; archivos en S3 | `TicketIssued`, `TicketRevoked` | `OrderConfirmed`, `RefundCompleted` |
| 9 | **Check-in** | Validación de ingreso online y offline, anti-reuso | DynamoDB (+ almacenamiento local en la app de staff) | Escritura condicional “primer uso gana”, baja latencia | `TicketCheckedIn` | `TicketIssued`, `TicketRevoked` |
| 10 | **Notification** *(MVP: NotificationService)* | Email (SES), SMS (SNS), push (Pinpoint), WhatsApp (Business API); plantillas; idempotencia | PostgreSQL (MVP) → DynamoDB | Registro de envíos y deduplicación por `messageId` | `NotificationSent`, `NotificationFailed` | Todos los eventos que requieren aviso |
| 11 | **Promotions** *(fase 2)* | Cupones, preventas por segmento, reglas de precio | Aurora PostgreSQL | Reglas relacionales | `PromotionApplied` | `OrderPlaced` |
| 12 | **Audit** | Bitácora inmutable de todas las operaciones | S3 (Object Lock) + Athena | Append-only, retención legal, consulta ad hoc | — | Todos los eventos |
| 13 | **Backoffice BFF** | API para Admin/Promotor (agrega datos de varios servicios) | Sin estado | Desacopla UI de la granularidad de servicios | — | — |
| 14 | **Analytics** | Data lake y BI | S3 + Glue + Athena / QuickSight | Costo bajo, consultas analíticas | — | Todos los eventos (vía Firehose) |

**Regla de oro:** cada servicio es dueño de sus datos (*database-per-service*). Ningún servicio lee la base de otro; se integran por API o por eventos.

---

## 4. Vista de contenedores y comunicación

```mermaid
flowchart TB
    subgraph clients[Canales]
        spa[SPA React / Next.js<br/>CloudFront + S3]
        mobile[App móvil cliente]
        staffapp[App Staff check-in<br/>modo offline]
        backoffice[Portal Promotor / Admin]
    end

    waf[AWS WAF + Shield]
    gw[API Gateway<br/>validación JWT, throttling, cuotas]
    room[Sala de espera virtual<br/>tokens en Redis]
    idp[Cognito / Keycloak<br/>OIDC + OAuth 2.0]

    subgraph svc[Microservicios .NET en ECS Fargate]
        catalog[Event Catalog]
        search[Search]
        inventory[Inventory / Booking]
        order[Order + Saga]
        payment[Payment]
        ticketing[Ticketing]
        checkin[Check-in]
        notif[Notification]
        audit[Audit]
        profile[Customer Profile]
        bff[Backoffice BFF]
    end

    broker{{Broker de eventos<br/>Amazon SNS + SQS con DLQ<br/>local: RabbitMQ}}

    subgraph data[Datos]
        pg1[(Aurora PG<br/>catalog)]
        os[(OpenSearch)]
        ddb1[(DynamoDB<br/>inventory)]
        pg2[(Aurora PG<br/>orders)]
        pg3[(Aurora PG<br/>payments)]
        ddb2[(DynamoDB<br/>tickets)]
        redis[(ElastiCache Redis)]
        s3[(S3 Object Lock<br/>auditoría)]
    end

    psp[(PSP)]
    ses[(SES / SNS SMS / WhatsApp)]

    spa & mobile & backoffice --> waf --> gw
    staffapp --> waf
    spa -. login PKCE .-> idp
    gw --> room
    gw -- HTTP sync --> catalog & search & inventory & order & ticketing & checkin & profile & bff

    catalog --> pg1
    search --> os
    search --> redis
    inventory --> ddb1
    order --> pg2
    payment --> pg3
    payment -- HTTPS + idempotency key<br/>circuit breaker --> psp
    ticketing --> ddb2
    notif --> ses
    audit --> s3

    catalog -- EventCreated / EventPublished --> broker
    inventory -- SeatsHeld / Released --> broker
    order -- OrderPlaced / Confirmed --> broker
    payment -- PaymentAuthorized / Failed --> broker
    ticketing -- TicketIssued --> broker
    broker --> search & inventory & order & payment & ticketing & checkin & notif & audit
```

### 4.1 ¿Síncrono o asíncrono? Criterio por caso de uso

| Caso de uso | Tipo | Justificación |
|---|---|---|
| Buscar eventos, ver detalle | **Síncrono** (HTTP → Search / caché) | El usuario espera la respuesta; se sirve de un read model optimizado |
| Crear / publicar evento | **Síncrono** para el comando + **asíncrono** para propagar (`EventPublished` → Search, Inventory, Notification) | El promotor necesita confirmación inmediata; los demás servicios se enteran sin acoplarse |
| Reservar entradas (hold) | **Síncrono** (Inventory) | El cliente debe saber al instante si obtuvo las entradas |
| Pagar | **Síncrono** hacia el PSP con timeout + **asíncrono** por webhook | El PSP confirma tarde o reintenta; el webhook es la fuente de verdad |
| Confirmar orden, emitir ticket, notificar | **Asíncrono** (saga por eventos) | Pasos largos y tolerantes a reintento; cada paso es idempotente |
| Check-in | **Síncrono** online; **offline** con QR firmado y sincronización posterior | La puerta no puede depender de la conectividad |
| Auditoría y BI | **Asíncrono** | Nunca deben frenar el flujo transaccional |

---

## 5. Flujo crítico: compra con alta concurrencia sin sobreventa

```mermaid
sequenceDiagram
    autonumber
    actor C as Cliente
    participant GW as API Gateway
    participant WR as Sala de espera
    participant INV as Inventory
    participant ORD as Order (saga)
    participant PAY as Payment
    participant PSP as PSP
    participant TKT as Ticketing
    participant NOT as Notification

    C->>GW: Entrar a la preventa
    GW->>WR: ¿Hay turno?
    WR-->>C: Turno asignado (token firmado, TTL)
    C->>INV: POST /holds {zone, qty} + token de turno
    INV->>INV: UpdateItem condicional<br/>available >= qty (atómico)
    alt hay disponibilidad
        INV-->>C: 201 hold (expira en 10 min)
        INV--)ORD: SeatsHeld
        C->>ORD: POST /orders {holdId} + Idempotency-Key
        ORD--)PAY: OrderPlaced
        PAY->>PSP: Autorizar (idempotency key, timeout 3 s, circuit breaker)
        PSP--)PAY: Webhook: aprobado
        PAY--)ORD: PaymentAuthorized
        ORD--)INV: confirmar hold → SeatsConfirmed
        ORD--)TKT: OrderConfirmed
        TKT--)NOT: TicketIssued
        NOT-->>C: Email / WhatsApp con QR
    else sin stock
        INV-->>C: 409 agotado (sin bloquear a otros)
    end
    Note over INV,ORD: Si el pago falla o el hold expira (TTL de DynamoDB → stream),<br/>la saga compensa: SeatsReleased y OrderCancelled.
```

**Por qué no hay sobreventa:** la única operación que descuenta stock es una escritura condicional
sobre una sola fila por zona (`SET available = available - :qty IF available >= :qty`). DynamoDB la
serializa a nivel de ítem; no hay lectura-luego-escritura. Para zonas con muchísima demanda se
particiona el contador en *N* shards (por ejemplo, 10 ítems por zona) para repartir la escritura.

---

## 6. Datos: SQL vs NoSQL por servicio

- **Aurora PostgreSQL** cuando hay **invariantes entre varias filas y transacciones** (catálogo con
  zonas, órdenes, ledger de pagos, perfiles con consentimientos).
- **DynamoDB** cuando el acceso es **por clave, a gran escala, con escrituras condicionales** (inventario,
  tickets, check-in).
- **OpenSearch** para **búsqueda** (texto, facetas, geolocalización) como read model alimentado por eventos.
- **Redis (ElastiCache)** para **caché** de catálogo y listados, **sala de espera**, rate limiting y tokens efímeros.
- **S3** para **archivos** (PDF de tickets, imágenes) y **auditoría inmutable** (Object Lock + Athena).

Consistencia entre servicios: **eventual**, gobernada por eventos con el patrón **Transactional Outbox**
(el cambio de negocio y el mensaje se guardan en la misma transacción) e **Inbox/idempotencia** en los consumidores.

---

## 7. Seguridad

```mermaid
flowchart LR
    u[Usuario] -- Authorization Code + PKCE --> idp[IdP OIDC]
    idp -- access token JWT<br/>roles + scopes --> u
    u -- Bearer JWT --> gw[API Gateway<br/>valida firma, exp, aud]
    gw --> s[Microservicio<br/>vuelve a validar + autoriza por rol y por recurso]
    s -- client credentials<br/>token de servicio --> s2[Otro microservicio]
```

- **Autenticación:** OIDC sobre OAuth 2.0. SPA y móvil con *Authorization Code + PKCE*; servicio a
  servicio con *Client Credentials*. Tokens de acceso cortos (15 min) y refresh tokens rotativos.
- **Autorización:** roles `Cliente`, `Promotor`, `Admin`, `Staff` + scopes (`events:write`,
  `checkin:validate`…). **Autorización por recurso** para evitar IDOR: un promotor solo opera eventos
  donde `ownerId = sub`; un cliente solo ve sus órdenes.
- **Perímetro:** CloudFront + AWS WAF (OWASP Top 10, bots), Shield, throttling y cuotas en API Gateway,
  rate limiting por usuario/IP también en cada servicio.
- **Datos:** TLS 1.2+ en tránsito; cifrado en reposo con KMS; secretos en Secrets Manager con rotación;
  **cero datos de tarjeta** en la plataforma (formularios alojados/tokenización del PSP → alcance PCI SAQ A);
  minimización de PII y consentimientos según la Ley 29733.
- **Tickets:** QR con payload firmado (JWS, clave privada en KMS). La app de staff valida la firma
  offline con la clave pública y sincroniza los check-ins al reconectar (el primer check-in gana).
- **Errores y logs:** ProblemDetails sin stack traces ni detalles de BD; logs estructurados sin tokens,
  contraseñas ni PII.
- **Boundaries:** cada servicio en subred privada; solo API Gateway/ALB es público; security groups
  por servicio; IAM roles por tarea (mínimo privilegio).

---

## 8. Resiliencia y alta concurrencia

| Patrón | Dónde se aplica |
|---|---|
| Sala de espera virtual + *token bucket* | Apertura de ventas (protege al backend de picos) |
| Escritura condicional / concurrencia optimista | Inventory (DynamoDB), Catalog (`xmin` de PostgreSQL) |
| Transactional Outbox + Inbox / idempotencia | Todos los productores y consumidores de eventos |
| Saga orquestada con compensaciones | Compra: hold → orden → pago → ticket |
| Reintentos con backoff exponencial y *jitter* | Consumidores (MassTransit), llamadas HTTP (Polly) |
| Circuit breaker + timeout | PSP, antifraude, proveedores de mensajería |
| Bulkhead | Pools y colas separadas por proveedor (un SMS lento no afecta email) |
| DLQ + *redrive* | Cada cola SQS/RabbitMQ; alarmas sobre la profundidad de la DLQ |
| Degradación elegante | Search cae a caché; si Redis falla, se lee de BD; si antifraude no responde, regla por defecto |
| CQRS | Escritura en Catalog, lectura en Search/caché |
| Autoescalado | ECS por CPU/RPS y por profundidad de cola; Aurora Serverless v2; DynamoDB on-demand |
| Multi-AZ | Aurora, ElastiCache, ECS, OpenSearch |

---

## 9. Despliegue en AWS (con opción híbrida)

```mermaid
flowchart TB
    subgraph edge[Borde]
        cf[CloudFront + WAF]
        r53[Route 53]
    end
    subgraph vpc[VPC · 3 AZ]
        subgraph pub[Subredes públicas]
            alb[ALB / API Gateway VPC Link]
            nat[NAT Gateway]
        end
        subgraph app[Subredes privadas · aplicación]
            ecs[ECS Fargate<br/>servicios .NET]
            lambda[Lambda<br/>tareas puntuales: liberar holds, webhooks]
        end
        subgraph dat[Subredes privadas · datos]
            aurora[(Aurora PostgreSQL)]
            ddb[(DynamoDB · VPC endpoint)]
            ec[(ElastiCache Redis)]
            ops[(OpenSearch)]
        end
    end
    sns[SNS + SQS + DLQ]
    cog[Cognito]
    sm[Secrets Manager / KMS]
    obs[CloudWatch · X-Ray · ADOT]
    onprem[On-premise<br/>ERP / CRM legado]

    r53 --> cf --> alb --> ecs
    ecs --> aurora & ddb & ec & ops & sns
    sns --> lambda
    ecs --> sm
    ecs --> obs
    vpc <-. Site-to-Site VPN / Direct Connect .-> onprem
```

- **Cómputo:** ECS Fargate para los servicios (sin administrar servidores); Lambda para tareas
  puntuales dirigidas por eventos (liberar holds vencidos, procesar webhooks).
- **Broker en AWS:** SNS (fan-out) + SQS (colas por consumidor, DLQ nativa). El código no cambia:
  MassTransit cambia de transporte RabbitMQ (local) a Amazon SQS por configuración.
- **Híbrido:** si la organización conserva sistemas on-premise (ERP contable, CRM), se integran por
  VPN/Direct Connect consumiendo eventos (`OrderConfirmed`, `RefundCompleted`) sin acoplar el núcleo.
- **IaC y entrega:** Terraform por entorno (DEV → QA → Staging → Production), pipelines con build,
  pruebas, SAST/DAST, escaneo de imágenes, despliegue blue/green y aprobación manual hacia producción.

---

## 10. Observabilidad

- **Trazas distribuidas** con OpenTelemetry (ADOT → X-Ray) y **correlationId** propagado
  HTTP → outbox → broker → consumidor (implementado en el MVP).
- **Métricas RED** por servicio y **métricas de negocio**: entradas vendidas/min, holds vencidos,
  tasa de aprobación del PSP, profundidad de DLQ, **sobreventas = 0**.
- **Logs estructurados JSON** centralizados en CloudWatch Logs con retención por política.
- **Alertas** (p95, errores 5xx, DLQ > 0, circuit breaker abierto) y *runbooks* asociados.
- **Health checks** de liveness/readiness para ECS y el ALB.

---

## 11. Decisiones clave (ADR resumidos)

1. **Microservicios por bounded context, no por tabla.** Se empieza con los servicios del flujo
   crítico; Promotions y Analytics quedan para fases posteriores.
2. **Outbox en lugar de 2PC.** Garantiza que no se pierdan ni se inventen eventos sin transacciones distribuidas.
3. **DynamoDB para inventario.** Es la pieza más contenciosa; la escritura condicional atómica evita la sobreventa sin bloqueos.
4. **MassTransit como abstracción del broker.** Mismo código con RabbitMQ en local y SNS/SQS en AWS.
5. **IdP gestionado.** Cognito (o Keycloak si la organización requiere on-premise) en lugar de un servicio de identidad propio.
6. **PSP con tokenización.** La plataforma nunca toca datos de tarjeta.

---

## 12. Lo que implementa el MVP de este repositorio

```mermaid
flowchart LR
    ui[React · Registrar evento] -- POST /events + JWT --> api1[EventService .NET 9]
    api1 -- 1 transacción: events + zones + OutboxMessage --> db1[(PostgreSQL · eventsdb)]
    api1 -- GET /events cache-aside --> redis[(Redis)]
    api1 -. Outbox delivery .-> rmq{{RabbitMQ}}
    rmq -- EventCreated / EventPublished --> api2[NotificationService .NET 9]
    api2 -- notification_jobs · UNIQUE message_id --> db2[(PostgreSQL · notificationsdb)]
    api2 -- SMTP MailKit --> mail[Mailpit]
    rmq -. 3 reintentos fallidos .-> dlq[[notification-event-created_error · DLQ]]
```

| Requisito del reto | Cómo se cumple |
|---|---|
| Arquitectura limpia & DDD | Proyectos `Domain` / `Application` / `Infrastructure` / `Api` por servicio; agregado `Event` con invariantes; casos de uso con MediatR |
| `POST /events` en una transacción | Evento + zonas + mensaje de outbox se confirman en un único `SaveChanges` |
| Publicación asíncrona `EventCreated` | MassTransit Bus Outbox → RabbitMQ (entrega garantizada aunque el broker esté caído en ese momento) |
| `GET /events` con Redis | Cache-aside con TTL de 60 s, invalidación al crear/publicar y degradación a BD si Redis falla |
| Mensaje con formato mínimo | `messageId`, `eventId`, `name`, `occurredAt`, `correlationId`, `version` (+ campos aditivos) |
| Idempotencia del consumidor | `notification_jobs` con índice único en `message_id`; duplicados se descartan |
| Reintentos | `UseMessageRetry` con intervalos 1 s, 5 s, 15 s |
| DLQ (bonus) | Cola `*_error` de MassTransit + `Fault<T>` marca el job como `Failed` |
| Persistencia por servicio | `eventsdb` y `notificationsdb` con usuarios distintos |
| Correo | MailKit → Mailpit (local) / Amazon SES (AWS) |
| Seguridad (bonus) | JWT con roles (Admin escribe, User lee), rate limiting, ProblemDetails sin detalles internos, logs sin tokens |
| Observabilidad mínima | Logs JSON con correlationId, `/health`, endpoint `GET /notifications` para auditar envíos |
