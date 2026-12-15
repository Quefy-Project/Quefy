// Design tokens: Apple semantic colours (CSS variables set by ThemeProvider from src/theme/palette.ts,
// so light / dark / Increase Contrast all come from one place) and the iOS Dynamic Type scale.
const solid = (name) => `rgb(var(--c-${name}) / <alpha-value>)`;
const raw = (name) => `var(--c-${name})`;

/** @type {import('tailwindcss').Config} */
module.exports = {
  content: ['./src/**/*.{ts,tsx}'],
  presets: [require('nativewind/preset')],
  // Dark mode comes from the palette variables (ThemeProvider), not `dark:` variants. 'class' also
  // avoids NativeWind's web dev-mode error when it injects CSS after start-up.
  darkMode: 'class',
  theme: {
    colors: {
      transparent: 'transparent',
      current: 'currentColor',
      white: '#FFFFFF',
      black: '#000000',
      label: solid('label'),
      'label-2': raw('label-2'),
      'label-3': raw('label-3'),
      'label-4': raw('label-4'),
      bg: solid('bg'),
      'bg-2': solid('bg-2'),
      'bg-3': solid('bg-3'),
      grouped: solid('grouped'),
      'grouped-2': solid('grouped-2'),
      'grouped-3': solid('grouped-3'),
      fill: raw('fill'),
      'fill-2': raw('fill-2'),
      'fill-3': raw('fill-3'),
      'fill-4': raw('fill-4'),
      separator: raw('separator'),
      accent: solid('accent'),
      red: solid('red'),
      orange: solid('orange'),
      yellow: solid('yellow'),
      green: solid('green'),
      mint: solid('mint'),
      teal: solid('teal'),
      cyan: solid('cyan'),
      blue: solid('blue'),
      indigo: solid('indigo'),
      purple: solid('purple'),
      pink: solid('pink'),
      gray: solid('gray'),
    },
    extend: {
      fontSize: {
        'large-title': ['34px', { lineHeight: '41px' }],
        title1: ['28px', { lineHeight: '34px' }],
        title2: ['22px', { lineHeight: '28px' }],
        title3: ['20px', { lineHeight: '25px' }],
        headline: ['17px', { lineHeight: '22px' }],
        body: ['17px', { lineHeight: '22px' }],
        callout: ['16px', { lineHeight: '21px' }],
        subhead: ['15px', { lineHeight: '20px' }],
        footnote: ['13px', { lineHeight: '18px' }],
        caption1: ['12px', { lineHeight: '16px' }],
        caption2: ['11px', { lineHeight: '13px' }],
      },
      borderRadius: {
        card: '26px',
        tile: '20px',
        art: '12px',
      },
    },
  },
  plugins: [],
};
