import { useQuery } from '@tanstack/react-query';
import { router } from 'expo-router';
import { ActivityIndicator, StyleSheet, View } from 'react-native';

import { useRoomActions } from '@/realtime/actions';
import { api } from '@/api/endpoints';
import { t } from '@/i18n';
import { useRoomId } from '@/realtime/hooks';
import { useRoomStore } from '@/realtime/roomStore';
import { useTheme } from '@/theme/theme';
import { haptics } from '@/lib/haptics';
import { Icon } from '@/ui/Icon';
import { Pressable } from '@/ui/Pressable';
import { Artwork } from '@/ui/Artwork';
import { EmptyState } from '@/ui/EmptyState';
import { SheetScreen } from '@/ui/SheetHeader';
import { Text } from '@/ui/Text';

export default function HistorySheet() {
  const roomId = useRoomId();
  const { colors } = useTheme();
  // Refetch whenever the current track changes.
  const currentId = useRoomStore((s) => s.playback?.current?.id ?? null);
  const actions = useRoomActions();
  const history = useQuery({ queryKey: ['history', roomId, currentId], queryFn: () => api.history(roomId, 50) });

  return (
    <SheetScreen header={{ title: t('history.title'), onClose: () => router.back() }}>
      {history.isLoading ? (
        <ActivityIndicator style={{ marginTop: 40 }} color={colors.label2} />
      ) : !history.data?.length ? (
        <EmptyState icon="clock.arrow.circlepath" title={t('history.title')} message={t('history.empty')} />
      ) : (
        <View style={{ marginHorizontal: 16, borderRadius: 26, backgroundColor: colors.grouped2, overflow: 'hidden', marginTop: 8 }}>
          {history.data.map((item, i) => {
            // speakerError: the speaker couldn't find or play it, so nobody skipped it.
            const unavailable = item.endReason === 'speakerError';
            const skipped = unavailable || item.status === 'skipped' || (item.endReason?.startsWith('skipped') ?? false);
            return (
              <View key={item.id}>
                {i > 0 ? <View style={{ height: StyleSheet.hairlineWidth, backgroundColor: colors.separator, marginLeft: 76 }} /> : null}
                <View style={{ flexDirection: 'row', alignItems: 'center', gap: 12, paddingHorizontal: 14, paddingVertical: 9 }}>
                  <Artwork uri={item.track.artworkSmallUrl ?? item.track.artworkUrl} color={item.track.artworkColor} size={48} radius={9} />
                  <View style={{ flex: 1 }}>
                    <Text variant="body" style={{ fontWeight: '500' }} numberOfLines={1}>
                      {item.track.title}
                    </Text>
                    <Text variant="footnote" tone="secondary" numberOfLines={1}>
                      {item.track.artist} · {item.source === 'aiDj' ? t('queue.dj') : item.addedBy.displayName}
                    </Text>
                  </View>
                  {skipped ? (
                    <View style={{ paddingHorizontal: 8, height: 22, borderRadius: 11, justifyContent: 'center', backgroundColor: colors.fill3 }}>
                      <Text variant="caption1" tone="secondary" style={{ fontWeight: '600' }}>
                        {unavailable ? t('history.unavailable') : t('history.skipped')}
                      </Text>
                    </View>
                  ) : item.upvotes !== item.downvotes ? (
                    // Net votes, only when there were some ("+0" on every row was noise; "+-2" was a bug).
                    <Text
                      variant="footnote"
                      tone="inherit"
                      style={{ fontVariant: ['tabular-nums'], fontWeight: '600', color: item.upvotes > item.downvotes ? colors.green : colors.orange }}
                      accessibilityLabel={t('item.votesA11y', { up: item.upvotes, down: item.downvotes })}>
                      {item.upvotes > item.downvotes ? `+${item.upvotes - item.downvotes}` : `−${item.downvotes - item.upvotes}`}
                    </Text>
                  ) : null}
                  <Pressable
                    onPress={() => {
                      haptics.selection();
                      actions.add(item.track);
                    }}
                    hitSlop={8}
                    accessibilityRole="button"
                    accessibilityLabel={t('history.replay')}
                    style={({ pressed }) => ({ width: 36, height: 36, borderRadius: 18, backgroundColor: colors.fill3, alignItems: 'center', justifyContent: 'center', opacity: pressed ? 0.5 : 1 })}>
                    <Icon name="arrow.clockwise" size={15} color={colors.accent} weight="semibold" />
                  </Pressable>
                </View>
              </View>
            );
          })}
        </View>
      )}
    </SheetScreen>
  );
}
