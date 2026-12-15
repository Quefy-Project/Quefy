import { StyleSheet, View } from 'react-native';

import { t } from '@/i18n';
import { withAlpha } from '@/lib/color';
import { useTheme } from '@/theme/theme';

import { Icon } from './Icon';
import { Pressable } from './Pressable';
import { Text } from './Text';

/**
 * Up / down vote capsule. The selected side fills with its symbol and colour; tapping it again
 * clears the vote. Own songs show the score but can't be voted on.
 */
export function VoteControl({
  up,
  down,
  mine,
  onVote,
  disabled,
  size = 'regular',
}: {
  up: number;
  down: number;
  mine: 1 | -1 | 0;
  onVote: (value: 1 | -1 | 0) => void;
  disabled?: boolean;
  size?: 'regular' | 'large';
}) {
  const { colors } = useTheme();
  const h = size === 'large' ? 44 : 34;
  const glyph = size === 'large' ? 18 : 15;
  const upColor = mine === 1 ? colors.accent : colors.label2;
  const downColor = mine === -1 ? colors.orange : colors.label2;

  return (
    <View
      accessibilityLabel={t('item.votesA11y', { up, down })}
      style={{
        flexDirection: 'row',
        alignItems: 'center',
        height: h,
        borderRadius: h / 2,
        backgroundColor: mine === 1 ? withAlpha(colors.accent, 0.14) : mine === -1 ? withAlpha(colors.orange, 0.14) : colors.fill3,
        opacity: disabled ? 0.55 : 1,
      }}>
      <Pressable
        disabled={disabled}
        onPress={() => onVote(mine === 1 ? 0 : 1)}
        hitSlop={{ top: (44 - h) / 2, bottom: (44 - h) / 2 }}
        accessibilityRole="button"
        accessibilityLabel={mine === 1 ? t('item.clearVote') : t('item.upvote')}
        accessibilityState={{ selected: mine === 1, disabled }}
        style={({ pressed }) => ({
          flexDirection: 'row',
          alignItems: 'center',
          gap: 5,
          height: h,
          paddingLeft: size === 'large' ? 16 : 11,
          paddingRight: size === 'large' ? 12 : 8,
          opacity: pressed ? 0.6 : 1,
        })}>
        <Icon name={mine === 1 ? 'hand.thumbsup.fill' : 'hand.thumbsup'} size={glyph} color={upColor} />
        <Text
          variant={size === 'large' ? 'headline' : 'subhead'}
          tone="inherit"
          style={{ color: upColor, fontWeight: '600', fontVariant: ['tabular-nums'], minWidth: 10 }}>
          {up - down}
        </Text>
      </Pressable>
      <View style={{ width: StyleSheet.hairlineWidth, height: h * 0.5, backgroundColor: colors.separator }} />
      <Pressable
        disabled={disabled}
        onPress={() => onVote(mine === -1 ? 0 : -1)}
        hitSlop={{ top: (44 - h) / 2, bottom: (44 - h) / 2 }}
        accessibilityRole="button"
        accessibilityLabel={mine === -1 ? t('item.clearVote') : t('item.downvote')}
        accessibilityState={{ selected: mine === -1, disabled }}
        style={({ pressed }) => ({
          height: h,
          paddingLeft: size === 'large' ? 12 : 8,
          paddingRight: size === 'large' ? 16 : 11,
          justifyContent: 'center',
          opacity: pressed ? 0.6 : 1,
        })}>
        <Icon name={mine === -1 ? 'hand.thumbsdown.fill' : 'hand.thumbsdown'} size={glyph} color={downColor} />
      </Pressable>
    </View>
  );
}
