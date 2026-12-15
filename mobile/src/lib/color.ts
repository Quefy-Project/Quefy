/** Small colour helpers for artwork-tinted backgrounds (content layer). */
export type RGB = { r: number; g: number; b: number };

export function parseHex(hex: string | null | undefined): RGB | null {
  if (!hex) return null;
  const m = /^#?([0-9a-f]{6})$/i.exec(hex.trim()) ?? /^#?([0-9a-f]{3})$/i.exec(hex.trim());
  if (!m) return null;
  let h = m[1];
  if (h.length === 3) h = h.split('').map((c) => c + c).join('');
  const n = parseInt(h, 16);
  return { r: (n >> 16) & 255, g: (n >> 8) & 255, b: n & 255 };
}

export const toHex = ({ r, g, b }: RGB) =>
  '#' + [r, g, b].map((v) => Math.round(Math.min(255, Math.max(0, v))).toString(16).padStart(2, '0')).join('');

export const rgba = ({ r, g, b }: RGB, a: number) => `rgba(${Math.round(r)}, ${Math.round(g)}, ${Math.round(b)}, ${a})`;

export function mix(a: RGB, b: RGB, t: number): RGB {
  return { r: a.r + (b.r - a.r) * t, g: a.g + (b.g - a.g) * t, b: a.b + (b.b - a.b) * t };
}

/** Relative luminance (WCAG). */
export function luminance({ r, g, b }: RGB): number {
  const f = (v: number) => {
    const c = v / 255;
    return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  };
  return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b);
}

function toHsl({ r, g, b }: RGB) {
  const rn = r / 255, gn = g / 255, bn = b / 255;
  const max = Math.max(rn, gn, bn), min = Math.min(rn, gn, bn);
  const l = (max + min) / 2;
  let h = 0, s = 0;
  if (max !== min) {
    const d = max - min;
    s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
    h = max === rn ? (gn - bn) / d + (gn < bn ? 6 : 0) : max === gn ? (bn - rn) / d + 2 : (rn - gn) / d + 4;
    h /= 6;
  }
  return { h, s, l };
}

function fromHsl(h: number, s: number, l: number): RGB {
  const hue = (p: number, q: number, t: number) => {
    if (t < 0) t += 1;
    if (t > 1) t -= 1;
    if (t < 1 / 6) return p + (q - p) * 6 * t;
    if (t < 1 / 2) return q;
    if (t < 2 / 3) return p + (q - p) * (2 / 3 - t) * 6;
    return p;
  };
  if (s === 0) return { r: l * 255, g: l * 255, b: l * 255 };
  const q = l < 0.5 ? l * (1 + s) : l + s - l * s;
  const p = 2 * l - q;
  return { r: hue(p, q, h + 1 / 3) * 255, g: hue(p, q, h) * 255, b: hue(p, q, h - 1 / 3) * 255 };
}

/** Rotate hue and set lightness/saturation, for building a mesh palette from one artwork colour. */
export function shade(c: RGB, { hueShift = 0, light, sat }: { hueShift?: number; light?: number; sat?: number }): RGB {
  const { h, s, l } = toHsl(c);
  return fromHsl((h + hueShift + 1) % 1, sat ?? s, light ?? l);
}

const FALLBACK: RGB = { r: 88, g: 86, b: 214 };

/**
 * A dark, saturated 3×3 mesh palette derived from the artwork colour, so white text stays legible
 * (≥ 4.5:1) over every point of the background.
 */
export function artworkMesh(hex: string | null | undefined): string[] {
  const base = parseHex(hex) ?? FALLBACK;
  const { s } = toHsl(base);
  const sat = Math.min(0.85, Math.max(0.35, s));
  const c = (hueShift: number, light: number) => toHex(shade(base, { hueShift, light, sat }));
  return [
    c(-0.04, 0.34), c(0, 0.3), c(0.05, 0.26),
    c(0.02, 0.24), c(-0.03, 0.2), c(0.06, 0.18),
    c(0.08, 0.14), c(0, 0.11), c(-0.05, 0.09),
  ];
}

/** Top → bottom gradient stops for the Now Playing hero card. */
export function artworkGradient(hex: string | null | undefined): [string, string, string] {
  const base = parseHex(hex) ?? FALLBACK;
  const { s } = toHsl(base);
  const sat = Math.min(0.8, Math.max(0.3, s));
  return [
    toHex(shade(base, { light: 0.36, sat })),
    toHex(shade(base, { hueShift: 0.03, light: 0.22, sat })),
    toHex(shade(base, { hueShift: 0.06, light: 0.13, sat })),
  ];
}

/** `rgb(r, g, b)` or `#rrggbb` → `rgba(r, g, b, a)`. */
export function withAlpha(color: string, a: number): string {
  const m = /^rgba?\((\d+),\s*(\d+),\s*(\d+)/i.exec(color);
  if (m) return `rgba(${m[1]}, ${m[2]}, ${m[3]}, ${a})`;
  const hex = parseHex(color);
  return hex ? rgba(hex, a) : color;
}

/**
 * Glyph/label colour that stays readable on a solid `background` (WCAG contrast): white on dark and
 * saturated hues, near-black on light ones (yellow, mint, green, orange swatches).
 */
export function readableOn(background: string, light = '#FFFFFF', dark = '#1C1C1E'): string {
  const c = parseHex(background) ?? (/^rgba?\((\d+),\s*(\d+),\s*(\d+)/i.exec(background)?.slice(1, 4).map(Number) as number[] | undefined)?.reduce(
    (acc, v, i) => ({ ...acc, [['r', 'g', 'b'][i]]: v }),
    { r: 0, g: 0, b: 0 } as RGB,
  );
  if (!c) return light;
  const l = luminance(c);
  // Contrast against white vs. against near-black; prefer white unless dark is clearly better.
  const vsWhite = 1.05 / (l + 0.05);
  const vsDark = (l + 0.05) / 0.0613;
  return vsWhite >= 3 || vsWhite >= vsDark ? light : dark;
}
