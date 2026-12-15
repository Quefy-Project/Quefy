import { vars } from 'nativewind';
import { createContext, useContext, useEffect, useMemo, useState, type PropsWithChildren } from 'react';
import { AccessibilityInfo, Platform, useColorScheme, View } from 'react-native';

import { paletteToColors, paletteToVars, palettes, type ThemeColors } from './palette';

export interface Theme {
  dark: boolean;
  colors: ThemeColors;
  /** Increase Contrast (iOS "Darker System Colors" / CSS prefers-contrast: more). */
  contrast: boolean;
  /** Reduce Transparency: custom glass falls back to opaque fills. */
  reduceTransparency: boolean;
  reduceMotion: boolean;
}

const ThemeContext = createContext<Theme | null>(null);

function useWebMedia(query: string) {
  const [matches, setMatches] = useState(
    () => Platform.OS === 'web' && typeof window !== 'undefined' && !!window.matchMedia?.(query).matches,
  );
  useEffect(() => {
    if (Platform.OS !== 'web' || typeof window === 'undefined' || !window.matchMedia) return;
    const mq = window.matchMedia(query);
    const onChange = () => setMatches(mq.matches);
    mq.addEventListener?.('change', onChange);
    return () => mq.removeEventListener?.('change', onChange);
  }, [query]);
  return matches;
}

/** The boolean accessibility events this theme follows (RN 0.88 no longer exports `AccessibilityChangeEventName`). */
type A11yEvent = 'darkerSystemColorsChanged' | 'reduceTransparencyChanged' | 'reduceMotionChanged';

function useA11ySetting(read: () => Promise<boolean>, event: A11yEvent) {
  const [value, setValue] = useState(false);
  useEffect(() => {
    if (Platform.OS === 'web') return;
    let alive = true;
    read()
      .then((v) => alive && setValue(v))
      .catch(() => undefined);
    const sub = AccessibilityInfo.addEventListener(event, (v: boolean) => setValue(v));
    return () => {
      alive = false;
      sub.remove();
    };
  }, [read, event]);
  return value;
}

const readContrast = () =>
  Platform.OS === 'ios' ? AccessibilityInfo.isDarkerSystemColorsEnabled() : Promise.resolve(false);
const readTransparency = () =>
  Platform.OS === 'ios' ? AccessibilityInfo.isReduceTransparencyEnabled() : Promise.resolve(false);
const readMotion = () => AccessibilityInfo.isReduceMotionEnabled();

export function ThemeProvider({ children }: PropsWithChildren) {
  const scheme = useColorScheme();
  const dark = scheme === 'dark';

  const nativeContrast = useA11ySetting(readContrast, 'darkerSystemColorsChanged');
  const nativeTransparency = useA11ySetting(readTransparency, 'reduceTransparencyChanged');
  const nativeMotion = useA11ySetting(readMotion, 'reduceMotionChanged');
  const webContrast = useWebMedia('(prefers-contrast: more)');
  const webTransparency = useWebMedia('(prefers-reduced-transparency: reduce)');
  const webMotion = useWebMedia('(prefers-reduced-motion: reduce)');

  const contrast = nativeContrast || webContrast;
  const reduceTransparency = nativeTransparency || webTransparency;
  const reduceMotion = nativeMotion || webMotion;

  const palette = contrast
    ? dark
      ? palettes.darkContrast
      : palettes.lightContrast
    : dark
      ? palettes.dark
      : palettes.light;

  const cssVars = useMemo(() => paletteToVars(palette), [palette]);
  const theme = useMemo<Theme>(
    () => ({ dark, colors: paletteToColors(palette), contrast, reduceTransparency, reduceMotion }),
    [dark, palette, contrast, reduceTransparency, reduceMotion],
  );

  // On web, sheets are portalled to <body>, outside the root view: put the variables on <body> too.
  // (Not on <html>: NativeWind watches its attributes for its own colour-scheme handling.)
  useEffect(() => {
    if (Platform.OS !== 'web' || typeof document === 'undefined') return;
    const body = document.body;
    for (const [k, v] of Object.entries(cssVars)) body.style.setProperty(k, v);
    body.style.colorScheme = dark ? 'dark' : 'light';
    body.style.backgroundColor = theme.colors.bg;
    document.querySelector('meta[name="theme-color"]')?.setAttribute('content', theme.colors.bg);
  }, [cssVars, dark, theme.colors.bg]);

  const rootStyle = useMemo(() => vars(cssVars), [cssVars]);

  return (
    <ThemeContext.Provider value={theme}>
      <View style={[{ flex: 1, backgroundColor: theme.colors.bg }, rootStyle]}>{children}</View>
    </ThemeContext.Provider>
  );
}

export function useTheme(): Theme {
  const theme = useContext(ThemeContext);
  if (!theme) throw new Error('useTheme must be used inside ThemeProvider');
  return theme;
}
