import type { PropsWithChildren } from 'react';
import { View, type StyleProp, type ViewStyle } from 'react-native';

import { useTheme } from '@/theme/theme';

import type { GlassProps } from './Glass';

export type { GlassProps } from './Glass';

/**
 * Web approximation of Liquid Glass: blur + saturation, a hairline specular edge and a soft
 * shadow. Real lensing is a shader and can't be done in CSS. Honours Reduce Transparency and
 * Increase Contrast by going opaque.
 */
export function Glass({ variant = 'regular', tint, scheme, style, children, interactive: _interactive, ...rest }: GlassProps) {
  const theme = useTheme();
  const { colors, contrast, reduceTransparency } = theme;
  const dark = scheme ? scheme === 'dark' : theme.dark;
  const opaque = reduceTransparency || contrast;

  const base = (opaque
    ? {
        backgroundColor: (tint as string) ?? (dark ? '#2C2C2E' : colors.bg3),
        boxShadow: contrast ? `inset 0 0 0 1.5px ${colors.label}` : '0 6px 24px rgba(0,0,0,0.12)',
      }
    : {
        backgroundColor: tint
          ? (tint as string)
          : variant === 'clear'
            ? dark
              ? 'rgba(40, 40, 44, 0.32)'
              : 'rgba(255, 255, 255, 0.28)'
            : dark
              ? 'rgba(36, 36, 40, 0.62)'
              : 'rgba(255, 255, 255, 0.66)',
        backdropFilter: 'blur(24px) saturate(180%)',
        boxShadow: dark
          ? '0 8px 32px rgba(0,0,0,0.42), inset 0 0.5px 0 rgba(255,255,255,0.22), inset 0 0 0 0.5px rgba(255,255,255,0.12)'
          : '0 8px 32px rgba(0,0,0,0.10), inset 0 1px 0 rgba(255,255,255,0.9), inset 0 0 0 0.5px rgba(255,255,255,0.55)',
      }) as unknown as ViewStyle;

  return (
    <View style={[{ overflow: 'hidden' }, base, style]} {...rest}>
      {children}
    </View>
  );
}

export function GlassGroup({ style, children }: PropsWithChildren<{ spacing?: number; style?: StyleProp<ViewStyle> }>) {
  return <View style={style}>{children}</View>;
}

export const hasLiquidGlass = false;
