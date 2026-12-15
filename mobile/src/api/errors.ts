import { t, tMaybe } from '@/i18n';

import { ApiError } from './client';

const NO_PARAMS = { seconds: '', limit: '', maxMinutes: '' };

/** The last resort, with the real cause left in the Metro log so "Something went wrong" is never a dead end. */
function generic(e: unknown): string {
  if (__DEV__) console.warn('[errors] unmapped error', e instanceof ApiError ? `${e.status} ${e.code}` : e);
  return t('error.generic');
}

/** A localized, human sentence for any error thrown by the API client or the hubs. */
export function errorMessage(e: unknown): string {
  if (e instanceof ApiError) {
    const p: Record<string, unknown> = e.problem ?? {};
    const params = {
      seconds: e.retryAfterSeconds ?? (p.retryAfterSeconds as number | undefined) ?? '',
      limit: p.limit as number | undefined,
      count: p.limit as number | undefined, // plural forms ("1 song" / "3 songs")
      maxMinutes: p.maxMinutes as number | undefined,
    };
    const known = tMaybe(`error.${e.code}${params.seconds === '' ? '.soon' : ''}`, params) ?? tMaybe(`error.${e.code}`, params);
    if (known) return known;
    // Codes we have no sentence for: fall back on what the status says.
    if (e.status === 0) return t('error.network_error');
    if (e.status === 401) return t('error.unauthorized');
    if (e.status === 404) return t('error.not_found');
    if (e.status === 429) return t('error.rate_limited', params);
    if (e.status === 403) return t('error.forbidden');
    if (e.status === 409) return t('error.concurrency_conflict');
    if (e.status === 400 || e.status === 422) return t('error.validation_failed');
    if (e.status >= 500) return t('error.internal_error');
    return generic(e);
  }
  const msg = e instanceof Error ? e.message : String(e ?? '');
  // SignalR HubException messages end with the error code.
  const code = /([a-z_]+)\s*$/.exec(msg)?.[1];
  if (!code && /unauthorized/i.test(msg)) return t('error.unauthorized');
  if (code) {
    const known = tMaybe(`error.${code}`, NO_PARAMS);
    if (known) return known;
  }
  // Transport failures from the realtime hubs (WebSocket / negotiate / timeouts).
  if (/network|websocket|negotiat|failed to (start|fetch)|timeout|timed out|connection/i.test(msg)) return t('error.network_error');
  return generic(e);
}

/** Code of an ApiError or a hub error, if any. */
export function errorCode(e: unknown): string | null {
  if (e instanceof ApiError) return e.code;
  const msg = e instanceof Error ? e.message : '';
  return /([a-z_]+)\s*$/.exec(msg)?.[1] ?? null;
}
