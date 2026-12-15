import { View } from 'react-native';

import { initials } from '@/lib/format';
import { useTheme } from '@/theme/theme';

import { Icon } from './Icon';
import { Text } from './Text';

export interface AvatarProps {
  name: string;
  color: string;
  size?: number;
  online?: boolean;
  /** The Quefy DJ uses a symbol instead of initials. */
  dj?: boolean;
}

export function Avatar({ name, color, size = 32, online, dj }: AvatarProps) {
  const { colors } = useTheme();
  const fontSize = Math.max(10, Math.round(size * 0.4));
  return (
    <View style={{ width: size, height: size }} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
      <View
        style={{
          width: size,
          height: size,
          borderRadius: size / 2,
          backgroundColor: color,
          alignItems: 'center',
          justifyContent: 'center',
        }}>
        {dj ? (
          <Icon name="wand.and.sparkles" size={Math.round(size * 0.5)} color="#FFFFFF" />
        ) : (
          <Text
            tone="white"
            allowFontScaling={false}
            style={{ fontSize, lineHeight: Math.round(fontSize * 1.2), fontWeight: '700' }}>
            {initials(name)}
          </Text>
        )}
      </View>
      {online !== undefined && (
        <View
          style={{
            position: 'absolute',
            right: -1,
            bottom: -1,
            width: Math.max(10, size * 0.3),
            height: Math.max(10, size * 0.3),
            borderRadius: 99,
            backgroundColor: online ? colors.green : colors.gray,
            borderWidth: 2,
            borderColor: colors.grouped2,
          }}
        />
      )}
    </View>
  );
}

/** Overlapping avatars (voters). */
export function AvatarStack({ people, size = 26, max = 5 }: { people: { id: string; name: string; color: string }[]; size?: number; max?: number }) {
  const { colors } = useTheme();
  const shown = people.slice(0, max);
  const extra = people.length - shown.length;
  return (
    <View style={{ flexDirection: 'row', alignItems: 'center' }}>
      {shown.map((p, i) => (
        <View
          key={p.id}
          style={{ marginLeft: i === 0 ? 0 : -size * 0.3, borderRadius: size, borderWidth: 2, borderColor: colors.grouped2 }}>
          <Avatar name={p.name} color={p.color} size={size} />
        </View>
      ))}
      {extra > 0 && (
        <Text variant="footnote" tone="secondary" style={{ marginLeft: 6 }}>
          +{extra}
        </Text>
      )}
    </View>
  );
}
