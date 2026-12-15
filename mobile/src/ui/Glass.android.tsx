import type { PropsWithChildren } from 'react';
import { StyleSheet, View, type StyleProp, type ViewStyle } from 'react-native';

import { useTheme } from '@/theme/theme';

import type { GlassProps } from './Glass';

export type { GlassProps } from './Glass';

/**
 * Android has no Liquid Glass and expo-blur can't blur live content in Expo Go, so the control layer becomes a
 * Material surface: frosted translucency over posters and artwork (`scheme`/`clear`), an opaque raised surface for
 * app chrome (tab bar, mini player). Reduce Transparency / Increase Contrast always go opaque.
 */
export function Glass({ variant = 'regular', tint, scheme, style, children, interactive: _interactive, ...rest }: GlassProps) {
  const theme = useTheme();
  const { colors, contrast, reduceTransparency } = theme;
  const dark = scheme ? scheme === 'dark' : theme.dark;
  const opaque = reduceTransparency || contrast;

  let surface: ViewStyle;
  if (tint) {
    surface = { backgroundColor: tint as string };
  } else if (opaque) {
    surface = { backgroundColor: dark ? '#2C2C2E' : colors.bg3, borderWidth: contrast ? 1.5 : 0, borderColor: colors.label };
  } else if (variant === 'clear' || scheme) {
    // Over a poster or artwork: a frosted pane that keeps the colour underneath.
    surface = {
      backgroundColor: variant === 'clear' ? 'rgba(255,255,255,0.16)' : dark ? 'rgba(20,20,26,0.5)' : 'rgba(255,255,255,0.72)',
      borderWidth: StyleSheet.hairlineWidth,
      borderColor: dark ? 'rgba(255,255,255,0.22)' : 'rgba(0,0,0,0.08)',
    };
  } else {
    surface = {
      backgroundColor: dark ? '#2C2C2E' : '#FFFFFF',
      borderWidth: StyleSheet.hairlineWidth,
      borderColor: colors.separator,
      elevation: 6,
    };
  }

  return (
    <View style={[{ overflow: 'hidden' }, surface, style]} {...rest}>
      {children}
    </View>
  );
}

export function GlassGroup({ style, children }: PropsWithChildren<{ spacing?: number; style?: StyleProp<ViewStyle> }>) {
  return <View style={style}>{children}</View>;
}

export const hasLiquidGlass = false;
