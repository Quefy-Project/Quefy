import Ionicons from '@expo/vector-icons/Ionicons';
import type { SymbolWeight } from 'expo-symbols';
import { View, type ColorValue, type StyleProp, type ViewStyle } from 'react-native';

import { useTheme } from '@/theme/theme';

import { ICONS, type IconName } from './icons';

export interface IconProps {
  name: IconName;
  size?: number;
  color?: ColorValue;
  /** SF Symbol weight (iOS only). */
  weight?: SymbolWeight;
  style?: StyleProp<ViewStyle>;
  /** For screen readers; omit for decorative icons. */
  accessibilityLabel?: string;
}

/**
 * Android and web: Ionicons (the closest open glyph set to SF Symbols), sized to the same box. iOS draws SF
 * Symbols (Icon.ios.tsx): expo-symbols renders nothing for an SF name on Android.
 */
export function Icon({ name, size = 20, color, style, accessibilityLabel }: IconProps) {
  const { colors } = useTheme();
  return (
    <View
      style={[{ width: size, height: size, alignItems: 'center', justifyContent: 'center' }, style]}
      accessible={!!accessibilityLabel}
      accessibilityLabel={accessibilityLabel}
      importantForAccessibility={accessibilityLabel ? 'yes' : 'no-hide-descendants'}
      aria-hidden={!accessibilityLabel}>
      <Ionicons name={ICONS[name]} size={size} color={(color as string) ?? colors.label} />
    </View>
  );
}
