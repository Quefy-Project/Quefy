import { View, type StyleProp, type ViewStyle } from 'react-native';

import { formatDuration } from '@/lib/format';
import { t } from '@/i18n';

import { Text } from './Text';

/** Thin determinate bar (content layer). */
export function ProgressBar({
  value,
  color,
  track,
  height = 4,
  thumb,
  style,
}: {
  value: number;
  color: string;
  track: string;
  height?: number;
  /** A knob at the playhead (media scrubber look). */
  thumb?: boolean;
  style?: StyleProp<ViewStyle>;
}) {
  const pct = Math.max(0, Math.min(1, Number.isFinite(value) ? value : 0));
  if (thumb) {
    const knob = height * 2 + 2;
    return (
      <View
        accessibilityRole="progressbar"
        accessibilityValue={{ min: 0, max: 100, now: Math.round(pct * 100) }}
        style={[{ height: knob, justifyContent: 'center', paddingHorizontal: knob / 2 }, style]}>
        <View style={{ height, borderRadius: height / 2, backgroundColor: track }}>
          <View style={{ width: `${pct * 100}%`, height: '100%', borderRadius: height / 2, backgroundColor: color }} />
          <View style={{ position: 'absolute', left: `${pct * 100}%`, top: (height - knob) / 2, marginLeft: -knob / 2, width: knob, height: knob, borderRadius: knob / 2, backgroundColor: color }} />
        </View>
      </View>
    );
  }
  return (
    <View
      accessibilityRole="progressbar"
      accessibilityValue={{ min: 0, max: 100, now: Math.round(pct * 100) }}
      style={[{ height, borderRadius: height / 2, backgroundColor: track, overflow: 'hidden' }, style]}>
      <View style={{ width: `${pct * 100}%`, height: '100%', borderRadius: height / 2, backgroundColor: color }} />
    </View>
  );
}

/** Progress with elapsed / remaining time, like the system media controls. */
export function TimeProgress({
  positionMs,
  durationMs,
  color,
  track,
  textColor,
}: {
  positionMs: number;
  durationMs: number;
  color: string;
  track: string;
  textColor: string;
}) {
  const remaining = Math.max(0, durationMs - positionMs);
  return (
    <View style={{ gap: 2 }}>
      <ProgressBar value={durationMs ? positionMs / durationMs : 0} color={color} track={track} height={5} thumb />
      <View style={{ flexDirection: 'row', justifyContent: 'space-between', paddingHorizontal: 1 }}>
        <Text
          variant="caption1"
          tone="inherit"
          style={{ color: textColor, fontVariant: ['tabular-nums'], fontWeight: '600' }}
          accessibilityLabel={`${t('np.elapsed')} ${formatDuration(positionMs)}`}>
          {formatDuration(positionMs)}
        </Text>
        <Text
          variant="caption1"
          tone="inherit"
          style={{ color: textColor, fontVariant: ['tabular-nums'], fontWeight: '600' }}
          accessibilityLabel={`${t('np.remaining')} ${formatDuration(remaining)}`}>
          -{formatDuration(remaining)}
        </Text>
      </View>
    </View>
  );
}
