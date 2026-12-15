import Constants from 'expo-constants';
import { Platform } from 'react-native';

const API_PORT = 5080;

/**
 * Where the Quefy API lives:
 * 1. `EXPO_PUBLIC_API_URL` (e.g. the https tunnel);
 * 2. on web, the page's own origin (the API serves the web build), except in `expo start --web` dev;
 * 3. in Expo Go, the dev machine's LAN host taken from the Metro host URI.
 */
function resolveApiBase(): string {
  const fromEnv = process.env.EXPO_PUBLIC_API_URL?.trim();
  if (fromEnv) return fromEnv.replace(/\/+$/, '');

  if (Platform.OS === 'web' && typeof window !== 'undefined') {
    const { protocol, hostname, port, origin } = window.location;
    // Metro dev server (8081) → talk to the API on the same host.
    if (port === '8081' || port === '19006') return `${protocol}//${hostname}:${API_PORT}`;
    return origin;
  }

  const hostUri = Constants.expoConfig?.hostUri ?? Constants.linkingUri ?? '';
  const host = hostUri.replace(/^[a-z]+:\/\//i, '').split('/')[0]?.split(':')[0];
  if (host && !host.endsWith('.exp.direct')) return `http://${host}:${API_PORT}`;
  return `http://localhost:${API_PORT}`;
}

export const API_BASE = resolveApiBase();
export const API_V1 = `${API_BASE}/api/v1`;

/** Absolute URL for API-relative paths such as `/api/v1/catalog/tracks/deezer:1/preview`. */
export const apiUrl = (path: string) => (/^https?:/i.test(path) ? path : `${API_BASE}${path}`);
