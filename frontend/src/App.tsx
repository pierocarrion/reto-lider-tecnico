import { FormEvent, useCallback, useEffect, useState } from 'react';
import { api, ApiError, EventSummary } from './api';

interface ZoneRow {
  key: number;
  name: string;
  price: string;
  capacity: string;
}

type Errors = Record<string, string>;

let nextKey = 1;
const emptyZone = (): ZoneRow => ({ key: nextKey++, name: '', price: '', capacity: '' });

/** Validación mínima del lado del cliente (el backend vuelve a validar todo). */
function validate(name: string, startsAt: string, venue: string, zones: ZoneRow[]): Errors {
  const errors: Errors = {};
  if (!name.trim()) errors.name = 'El nombre es obligatorio.';
  if (!venue.trim()) errors.venue = 'El lugar es obligatorio.';
  if (!startsAt) errors.startsAt = 'La fecha es obligatoria.';
  else if (new Date(startsAt) <= new Date()) errors.startsAt = 'La fecha debe ser futura.';
  if (zones.length === 0) errors.zones = 'Agrega al menos una zona.';

  const seen = new Set<string>();
  zones.forEach((z, i) => {
    const zoneName = z.name.trim().toLowerCase();
    if (!zoneName) errors[`zone-${i}-name`] = 'Obligatorio.';
    else if (seen.has(zoneName)) errors[`zone-${i}-name`] = 'Zona repetida.';
    seen.add(zoneName);

    const price = Number(z.price);
    if (z.price === '' || Number.isNaN(price) || price < 0) errors[`zone-${i}-price`] = 'Precio ≥ 0.';

    const capacity = Number(z.capacity);
    if (z.capacity === '' || !Number.isInteger(capacity) || capacity <= 0) errors[`zone-${i}-capacity`] = 'Capacidad > 0.';
  });
  return errors;
}

export default function App() {
  const [token, setToken] = useState('');
  const [role, setRole] = useState('');
  const [name, setName] = useState('');
  const [startsAt, setStartsAt] = useState('');
  const [venue, setVenue] = useState('');
  const [zones, setZones] = useState<ZoneRow[]>([emptyZone()]);
  const [errors, setErrors] = useState<Errors>({});
  const [saving, setSaving] = useState(false);
  const [apiError, setApiError] = useState<ApiError | null>(null);
  const [success, setSuccess] = useState<{ id: string; correlationId?: string } | null>(null);
  const [events, setEvents] = useState<EventSummary[]>([]);
  const [loadingList, setLoadingList] = useState(false);

  const login = async (username: string, password: string) => {
    setApiError(null);
    try {
      const { data } = await api.getToken(username, password);
      setToken(data.accessToken);
      setRole(data.role);
    } catch (e) {
      setApiError(e as ApiError);
    }
  };

  const loadEvents = useCallback(async () => {
    if (!token) return;
    setLoadingList(true);
    try {
      const { data } = await api.listEvents(token);
      setEvents(data);
    } catch (e) {
      setApiError(e as ApiError);
    } finally {
      setLoadingList(false);
    }
  }, [token]);

  useEffect(() => {
    void loadEvents();
  }, [loadEvents]);

  const updateZone = (key: number, field: keyof Omit<ZoneRow, 'key'>, value: string) =>
    setZones((current) => current.map((z) => (z.key === key ? { ...z, [field]: value } : z)));

  const onSubmit = async (e: FormEvent) => {
    e.preventDefault();
    setApiError(null);
    setSuccess(null);

    const validation = validate(name, startsAt, venue, zones);
    setErrors(validation);
    if (Object.keys(validation).length > 0) return;
    if (!token) {
      setApiError(new ApiError('Primero obtén un token (botón "Entrar como Admin").', 401));
      return;
    }

    setSaving(true);
    try {
      const { data, correlationId } = await api.createEvent(
        {
          name: name.trim(),
          venue: venue.trim(),
          startsAt: new Date(startsAt).toISOString(),
          zones: zones.map((z) => ({ name: z.name.trim(), price: Number(z.price), capacity: Number(z.capacity) })),
        },
        token,
      );
      setSuccess({ id: data.id, correlationId });
      setName('');
      setStartsAt('');
      setVenue('');
      setZones([emptyZone()]);
      void loadEvents();
    } catch (err) {
      setApiError(err as ApiError);
    } finally {
      setSaving(false);
    }
  };

  const publish = async (id: string) => {
    setApiError(null);
    try {
      await api.publishEvent(id, token);
      void loadEvents();
    } catch (err) {
      setApiError(err as ApiError);
    }
  };

  return (
    <main className="container">
      <header>
        <h1>Plataforma de Eventos</h1>
        <div className="session">
          {token ? (
            <span className="badge">Sesión: {role}</span>
          ) : (
            <span className="muted">Sin sesión</span>
          )}
          <button type="button" onClick={() => login('admin', 'Admin123!')}>Entrar como Admin</button>
          <button type="button" className="secondary" onClick={() => login('user', 'User123!')}>Entrar como User</button>
        </div>
      </header>

      {apiError && (
        <div className="alert error" role="alert">
          <strong>{apiError.message}</strong>
          {Object.entries(apiError.fieldErrors).map(([field, messages]) => (
            <div key={field}>{field}: {messages.join(' ')}</div>
          ))}
          {apiError.correlationId && <small>correlationId: {apiError.correlationId}</small>}
        </div>
      )}
      {success && (
        <div className="alert ok" role="status">
          Evento registrado: <code>{success.id}</code>. Se publicó <code>EventCreated</code> en la cola; revisa el correo en Mailpit.
          {success.correlationId && <small> correlationId: {success.correlationId}</small>}
        </div>
      )}

      <section className="card">
        <h2>Registrar evento</h2>
        <form onSubmit={onSubmit} noValidate>
          <div className="grid">
            <label>
              Nombre del evento *
              <input value={name} onChange={(e) => setName(e.target.value)} maxLength={200} />
              {errors.name && <span className="field-error">{errors.name}</span>}
            </label>
            <label>
              Fecha *
              <input type="datetime-local" value={startsAt} onChange={(e) => setStartsAt(e.target.value)} />
              {errors.startsAt && <span className="field-error">{errors.startsAt}</span>}
            </label>
            <label className="full">
              Lugar *
              <input value={venue} onChange={(e) => setVenue(e.target.value)} maxLength={200} />
              {errors.venue && <span className="field-error">{errors.venue}</span>}
            </label>
          </div>

          <h3>Zonas</h3>
          {errors.zones && <span className="field-error">{errors.zones}</span>}
          <table className="zones">
            <thead>
              <tr><th>Nombre</th><th>Precio (S/)</th><th>Capacidad</th><th /></tr>
            </thead>
            <tbody>
              {zones.map((z, i) => (
                <tr key={z.key}>
                  <td>
                    <input aria-label={`Nombre zona ${i + 1}`} value={z.name} onChange={(e) => updateZone(z.key, 'name', e.target.value)} />
                    {errors[`zone-${i}-name`] && <span className="field-error">{errors[`zone-${i}-name`]}</span>}
                  </td>
                  <td>
                    <input aria-label={`Precio zona ${i + 1}`} type="number" min={0} step="0.01" value={z.price} onChange={(e) => updateZone(z.key, 'price', e.target.value)} />
                    {errors[`zone-${i}-price`] && <span className="field-error">{errors[`zone-${i}-price`]}</span>}
                  </td>
                  <td>
                    <input aria-label={`Capacidad zona ${i + 1}`} type="number" min={1} step="1" value={z.capacity} onChange={(e) => updateZone(z.key, 'capacity', e.target.value)} />
                    {errors[`zone-${i}-capacity`] && <span className="field-error">{errors[`zone-${i}-capacity`]}</span>}
                  </td>
                  <td>
                    <button type="button" className="link" disabled={zones.length === 1} onClick={() => setZones((c) => c.filter((x) => x.key !== z.key))}>
                      Quitar
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <button type="button" className="secondary" onClick={() => setZones((c) => [...c, emptyZone()])}>+ Agregar zona</button>

          <div className="actions">
            <button type="submit" disabled={saving}>{saving ? 'Guardando…' : 'Guardar'}</button>
          </div>
        </form>
      </section>

      <section className="card">
        <div className="row">
          <h2>Eventos registrados</h2>
          <button type="button" className="secondary" onClick={() => void loadEvents()} disabled={!token || loadingList}>
            {loadingList ? 'Cargando…' : 'Actualizar'}
          </button>
        </div>
        {!token ? (
          <p className="muted">Inicia sesión para ver el listado (GET /events, cacheado en Redis).</p>
        ) : events.length === 0 ? (
          <p className="muted">No hay eventos.</p>
        ) : (
          <table>
            <thead>
              <tr><th>Nombre</th><th>Fecha</th><th>Lugar</th><th>Zonas</th><th>Aforo</th><th>Desde</th><th>Estado</th><th /></tr>
            </thead>
            <tbody>
              {events.map((ev) => (
                <tr key={ev.id}>
                  <td>{ev.name}</td>
                  <td>{new Date(ev.startsAt).toLocaleString()}</td>
                  <td>{ev.venue}</td>
                  <td>{ev.zoneCount}</td>
                  <td>{ev.totalCapacity.toLocaleString()}</td>
                  <td>S/ {ev.minPrice.toFixed(2)}</td>
                  <td><span className={`status ${ev.status.toLowerCase()}`}>{ev.status}</span></td>
                  <td>
                    {role === 'Admin' && ev.status === 'Draft' && (
                      <button type="button" className="link" onClick={() => void publish(ev.id)}>Publicar</button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </section>
    </main>
  );
}
