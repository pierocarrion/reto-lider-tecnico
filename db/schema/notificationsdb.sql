-- DDL de referencia de notificationsdb (equivalente al modelo EF Core de NotificationService).

CREATE TABLE IF NOT EXISTS notification_jobs (
    id              uuid PRIMARY KEY,
    message_id      uuid          NOT NULL,
    message_type    varchar(100)  NOT NULL,       -- EventCreated | EventPublished
    event_id        uuid          NOT NULL,
    event_name      varchar(200)  NOT NULL,
    correlation_id  uuid          NOT NULL,
    payload_hash    varchar(64)   NOT NULL,       -- SHA-256 del payload (integridad / auditoría)
    occurred_at     timestamptz   NOT NULL,
    received_at     timestamptz   NOT NULL,
    status          varchar(20)   NOT NULL,       -- Pending | Sent | Failed
    attempts        integer       NOT NULL DEFAULT 0,
    last_error      varchar(1000) NULL,
    processed_at    timestamptz   NULL
);

-- Idempotencia: el mismo mensaje no puede registrarse dos veces
CREATE UNIQUE INDEX IF NOT EXISTS ux_notification_jobs_message_id ON notification_jobs (message_id);
CREATE INDEX IF NOT EXISTS ix_notification_jobs_event_id ON notification_jobs (event_id);
CREATE INDEX IF NOT EXISTS ix_notification_jobs_status ON notification_jobs (status);
