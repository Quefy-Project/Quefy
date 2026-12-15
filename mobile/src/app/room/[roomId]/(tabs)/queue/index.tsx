import { Stack, router } from 'expo-router';
import { useState } from 'react';
import { Platform, RefreshControl, ScrollView, StyleSheet, View } from 'react-native';
import Animated, { FadeIn, LinearTransition } from 'react-native-reanimated';

import { api } from '@/api/endpoints';
import { NowPlayingHero } from '@/components/NowPlayingHero';
import { QueueRow } from '@/components/QueueRow';
import { ConnectionPill, QueueSkeleton, tabBottomPadding } from '@/components/RoomBits';
import { t } from '@/i18n';
import { useIsModerator, useRoomId } from '@/realtime/hooks';
import { useSession } from '@/session/session';
import { useRoomStore } from '@/realtime/roomStore';
import { useTheme } from '@/theme/theme';
import { Button, IconButton } from '@/ui/Button';
import { EmptyState } from '@/ui/EmptyState';
import { contentWidth, LargeTitle } from '@/ui/Screen';
import { Text } from '@/ui/Text';

function SectionTitle({ title, count, trailing }: { title: string; count?: number; trailing?: React.ReactNode }) {
  return (
    <View style={{ flexDirection: 'row', alignItems: 'center', paddingHorizontal: 16, marginTop: 30, marginBottom: 6, gap: 8 }}>
      <Text variant="title2" accessibilityRole="header">
        {title}
      </Text>
      {count ? (
        <Text variant="title2" tone="tertiary" style={{ fontWeight: '600' }}>
          {count}
        </Text>
      ) : null}
      <View style={{ flex: 1 }} />
      {trailing}
    </View>
  );
}

export default function QueueScreen() {
  const roomId = useRoomId();
  const { colors } = useTheme();
  const room = useRoomStore((s) => s.room);
  const queue = useRoomStore((s) => s.queue);
  const mod = useIsModerator();
  const playing = useRoomStore((s) => !!s.playback?.current);
  const [refreshing, setRefreshing] = useState(false);

  const items = queue?.items ?? [];
  const { user } = useSession();
  const awaiting = queue?.awaitingApproval ?? [];
  // Guests don't moderate, but they must see their own songs that the host still has to approve.
  const myHeld = mod ? [] : awaiting.filter((i) => i.addedBy.id === user?.id);
  const sep = <View style={{ height: StyleSheet.hairlineWidth, backgroundColor: colors.separator, marginLeft: 82 }} />;

  const refresh = async () => {
    setRefreshing(true);
    try {
      useRoomStore.getState().applySnapshot(await api.snapshot(roomId));
    } catch {
      /* the live connection will catch up */
    } finally {
      setRefreshing(false);
    }
  };

  const invite = () => router.push(`/room/${roomId}/invite`);

  return (
    <>
      <Stack.Screen options={{ title: room?.name ?? '' }} />
      {Platform.OS === 'ios' ? (
        <Stack.Toolbar placement="right">
          <Stack.Toolbar.Button icon="clock.arrow.circlepath" accessibilityLabel={t('queue.history')} onPress={() => router.push(`/room/${roomId}/history`)} />
          <Stack.Toolbar.Button icon="person.crop.circle.badge.plus" accessibilityLabel={t('queue.invite')} onPress={invite} />
        </Stack.Toolbar>
      ) : null}

      <ScrollView
        contentInsetAdjustmentBehavior="automatic"
        contentContainerStyle={{ paddingBottom: tabBottomPadding }}
        refreshControl={<RefreshControl refreshing={refreshing} onRefresh={refresh} tintColor={colors.label2} />}>
        <View style={contentWidth}>
          <LargeTitle
            title={room?.name ?? ' '}
            subtitle={t('tabs.queue')}
            trailing={
              <View style={{ flexDirection: 'row', gap: 8 }}>
                <IconButton icon="clock.arrow.circlepath" label={t('queue.history')} onPress={() => router.push(`/room/${roomId}/history`)} />
                <IconButton icon="person.crop.circle.badge.plus" label={t('queue.invite')} onPress={invite} />
              </View>
            }
          />
          <ConnectionPill />

          {!room || !queue ? (
            <QueueSkeleton />
          ) : (
            <Animated.View entering={FadeIn.duration(220)}>
              <NowPlayingHero roomId={roomId} />

              {mod && awaiting.length > 0 ? (
                <View>
                  <SectionTitle title={t('queue.needsApproval')} count={awaiting.length} />
                  <Text variant="footnote" tone="secondary" style={{ marginHorizontal: 16, marginBottom: 4 }}>
                    {t('queue.approvalFooter')}
                  </Text>
                  {awaiting.map((item, i) => (
                    <View key={item.id}>
                      {i > 0 ? sep : null}
                      <QueueRow item={item} roomId={roomId} position={item.position ?? i + 1} approval />
                    </View>
                  ))}
                </View>
              ) : null}

              {myHeld.length > 0 ? (
                <View>
                  <SectionTitle title={t('queue.yourHeld')} count={myHeld.length} />
                  <Text variant="footnote" tone="secondary" style={{ marginHorizontal: 16, marginBottom: 4 }}>
                    {t('queue.yourHeldFooter')}
                  </Text>
                  {myHeld.map((item, i) => (
                    <View key={item.id}>
                      {i > 0 ? sep : null}
                      <QueueRow item={item} roomId={roomId} position={0} held />
                    </View>
                  ))}
                </View>
              ) : null}

              {/* Nothing playing and nothing queued: the hero card already says what to do (no second "Find a Song"). */}
              {items.length > 0 || playing ? <SectionTitle title={t('queue.upNext')} count={items.length || undefined} /> : null}
              {items.length === 0 ? (
                playing ? (
                  <EmptyState
                    icon="music.note.list"
                    title={t('queue.emptyTitle')}
                    message={t(room.settings.autoFill ? 'queue.emptyBodyDj' : 'queue.emptyBody')}
                    action={{ title: t('queue.emptyAction'), icon: 'magnifyingglass', onPress: () => router.navigate(`/room/${roomId}/search`) }}
                  />
                ) : null
              ) : (
                items.map((item, i) => (
                  <Animated.View key={item.id} layout={Platform.OS === 'web' ? undefined : LinearTransition.springify().damping(20)}>
                    {i > 0 ? sep : null}
                    <QueueRow item={item} roomId={roomId} position={item.position ?? i + 1} />
                  </Animated.View>
                ))
              )}

              {items.length > 0 ? (
                <View style={{ alignItems: 'center', marginTop: 24 }}>
                  <Button title={t('queue.invite')} icon="person.crop.circle.badge.plus" variant="tinted" size="small" onPress={invite} style={{ alignSelf: 'center' }} />
                </View>
              ) : null}
            </Animated.View>
          )}
        </View>
      </ScrollView>
    </>
  );
}
