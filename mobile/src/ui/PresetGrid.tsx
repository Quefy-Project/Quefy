import { View } from 'react-native';

import { t } from '@/i18n';
import { withAlpha } from '@/lib/color';
import { haptics } from '@/lib/haptics';
import { PRESET_KEYS, presetLook } from '@/lib/vibes';
import { useTheme } from '@/theme/theme';

import { Icon } from './Icon';
import { Pressable } from './Pressable';
import type { IconName } from './icons';
import { Text } from './Text';

function Tile({
  icon,
  color,
  title,
  body,
  selected,
  onPress,
}: {
  icon: IconName;
  color: string;
  title: string;
  body?: string;
  selected: boolean;
  onPress: () => void;
}) {
  const { colors } = useTheme();
  return (
    <Pressable
      onPress={() => {
        haptics.selection();
        onPress();
      }}
      accessibilityRole="radio"
      accessibilityState={{ selected }}
      accessibilityLabel={body ? `${title}, ${body}` : title}
      style={({ pressed }) => ({
        flexBasis: '47%',
        flexGrow: 1,
        minHeight: 104,
        borderRadius: 22,
        padding: 14,
        gap: 4,
        backgroundColor: selected ? withAlpha(color, 0.16) : colors.grouped2,
        borderWidth: 2,
        borderColor: selected ? color : 'transparent',
        transform: [{ scale: pressed ? 0.97 : 1 }],
      })}>
      <View style={{ flexDirection: 'row', justifyContent: 'space-between', alignItems: 'flex-start' }}>
        <View style={{ width: 34, height: 34, borderRadius: 10, backgroundColor: color, alignItems: 'center', justifyContent: 'center' }}>
          <Icon name={icon} size={18} color="#FFFFFF" />
        </View>
        {selected ? <Icon name="checkmark.circle.fill" size={22} color={color} /> : null}
      </View>
      <Text variant="headline" style={{ marginTop: 8 }} numberOfLines={1}>
        {title}
      </Text>
      {body ? (
        <Text variant="footnote" tone="secondary" numberOfLines={2}>
          {body}
        </Text>
      ) : null}
    </Pressable>
  );
}

/**
 * Vibe presets as a two-column grid (content layer). `value`: a preset key, `null` (anything
 * goes) or `'custom'` (free-text description).
 */
export function PresetGrid({
  value,
  onChange,
  allowNone = true,
  allowCustom = true,
}: {
  value: string | null;
  onChange: (v: string | null) => void;
  allowNone?: boolean;
  allowCustom?: boolean;
}) {
  const { colors } = useTheme();
  return (
    <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 10 }}>
      {PRESET_KEYS.map((k) => {
        const look = presetLook(k, colors);
        return (
          <Tile
            key={k}
            icon={look.icon}
            color={look.color}
            title={t(`preset.${k}`)}
            body={t(`preset.${k}.d`)}
            selected={value === k}
            onPress={() => onChange(k)}
          />
        );
      })}
      {allowCustom ? (
        <Tile icon="text.bubble" color={colors.accent} title={t('host.custom')} selected={value === 'custom'} onPress={() => onChange('custom')} />
      ) : null}
      {allowNone ? (
        <Tile icon="music.note" color={colors.gray} title={t('host.noVibe')} selected={value === null} onPress={() => onChange(null)} />
      ) : null}
    </View>
  );
}
