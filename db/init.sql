-- =====================================================================
-- Inicialización de PostgreSQL (se ejecuta una sola vez al crear el volumen)
-- Database-per-service: cada microservicio tiene su propia base y su
-- propio usuario con permisos solo sobre ella.
-- Las tablas las crea cada servicio al arrancar con EF Core (ver README);
-- el DDL equivalente está en db/schema/*.sql para revisión del área de BD.
-- =====================================================================

CREATE USER events_app WITH PASSWORD 'events_app_pwd';
CREATE DATABASE eventsdb OWNER events_app;

CREATE USER notifications_app WITH PASSWORD 'notifications_app_pwd';
CREATE DATABASE notificationsdb OWNER notifications_app;

-- Ningún servicio puede conectarse a la base del otro
REVOKE CONNECT ON DATABASE eventsdb FROM PUBLIC;
REVOKE CONNECT ON DATABASE notificationsdb FROM PUBLIC;
GRANT CONNECT ON DATABASE eventsdb TO events_app;
GRANT CONNECT ON DATABASE notificationsdb TO notifications_app;
