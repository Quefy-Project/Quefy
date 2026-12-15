import { useState } from 'react';
import { ActivityIndicator, View } from 'react-native';
import Animated, { ZoomIn } from 'react-native-reanimated';

import type { CatalogTrackDto } from '@/api/types';
import type { AddResult } from '@/realtime/actions';
import { t } from '@/i18n';
import { formatDuration } from '@/lib/format';
import { useTheme } from '@/theme/theme';
import { Artwork } from '@/ui/Artwork';
import { Icon } from '@/ui/Icon';
import { Pressable } from '@/ui/Pressable';
import { Text } from '@/ui/Text';

/** A catalog result with an add button that morphs: + → spinner → ✓. */
export function TrackRow({
  track,
  inQueue,
  canAdd,
  onAdd,
  note,
}: {
  track: CatalogTrackDto;
  inQueue: boolean;
  canAdd: boolean;
  onAdd: (track: CatalogTrackDto) => Promise<AddResult>;
  /** DJ's reason, shown under the artist. */
  note?: string | null;
}) {
  const { colors, reduceMotion } = useTheme();
  const [state, setState] = useState<'idle' | 'adding' | 'added'>('idle');
  const done = inQueue || state === 'added';

  const add = async () => {
    if (state !== 'idle' || done || !canAdd) return;
    setState('adding');
    let result: Awaited<ReturnType<typeof onAdd>> = 'failed';
    try {
      result = await onAdd(track);
    } catch {
      /* the spinner must never hang */
    }
    setState(result === 'failed' ? 'idle' : 'added');
  };

  return (
    <Pressable
      onPress={add}
      disabled={!canAdd || done}
      accessibilityRole="button"
      accessibilityLabel={[track.title, track.artist, formatDuration(track.durationMs), track.explicit ? t('search.explicit') : null, note].filter(Boolean).join(', ')}
      accessibilityHint={done ? t('search.inQueue') : canAdd ? t('search.add') : t('search.cantAdd')}
      accessibilityState={{ disabled: !canAdd || done, busy: state === 'adding' }}
      style={({ pressed }) => ({
        flexDirection: 'row',
        alignItems: 'center',
        gap: 12,
        paddingHorizontal: 16,
        paddingVertical: 8,
        minHeight: 64,
        backgroundColor: pressed ? colors.fill4 : 'transparent',
      })}>
      <Artwork uri={track.artworkSmallUrl ?? track.artworkUrl} size={50} radius={9} />
      <View style={{ flex: 1, gap: 1 }}>
        <View style={{ flexDirection: 'row', alignItems: 'center', gap: 5 }}>
          <Text variant="body" style={{ flexShrink: 1, fontWeight: '500' }} numberOfLines={1}>
            {track.title}
          </Text>
          {track.explicit ? (
            <View style={{ width: 15, height: 15, borderRadius: 3, backgroundColor: colors.label3, alignItems: 'center', justifyContent: 'center' }} accessibilityLabel={t('search.explicit')}>
              <Text variant="caption2" tone="inherit" style={{ color: colors.bg, fontWeight: '800', fontSize: 9, lineHeight: 11 }}>
                E
              </Text>
            </View>
          ) : null}
        </View>
        <Text variant="subhead" tone="secondary" numberOfLines={1}>
          {track.artist} · {formatDuration(track.durationMs)}
        </Text>
        {note ? (
          <View style={{ flexDirection: 'row', gap: 5, alignItems: 'flex-start', marginTop: 2 }}>
            <Icon name="wand.and.sparkles" size={11} color={colors.purple} style={{ marginTop: 2 }} />
            <Text variant="caption1" tone="inherit" style={{ color: colors.purple, flex: 1 }} numberOfLines={2}>
              {note}
            </Text>
          </View>
        ) : null}
      </View>
      <View style={{ width: 36, height: 36, alignItems: 'center', justifyContent: 'center' }}>
        {state === 'adding' ? (
          <ActivityIndicator color={colors.accent} />
        ) : done ? (
          <Animated.View entering={reduceMotion ? undefined : ZoomIn.springify().damping(14)}>
            <Icon name="checkmark.circle.fill" size={30} color={state === 'added' ? colors.green : colors.label3} accessibilityLabel={t('search.inQueue')} />
          </Animated.View>
        ) : (
          <View style={{ width: 32, height: 32, borderRadius: 16, backgroundColor: canAdd ? colors.accent : colors.fill, alignItems: 'center', justifyContent: 'center' }}>
            <Icon name="plus" size={16} color="#FFFFFF" weight="bold" />
          </View>
        )}
      </View>
    </Pressable>
  );
}
