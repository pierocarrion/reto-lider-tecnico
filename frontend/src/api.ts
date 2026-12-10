export const API_URL = import.meta.env.VITE_API_URL ?? 'http://localhost:5001';

export interface ZoneInput {
  name: string;
  price: number;
  capacity: number;
}

export interface CreateEventRequest {
  name: string;
  startsAt: string; // ISO-8601 (UTC)
  venue: string;
  zones: ZoneInput[];
}

export interface EventSummary {
  id: string;
  name: string;
  startsAt: string;
  venue: string;
  status: string;
  zoneCount: number;
  totalCapacity: number;
  minPrice: number;
}

export interface TokenResponse {
  accessToken: string;
  tokenType: string;
  expiresAt: string;
  role: string;
}

/** Error de API normalizado a partir de ProblemDetails (RFC 7807). */
export class ApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly fieldErrors: Record<string, string[]> = {},
    public readonly correlationId?: string,
  ) {
    super(message);
  }
}

async function request<T>(path: string, init: RequestInit, token?: string): Promise<{ data: T; correlationId?: string }> {
  const headers: Record<string, string> = { 'Content-Type': 'application/json' };
  if (token) headers.Authorization = `Bearer ${token}`;

  let response: Response;
  try {
    response = await fetch(`${API_URL}${path}`, { ...init, headers: { ...headers, ...(init.headers as Record<string, string>) } });
  } catch {
    throw new ApiError('No se pudo conectar con la API. ¿Está levantado docker compose?', 0);
  }

  const correlationId = response.headers.get('X-Correlation-Id') ?? undefined;
  const body = response.status === 204 ? null : await response.json().catch(() => null);

  if (!response.ok) {
    const message =
      response.status === 401 ? 'Sesión inválida o expirada. Obtén un token nuevo.'
      : response.status === 403 ? 'Tu rol no tiene permiso para esta operación.'
      : response.status === 429 ? 'Demasiadas solicitudes. Espera un momento.'
      : body?.detail ?? body?.title ?? `Error ${response.status}`;
    throw new ApiError(message, response.status, body?.errors ?? {}, correlationId);
  }

  return { data: body as T, correlationId };
}

export const api = {
  getToken: (username: string, password: string) =>
    request<TokenResponse>('/auth/token', { method: 'POST', body: JSON.stringify({ username, password }) }),

  createEvent: (payload: CreateEventRequest, token: string) =>
    request<{ id: string }>('/events', { method: 'POST', body: JSON.stringify(payload) }, token),

  listEvents: (token: string) => request<EventSummary[]>('/events', { method: 'GET' }, token),

  publishEvent: (id: string, token: string) => request<null>(`/events/${id}/publish`, { method: 'POST' }, token),
};
