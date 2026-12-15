/**
 * Apple semantic colours (iOS 26 reference values), defined by role, with light, dark and
 * Increase Contrast variants. ThemeProvider turns the active palette into CSS variables that the
 * Tailwind tokens in tailwind.config.js read, and `useTheme().colors` exposes the same values for
 * props that need a plain colour (symbol tints, native header tints, gradients).
 */
export type Rgb = readonly [number, number, number];

export interface Palette {
  label: Rgb;
  label2: string;
  label3: string;
  label4: string;
  bg: Rgb;
  bg2: Rgb;
  bg3: Rgb;
  grouped: Rgb;
  grouped2: Rgb;
  grouped3: Rgb;
  fill: string;
  fill2: string;
  fill3: string;
  fill4: string;
  separator: string;
  accent: Rgb;
  red: Rgb;
  orange: Rgb;
  yellow: Rgb;
  green: Rgb;
  mint: Rgb;
  teal: Rgb;
  cyan: Rgb;
  blue: Rgb;
  indigo: Rgb;
  purple: Rgb;
  pink: Rgb;
  gray: Rgb;
}

const light: Palette = {
  label: [0, 0, 0],
  label2: 'rgba(60, 60, 67, 0.6)',
  label3: 'rgba(60, 60, 67, 0.3)',
  label4: 'rgba(60, 60, 67, 0.18)',
  bg: [255, 255, 255],
  bg2: [242, 242, 247],
  bg3: [255, 255, 255],
  grouped: [242, 242, 247],
  grouped2: [255, 255, 255],
  grouped3: [242, 242, 247],
  fill: 'rgba(120, 120, 128, 0.2)',
  fill2: 'rgba(120, 120, 128, 0.16)',
  fill3: 'rgba(118, 118, 128, 0.12)',
  fill4: 'rgba(116, 116, 128, 0.08)',
  separator: 'rgba(60, 60, 67, 0.29)',
  accent: [88, 86, 214],
  red: [255, 59, 48],
  orange: [255, 149, 0],
  yellow: [255, 204, 0],
  green: [52, 199, 89],
  mint: [0, 199, 190],
  teal: [48, 176, 199],
  cyan: [50, 173, 230],
  blue: [0, 122, 255],
  indigo: [88, 86, 214],
  purple: [175, 82, 222],
  pink: [255, 45, 85],
  gray: [142, 142, 147],
};

const dark: Palette = {
  label: [255, 255, 255],
  label2: 'rgba(235, 235, 245, 0.6)',
  label3: 'rgba(235, 235, 245, 0.3)',
  label4: 'rgba(235, 235, 245, 0.16)',
  bg: [0, 0, 0],
  bg2: [28, 28, 30],
  bg3: [44, 44, 46],
  grouped: [0, 0, 0],
  grouped2: [28, 28, 30],
  grouped3: [44, 44, 46],
  fill: 'rgba(120, 120, 128, 0.36)',
  fill2: 'rgba(120, 120, 128, 0.32)',
  fill3: 'rgba(118, 118, 128, 0.24)',
  fill4: 'rgba(118, 118, 128, 0.18)',
  separator: 'rgba(84, 84, 88, 0.65)',
  accent: [94, 92, 230],
  red: [255, 69, 58],
  orange: [255, 159, 10],
  yellow: [255, 214, 10],
  green: [48, 209, 88],
  mint: [99, 230, 226],
  teal: [64, 200, 224],
  cyan: [100, 210, 255],
  blue: [10, 132, 255],
  indigo: [94, 92, 230],
  purple: [191, 90, 242],
  pink: [255, 55, 95],
  gray: [142, 142, 147],
};

/** Increase Contrast: stronger secondary text, separators and accessible hue variants. */
const lightContrast: Palette = {
  ...light,
  label2: 'rgba(60, 60, 67, 0.8)',
  label3: 'rgba(60, 60, 67, 0.55)',
  label4: 'rgba(60, 60, 67, 0.36)',
  separator: 'rgba(60, 60, 67, 0.55)',
  fill: 'rgba(120, 120, 128, 0.32)',
  fill2: 'rgba(120, 120, 128, 0.26)',
  fill3: 'rgba(118, 118, 128, 0.22)',
  fill4: 'rgba(116, 116, 128, 0.16)',
  accent: [54, 52, 163],
  red: [215, 0, 21],
  orange: [201, 52, 0],
  yellow: [178, 80, 0],
  green: [36, 138, 61],
  mint: [12, 129, 123],
  teal: [0, 130, 153],
  cyan: [0, 113, 164],
  blue: [0, 64, 221],
  indigo: [54, 52, 163],
  purple: [137, 68, 171],
  pink: [211, 15, 69],
  gray: [108, 108, 112],
};

const darkContrast: Palette = {
  ...dark,
  label2: 'rgba(235, 235, 245, 0.8)',
  label3: 'rgba(235, 235, 245, 0.55)',
  label4: 'rgba(235, 235, 245, 0.32)',
  separator: 'rgba(120, 120, 128, 0.9)',
  fill: 'rgba(120, 120, 128, 0.5)',
  fill2: 'rgba(120, 120, 128, 0.44)',
  fill3: 'rgba(118, 118, 128, 0.38)',
  fill4: 'rgba(118, 118, 128, 0.3)',
  accent: [125, 122, 255],
  red: [255, 105, 97],
  orange: [255, 179, 64],
  yellow: [255, 212, 38],
  green: [48, 219, 91],
  mint: [102, 212, 207],
  teal: [93, 230, 255],
  cyan: [112, 215, 255],
  blue: [64, 156, 255],
  indigo: [125, 122, 255],
  purple: [218, 143, 255],
  pink: [255, 100, 130],
  gray: [174, 174, 178],
};

export const palettes = { light, dark, lightContrast, darkContrast } as const;

export const rgb = (c: Rgb, alpha = 1) =>
  alpha >= 1 ? `rgb(${c[0]}, ${c[1]}, ${c[2]})` : `rgba(${c[0]}, ${c[1]}, ${c[2]}, ${alpha})`;

const kebab: Record<keyof Palette, string> = {
  label: 'label',
  label2: 'label-2',
  label3: 'label-3',
  label4: 'label-4',
  bg: 'bg',
  bg2: 'bg-2',
  bg3: 'bg-3',
  grouped: 'grouped',
  grouped2: 'grouped-2',
  grouped3: 'grouped-3',
  fill: 'fill',
  fill2: 'fill-2',
  fill3: 'fill-3',
  fill4: 'fill-4',
  separator: 'separator',
  accent: 'accent',
  red: 'red',
  orange: 'orange',
  yellow: 'yellow',
  green: 'green',
  mint: 'mint',
  teal: 'teal',
  cyan: 'cyan',
  blue: 'blue',
  indigo: 'indigo',
  purple: 'purple',
  pink: 'pink',
  gray: 'gray',
};

/** CSS variables consumed by the Tailwind colour tokens. Solid colours are "r g b" triplets. */
export function paletteToVars(p: Palette): Record<string, string> {
  const out: Record<string, string> = {};
  for (const key of Object.keys(kebab) as (keyof Palette)[]) {
    const value = p[key];
    out[`--c-${kebab[key]}`] = typeof value === 'string' ? value : `${value[0]} ${value[1]} ${value[2]}`;
  }
  return out;
}

/** Plain colour strings for props (tintColor, gradients, native header options). */
export function paletteToColors(p: Palette) {
  return {
    label: rgb(p.label),
    label2: p.label2,
    label3: p.label3,
    label4: p.label4,
    bg: rgb(p.bg),
    bg2: rgb(p.bg2),
    bg3: rgb(p.bg3),
    grouped: rgb(p.grouped),
    grouped2: rgb(p.grouped2),
    grouped3: rgb(p.grouped3),
    fill: p.fill,
    fill2: p.fill2,
    fill3: p.fill3,
    fill4: p.fill4,
    separator: p.separator,
    accent: rgb(p.accent),
    red: rgb(p.red),
    orange: rgb(p.orange),
    yellow: rgb(p.yellow),
    green: rgb(p.green),
    mint: rgb(p.mint),
    teal: rgb(p.teal),
    cyan: rgb(p.cyan),
    blue: rgb(p.blue),
    indigo: rgb(p.indigo),
    purple: rgb(p.purple),
    pink: rgb(p.pink),
    gray: rgb(p.gray),
  };
}

export type ThemeColors = ReturnType<typeof paletteToColors>;

/** Avatar colours accepted by the API (system hues). */
export const AVATAR_COLORS = [
  '#FF3B30',
  '#FF9500',
  '#FFCC00',
  '#34C759',
  '#00C7BE',
  '#30B0C7',
  '#007AFF',
  '#5856D6',
  '#AF52DE',
  '#FF2D55',
] as const;
