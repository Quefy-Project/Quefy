import { BlurView } from 'expo-blur';
import { GlassContainer, GlassView, isLiquidGlassAvailable } from 'expo-glass-effect';
import type { PropsWithChildren } from 'react';
import { View, type ColorValue, type StyleProp, type ViewProps, type ViewStyle } from 'react-native';

import { useTheme } from '@/theme/theme';

export interface GlassProps extends ViewProps {
  /** `regular` is adaptive and right for nearly everything; `clear` only over bright media with a dim layer. */
  variant?: 'regular' | 'clear';
  /** Tinted glass, reserved for the one primary action. */
  tint?: ColorValue;
  /** Flexes and lights up under the finger (buttons). */
  interactive?: boolean;
  /** Force the glass appearance (e.g. always-dark poster screens). */
  scheme?: 'light' | 'dark';
  style?: StyleProp<ViewStyle>;
}

const liquid = isLiquidGlassAvailable();

/**
 * Liquid Glass for the control layer only (floating buttons, transport, toasts) — never for rows
 * or cards. iOS 26: the real material. Older iOS: a system chrome blur. Reduce Transparency: the
 * system material adapts by itself; the blur fallback becomes opaque.
 */
export function Glass({ variant = 'regular', tint, interactive, scheme, style, children, ...rest }: GlassProps) {
  const theme = useTheme();
  const { colors, reduceTransparency } = theme;
  const dark = scheme ? scheme === 'dark' : theme.dark;

  if (liquid) {
    return (
      <GlassView
        glassEffectStyle={variant}
        tintColor={tint}
        isInteractive={interactive}
        colorScheme={scheme ?? 'auto'}
        style={style}
        {...rest}>
        {children}
      </GlassView>
    );
  }

  if (reduceTransparency || tint) {
    return (
      <View style={[{ backgroundColor: (tint as string) ?? colors.bg3, overflow: 'hidden' }, style]} {...rest}>
        {children}
      </View>
    );
  }

  return (
    <BlurView
      intensity={90}
      tint={dark ? 'systemChromeMaterialDark' : 'systemChromeMaterialLight'}
      style={[{ overflow: 'hidden' }, style]}
      {...rest}>
      {children}
    </BlurView>
  );
}

/** Groups glass shapes so they blend and morph together (iOS 26). */
export function GlassGroup({ spacing = 12, style, children }: PropsWithChildren<{ spacing?: number; style?: StyleProp<ViewStyle> }>) {
  if (liquid) {
    return (
      <GlassContainer spacing={spacing} style={style}>
        {children}
      </GlassContainer>
    );
  }
  return <View style={style}>{children}</View>;
}

export const hasLiquidGlass = liquid;
