import { Image } from 'expo-image';
import { LinearGradient } from 'expo-linear-gradient';
import { View, type StyleProp, type ViewStyle } from 'react-native';

import { artworkGradient } from '@/lib/color';
import { useTheme } from '@/theme/theme';

import { Icon } from './Icon';

export interface ArtworkProps {
  uri?: string | null;
  size: number;
  /** Corner radius; inside a rounded container use (parent radius − padding). */
  radius?: number;
  color?: string | null;
  style?: StyleProp<ViewStyle>;
  /** Soft drop shadow for hero artwork. */
  elevated?: boolean;
}

/** Album artwork with a placeholder tinted by the track colour; scaled, never stretched. */
export function Artwork({ uri, size, radius, color, style, elevated }: ArtworkProps) {
  const { colors, dark } = useTheme();
  const r = radius ?? Math.max(6, Math.round(size * 0.12));
  const [a, b] = artworkGradient(color);
  return (
    <View
      style={[
        {
          width: size,
          height: size,
          borderRadius: r,
          backgroundColor: colors.fill3,
        },
        elevated && {
          shadowColor: '#000',
          shadowOpacity: dark ? 0.5 : 0.28,
          shadowRadius: size * 0.12,
          shadowOffset: { width: 0, height: size * 0.06 },
        },
        style,
      ]}>
      <View style={{ flex: 1, borderRadius: r, overflow: 'hidden' }}>
        <LinearGradient colors={[a, b]} style={{ position: 'absolute', top: 0, left: 0, right: 0, bottom: 0 }} />
        <View style={{ position: 'absolute', top: 0, left: 0, right: 0, bottom: 0, alignItems: 'center', justifyContent: 'center' }}>
          <Icon name="music.note" size={Math.round(size * 0.38)} color="rgba(255,255,255,0.7)" />
        </View>
        {uri ? (
          <Image
            source={{ uri }}
            style={{ width: size, height: size }}
            contentFit="cover"
            transition={180}
            cachePolicy="memory-disk"
            accessibilityIgnoresInvertColors
          />
        ) : null}
        {/* hairline edge so light artwork doesn't bleed into a light background */}
        <View
          pointerEvents="none"
          style={{
            position: 'absolute',
            top: 0,
            left: 0,
            right: 0,
            bottom: 0,
            borderRadius: r,
            borderWidth: 0.5,
            borderColor: dark ? 'rgba(255,255,255,0.12)' : 'rgba(0,0,0,0.08)',
          }}
        />
      </View>
    </View>
  );
}
