/** 3:07 · 1:02:45 */
export function formatDuration(ms: number): string {
  const total = Math.max(0, Math.round(ms / 1000));
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  const ss = String(s).padStart(2, '0');
  return h > 0 ? `${h}:${String(m).padStart(2, '0')}:${ss}` : `${m}:${ss}`;
}

export function minutesSince(iso: string, now = Date.now()): number {
  return Math.max(0, Math.floor((now - Date.parse(iso)) / 60000));
}

export function initials(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) return '?';
  const first = Array.from(parts[0])[0] ?? '';
  const second = parts.length > 1 ? (Array.from(parts[parts.length - 1])[0] ?? '') : '';
  return (first + second).toUpperCase();
}

/** Room and pairing codes: 6 characters from a 31-symbol alphabet (no 0/O/1/I/L). */
export const CODE_LENGTH = 6;
export const CODE_ALPHABET = '23456789ABCDEFGHJKMNPQRSTUVWXYZ';
export const normalizeCode = (raw: string) =>
  Array.from(raw.toUpperCase())
    .filter((c) => CODE_ALPHABET.includes(c))
    .join('')
    .slice(0, CODE_LENGTH);

/** Accepts a bare code, `quefy://join/CODE`, or `https://host/join/CODE`. */
export function parseInviteCode(data: string): string | null {
  const trimmed = data.trim();
  const fromUrl = /\/join\/([A-Za-z0-9]{4,12})(?:[/?#]|$)/.exec(trimmed);
  const candidate = fromUrl ? fromUrl[1] : trimmed;
  const code = normalizeCode(candidate);
  return code.length === CODE_LENGTH && candidate.length === CODE_LENGTH ? code : null;
}
