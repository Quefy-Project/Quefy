import { API_V1 } from '@/lib/config';
import { storage } from '@/session/storage';

import type { AuthResponse, ProblemDetails, UserDto } from './types';

const REFRESH_KEY = 'quefy.refreshToken';

/** A request that hears nothing back for this long fails as a network error (status 0) instead of hanging. */
export const DEFAULT_TIMEOUT_MS = 12_000;

/** An RFC 9457 problem returned by the API, or a network failure / timeout (`status` 0). */
export class ApiError extends Error {
  readonly status: number;
  readonly code: string;
  readonly problem: ProblemDetails | null;

  constructor(status: number, code: string, problem: ProblemDetails | null, message?: string) {
    super(message ?? problem?.title ?? code);
    this.name = 'ApiError';
    this.status = status;
    this.code = code;
    this.problem = problem;
  }

  get retryAfterSeconds(): number | null {
    const v = this.problem?.retryAfterSeconds;
    return typeof v === 'number' ? v : null;
  }
}

export const isApiError = (e: unknown, code?: string): e is ApiError =>
  e instanceof ApiError && (code === undefined || e.code === code);

/** Codes that mean this device's identity is gone for good (anything else is transient: keep the token). */
const AUTH_LOST_CODES = new Set(['refresh_token_invalid', 'refresh_token_reused', 'user_not_found']);

/**
 * True only for a definitive identity failure: the server rejected the refresh token (revoked, reused,
 * expired) or doesn't know the user. Timeouts, 429s, 5xx and tunnel errors are never auth loss.
 */
export const isAuthLost = (e: unknown): boolean => e instanceof ApiError && (AUTH_LOST_CODES.has(e.code) || e.status === 401);

/**
 * .NET writes DateTimeOffset with 7 fractional digits ("…:05.1234567+00:00"); trim to milliseconds so every
 * JS engine (Hermes included) parses it. Returns NaN only for genuinely invalid input.
 */
export function parseApiDate(iso: string | null | undefined): number {
  if (!iso) return NaN;
  return Date.parse(iso.replace(/(\.\d{3})\d+/, '$1'));
}

// ───────────────────────── tokens ─────────────────────────

interface Tokens {
  accessToken: string;
  accessTokenExpiresAt: number;
  refreshToken: string;
}

let tokens: Tokens | null = null;
let refreshing: Promise<void> | null = null;
/** After a 429 from /auth/refresh: don't ask again before this time (keeps the token, honours Retry-After). */
let refreshBlockedUntil = 0;
let refreshBlockedError: ApiError | null = null;
/** Called when the refresh token is definitively rejected: the session registers the device again. */
let onAuthLost: (() => Promise<AuthResponse>) | null = null;
const userListeners = new Set<(user: UserDto) => void>();

export const auth = {
  /** The stored refresh token, `null` when there is none. Rejects when secure storage can't be read. */
  async loadRefreshToken() {
    return storage.get(REFRESH_KEY);
  },
  async apply(res: AuthResponse) {
    const expiresAt = parseApiDate(res.accessTokenExpiresAt);
    tokens = {
      accessToken: res.accessToken,
      // Never NaN: an unparsable expiry would otherwise refresh before every request.
      accessTokenExpiresAt: Number.isFinite(expiresAt) ? expiresAt : Date.now() + 25 * 60_000,
      refreshToken: res.refreshToken,
    };
    refreshBlockedUntil = 0;
    refreshBlockedError = null;
    await storage.set(REFRESH_KEY, res.refreshToken);
    userListeners.forEach((l) => l(res.user));
  },
  async clear() {
    tokens = null;
    await storage.remove(REFRESH_KEY);
  },
  /** Revokes this device's session on the server (best effort) and forgets it locally. */
  async logout() {
    const refreshToken = tokens?.refreshToken ?? (await storage.get(REFRESH_KEY).catch(() => null));
    if (refreshToken) await request<void>('POST', '/auth/logout', { body: { refreshToken }, auth: false }).catch(() => undefined);
    await auth.clear();
  },
  get hasSession() {
    return tokens !== null;
  },
  setAuthLostHandler(handler: typeof onAuthLost) {
    onAuthLost = handler;
  },
  onUser(listener: (user: UserDto) => void) {
    userListeners.add(listener);
    return () => {
      userListeners.delete(listener);
    };
  },
  /**
   * A valid access token for REST and SignalR (`accessTokenFactory`), refreshing if needed. Rejects with the
   * real cause (network, 429, 5xx) when it can't get one, so nothing is ever sent without a token.
   */
  async accessToken(): Promise<string> {
    if (tokens && tokens.accessTokenExpiresAt - Date.now() > 30_000) return tokens.accessToken;
    await refreshOnce();
    if (!tokens) throw new ApiError(401, 'unauthorized', null);
    return tokens.accessToken;
  },
};

async function storedRefreshToken(): Promise<string | null> {
  if (tokens?.refreshToken) return tokens.refreshToken;
  try {
    return await storage.get(REFRESH_KEY);
  } catch {
    // The keychain is locked (or broken): that's not "no identity". Fail like a network error and retry later.
    throw new ApiError(0, 'storage_unavailable', null);
  }
}

/**
 * Single-flight refresh: concurrent 401s share one rotation (an old refresh token works once).
 * - success → new tokens;
 * - the server rejects the token (401 / refresh_token_* ) → the identity is gone: register again;
 * - anything else (network, timeout, 429, 5xx, a tunnel's 502) → throw, keeping the token for the next try.
 */
function refreshOnce(): Promise<void> {
  if (refreshing) return refreshing;
  refreshing = (async () => {
    try {
      if (Date.now() < refreshBlockedUntil && refreshBlockedError) throw refreshBlockedError;
      const refreshToken = await storedRefreshToken();
      if (refreshToken) {
        const { res, text } = await exchange(`${API_V1}/auth/refresh`, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
          body: JSON.stringify({ refreshToken }),
        });
        if (res.ok) {
          await auth.apply(JSON.parse(text) as AuthResponse);
          return;
        }
        const error = toApiError(res, text);
        if (!isAuthLost(error)) {
          if (error.status === 429) {
            refreshBlockedUntil = Date.now() + (error.retryAfterSeconds ?? 30) * 1000;
            refreshBlockedError = error;
          }
          throw error;
        }
        if (__DEV__) console.warn('[auth] refresh token rejected, registering this device again:', error.code);
      }
      // No token, or the server definitively rejected it: this identity is gone.
      tokens = null;
      await storage.remove(REFRESH_KEY);
      if (!onAuthLost) throw new ApiError(401, 'unauthorized', null);
      await onAuthLost();
    } finally {
      refreshing = null;
    }
  })();
  return refreshing;
}

// ───────────────────────── requests ─────────────────────────

export interface RequestOptions {
  body?: unknown;
  /** Send the bearer token (default true). */
  auth?: boolean;
  idempotencyKey?: string;
  signal?: AbortSignal;
  query?: Record<string, string | number | boolean | undefined | null>;
  /** Give up after this long (default 12 s; AI calls pass more). */
  timeoutMs?: number;
}

function buildUrl(path: string, query?: RequestOptions['query']) {
  const url = `${API_V1}${path}`;
  if (!query) return url;
  const qs = Object.entries(query)
    .filter(([, v]) => v !== undefined && v !== null && v !== '')
    .map(([k, v]) => `${encodeURIComponent(k)}=${encodeURIComponent(String(v))}`)
    .join('&');
  return qs ? `${url}?${qs}` : url;
}

const isAbort = (e: unknown) => (e as Error)?.name === 'AbortError';

let loggedUnreachable = false;
/** Dev only, once: which address failed, in Metro's log (a phone that can't reach the PC is usually its firewall). */
function logUnreachable(url: string, why: string) {
  if (!__DEV__ || loggedUnreachable) return;
  loggedUnreachable = true;
  console.log(`[api] can't reach ${url.split('?')[0]} (${why}). On a phone: is the API up, and does the PC's firewall allow TCP 5080 on this network? See docs/mobile.md §6.`);
}

/**
 * One HTTP exchange, body included, under a timeout. A caller's `signal` still cancels it (the AbortError
 * propagates as-is); our own timeout and transport failures become `ApiError(0, 'network_error')`.
 */
async function exchange(url: string, init: RequestInit, signal?: AbortSignal, timeoutMs = DEFAULT_TIMEOUT_MS) {
  if (signal?.aborted) throw Object.assign(new Error('Aborted'), { name: 'AbortError' });
  const controller = new AbortController();
  let timedOut = false;
  const timer = setTimeout(() => {
    timedOut = true;
    controller.abort();
  }, timeoutMs);
  const onCallerAbort = () => controller.abort();
  signal?.addEventListener('abort', onCallerAbort);
  try {
    const res = await fetch(url, { ...init, signal: controller.signal });
    // Always read the body (drains 202/204 too, or browsers report the request as aborted).
    const text = await res.text().catch(() => '');
    return { res, text };
  } catch (e) {
    if (isAbort(e) && !timedOut) throw e; // the caller cancelled
    const why = timedOut ? `timeout after ${timeoutMs} ms` : (e as Error)?.message;
    logUnreachable(url, why);
    throw new ApiError(0, 'network_error', null, why);
  } finally {
    clearTimeout(timer);
    signal?.removeEventListener('abort', onCallerAbort);
  }
}

function toApiError(res: Response, text: string): ApiError {
  let problem: ProblemDetails | null = null;
  try {
    problem = text ? (JSON.parse(text) as ProblemDetails) : null;
  } catch {
    problem = null;
  }
  if (problem && typeof problem !== 'object') problem = null;
  let code = typeof problem?.code === 'string' && problem.code ? problem.code : `http_${res.status}`;
  // ASP.NET model validation (ValidationProblemDetails) carries `errors` and at best a generic code.
  if (res.status === 400 && problem?.errors && (code === 'malformed_request' || code === 'http_400')) code = 'validation_failed';
  const header = res.headers.get('Retry-After');
  if (header && /^\d+$/.test(header.trim())) {
    problem ??= { type: '', title: '', status: res.status, code, traceId: '' };
    if (typeof problem.retryAfterSeconds !== 'number') problem.retryAfterSeconds = Number(header.trim());
  }
  return new ApiError(res.status, code, problem);
}

export async function request<T>(method: string, path: string, opts: RequestOptions = {}): Promise<T> {
  const url = buildUrl(path, opts.query);
  const send = async () => {
    const headers: Record<string, string> = { Accept: 'application/json' };
    if (opts.body !== undefined) headers['Content-Type'] = 'application/json';
    if (opts.idempotencyKey) headers['Idempotency-Key'] = opts.idempotencyKey;
    let token: string | null = null;
    if (opts.auth !== false) {
      token = await auth.accessToken();
      headers.Authorization = `Bearer ${token}`;
    }
    const result = await exchange(
      url,
      { method, headers, body: opts.body !== undefined ? JSON.stringify(opts.body) : undefined },
      opts.signal,
      opts.timeoutMs,
    );
    return { ...result, token };
  };

  const first = await send();
  let { res, text } = first;
  if (res.status === 401 && opts.auth !== false) {
    // Another request may already have rotated the tokens; otherwise rotate now. Transient refresh problems
    // throw their own (accurate) error instead of a misleading 401.
    if (!tokens || tokens.accessToken === first.token) await refreshOnce();
    ({ res, text } = await send());
  }

  if (res.ok) {
    if (res.status === 204 || res.status === 202 || !text) return undefined as T;
    return JSON.parse(text) as T;
  }
  throw toApiError(res, text);
}

export const http = {
  get: <T>(path: string, opts?: RequestOptions) => request<T>('GET', path, opts),
  post: <T>(path: string, body?: unknown, opts?: RequestOptions) => request<T>('POST', path, { ...opts, body }),
  put: <T>(path: string, body?: unknown, opts?: RequestOptions) => request<T>('PUT', path, { ...opts, body }),
  patch: <T>(path: string, body?: unknown, opts?: RequestOptions) => request<T>('PATCH', path, { ...opts, body }),
  delete: <T>(path: string, opts?: RequestOptions) => request<T>('DELETE', path, opts),
};
