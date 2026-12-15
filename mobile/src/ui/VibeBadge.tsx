import { View } from 'react-native';

import type { VibeVerdict } from '@/api/types';
import { t } from '@/i18n';
import { withAlpha } from '@/lib/color';
import { useTheme } from '@/theme/theme';

import { Icon } from './Icon';
import type { IconName } from './icons';
import { Text } from './Text';

const SYMBOL: Record<VibeVerdict, IconName> = {
  fits: 'checkmark.circle.fill',
  borderline: 'exclamationmark.triangle.fill',
  off: 'xmark.circle.fill',
  checking: 'sparkles',
  unknown: 'sparkles',
};

export function useVerdictColor(verdict: VibeVerdict) {
  const { colors } = useTheme();
  return verdict === 'fits' ? colors.green : verdict === 'borderline' ? colors.orange : verdict === 'off' ? colors.red : colors.gray;
}

/**
 * Vibe verdict as symbol + word (never colour alone). `onDark` for use over artwork colour.
 * `compact` shows only the symbol (with an accessibility label) for dense rows.
 */
export function VibeBadge({ verdict, compact, onDark }: { verdict: VibeVerdict; compact?: boolean; onDark?: boolean }) {
  const color = useVerdictColor(verdict);
  if (verdict === 'unknown') return null;
  const label = t(`verdict.${verdict}`);
  if (compact) return <Icon name={SYMBOL[verdict]} size={13} color={color} accessibilityLabel={label} />;
  return (
    <View
      accessible
      accessibilityLabel={label}
      style={{
        flexDirection: 'row',
        alignItems: 'center',
        gap: 4,
        paddingHorizontal: 8,
        height: 22,
        borderRadius: 11,
        alignSelf: 'flex-start',
        backgroundColor: onDark ? 'rgba(255,255,255,0.16)' : withAlpha(color, 0.15),
      }}>
      <Icon name={SYMBOL[verdict]} size={12} color={onDark ? '#FFFFFF' : color} />
      <Text variant="caption1" tone="inherit" style={{ color: onDark ? '#FFFFFF' : color, fontWeight: '600' }}>
        {label}
      </Text>
    </View>
  );
}
