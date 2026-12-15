import { SymbolView } from 'expo-symbols';

import { useTheme } from '@/theme/theme';

import type { IconProps } from './Icon';

export type { IconProps } from './Icon';

/** SF Symbol (iOS). Icon.tsx is the Ionicons version for Android and the web. */
export function Icon({ name, size = 20, color, weight = 'semibold', style, accessibilityLabel }: IconProps) {
  const { colors } = useTheme();
  return (
    <SymbolView
      name={name}
      size={size}
      weight={weight}
      tintColor={color ?? colors.label}
      resizeMode="scaleAspectFit"
      style={[{ width: size, height: size }, style]}
      accessible={!!accessibilityLabel}
      accessibilityLabel={accessibilityLabel}
    />
  );
}
