-- DDL de referencia de eventsdb (equivalente al modelo EF Core de EventService).
-- En runtime el esquema lo crea EF Core; este script sirve para revisión del área de BD
-- y para entornos donde las migraciones se aplican por pipeline (Flyway/Liquibase o EF bundle).

CREATE TABLE IF NOT EXISTS events (
    id            uuid PRIMARY KEY,
    name          varchar(200) NOT NULL,
    starts_at     timestamptz  NOT NULL,
    venue         varchar(200) NOT NULL,
    status        varchar(20)  NOT NULL,          -- Draft | Published | Cancelled
    created_at    timestamptz  NOT NULL,
    created_by    varchar(100) NOT NULL,
    published_at  timestamptz  NULL
);
CREATE INDEX IF NOT EXISTS ix_events_status_starts_at ON events (status, starts_at);

CREATE TABLE IF NOT EXISTS zones (
    id        uuid PRIMARY KEY,
    event_id  uuid          NOT NULL REFERENCES events (id) ON DELETE CASCADE,
    name      varchar(100)  NOT NULL,
    price     numeric(12,2) NOT NULL CONSTRAINT ck_zones_price CHECK (price >= 0),
    capacity  integer       NOT NULL CONSTRAINT ck_zones_capacity CHECK (capacity > 0)
);
CREATE UNIQUE INDEX IF NOT EXISTS ux_zones_event_name ON zones (event_id, name);

-- Tablas del Transactional Outbox de MassTransit ("InboxState", "OutboxMessage", "OutboxState"):
-- las genera MassTransit.EntityFrameworkCore a partir del modelo (AddOutboxMessageEntity, etc.).

-- Datos semilla de ejemplo (EventService también los carga al arrancar si la tabla está vacía)
INSERT INTO events (id, name, starts_at, venue, status, created_at, created_by)
VALUES ('6f1b2c1e-1d2a-4c3b-9a10-000000000001', 'Concierto de lanzamiento (demo)',
        now() + interval '30 days', 'Estadio Nacional, Lima', 'Draft', now(), 'seed')
ON CONFLICT DO NOTHING;

INSERT INTO zones (id, event_id, name, price, capacity) VALUES
  ('6f1b2c1e-1d2a-4c3b-9a10-0000000000a1', '6f1b2c1e-1d2a-4c3b-9a10-000000000001', 'General', 120.00, 5000),
  ('6f1b2c1e-1d2a-4c3b-9a10-0000000000a2', '6f1b2c1e-1d2a-4c3b-9a10-000000000001', 'VIP',     350.00,  800),
  ('6f1b2c1e-1d2a-4c3b-9a10-0000000000a3', '6f1b2c1e-1d2a-4c3b-9a10-000000000001', 'Palco',   900.00,   60)
ON CONFLICT DO NOTHING;
