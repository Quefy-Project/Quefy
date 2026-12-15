import { router } from 'expo-router';
import { Platform, ScrollView, View, useWindowDimensions } from 'react-native';
import Animated, { useAnimatedStyle, withSpring } from 'react-native-reanimated';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { t } from '@/i18n';
import { artworkMesh } from '@/lib/color';
import { useRoomActions } from '@/realtime/actions';
import { useIsModerator, usePlaybackPosition } from '@/realtime/hooks';
import { useRoomStore } from '@/realtime/roomStore';
import { useSession } from '@/session/session';
import { useTheme } from '@/theme/theme';
import { Artwork } from '@/ui/Artwork';
import { Avatar } from '@/ui/Avatar';
import { Glass, GlassGroup } from '@/ui/Glass';
import { Icon } from '@/ui/Icon';
import { Pressable } from '@/ui/Pressable';
import type { IconName } from '@/ui/icons';
import { Mesh } from '@/ui/Mesh';
import { ProgressBar, TimeProgress } from '@/ui/Progress';
import { Text } from '@/ui/Text';
import { SystemBars } from '@/ui/SystemBars';
import { VibeBadge } from '@/ui/VibeBadge';

const W2 = 'rgba(255,255,255,0.72)';
const W3 = 'rgba(255,255,255,0.5)';

function Transport({ icon, label, onPress, size }: { icon: IconName; label: string; onPress: () => void; size: number }) {
  return (
    <Pressable onPress={onPress} accessibilityRole="button" accessibilityLabel={label} style={({ pressed }) => ({ transform: [{ scale: pressed ? 0.92 : 1 }] })}>
      <Glass variant="clear" interactive scheme="dark" style={{ width: size, height: size, borderRadius: size / 2, alignItems: 'center', justifyContent: 'center' }}>
        <Icon name={icon} size={Math.round(size * 0.4)} color="#FFFFFF" />
      </Glass>
    </Pressable>
  );
}

export default function NowPlayingSheet() {
  const insets = useSafeAreaInsets();
  const { width } = useWindowDimensions();
  const { reduceMotion } = useTheme();
  const { user } = useSession();
  const playback = useRoomStore((s) => s.playback);
  const next = useRoomStore((s) => s.queue?.items[0] ?? null);
  const mod = useIsModerator();
  const actions = useRoomActions();
  const { positionMs, durationMs } = usePlaybackPosition(250);

  const current = playback?.current ?? null;
  const external = !current ? playback?.external : null;
  const track = current?.track;
  const playing = !!playback?.isPlaying;
  const skip = playback?.skip;
  const votedSkip = !!user && !!skip?.voterIds.includes(user.id);
  const dj = current?.source === 'aiDj';
  const art = Math.min(width - 64, 380);

  // Apple Music touch: the artwork settles back a little while paused.
  // No dependency array: the worklets Babel plugin tracks the captured values (Reanimated 4.7 warns about one on native).
  const fullSize = playing || !current;
  const artStyle = useAnimatedStyle(() => ({
    transform: [{ scale: reduceMotion ? 1 : withSpring(fullSize ? 1 : 0.84, { damping: 16, stiffness: 140 }) }],
  }));

  return (
    <View style={{ flex: 1, backgroundColor: '#101018' }}>
      <SystemBars style="light" background="#101018" />
      <Mesh colors={artworkMesh(track?.artworkColor)} />
      <ScrollView
        contentContainerStyle={{ paddingTop: Platform.OS === 'android' ? insets.top + 8 : 18, paddingBottom: insets.bottom + 32, paddingHorizontal: 32, alignItems: 'center' }}
        showsVerticalScrollIndicator={false}>
        <View style={{ alignSelf: 'stretch', flexDirection: 'row', alignItems: 'center', marginBottom: 18, minHeight: 32 }}>
          <Text variant="footnote" tone="inherit" style={{ flex: 1, color: W2, fontWeight: '700', letterSpacing: 0.6, textTransform: 'uppercase', textAlign: 'center' }}>
            {external ? t('queue.outside') : t('np.title')}
          </Text>
          {/* Android has no grabber or swipe-down on a full-screen modal: a visible collapse button (after the
              title, so it is on top of it for touches). */}
          {Platform.OS === 'android' ? (
            <Pressable onPress={() => router.back()} hitSlop={10} accessibilityRole="button" accessibilityLabel={t('common.close')} style={{ position: 'absolute', left: -12, padding: 6 }}>
              <Icon name="chevron.down" size={26} color="#FFFFFF" />
            </Pressable>
          ) : null}
        </View>

        <Animated.View style={[{ marginVertical: 12 }, artStyle]}>
          <Artwork uri={track?.artworkUrl ?? external?.artworkUrl} color={track?.artworkColor} size={art} radius={18} elevated />
        </Animated.View>

        <View style={{ width: '100%', maxWidth: 440, marginTop: 24, gap: 4 }}>
          <View>
            <View>
              <Text variant="title2" tone="white" numberOfLines={2} accessibilityRole="header">
                {track?.title ?? external?.title ?? t('queue.nothingPlaying')}
              </Text>
              <Text variant="title3" tone="inherit" style={{ color: W2, fontWeight: '500' }} numberOfLines={1}>
                {track?.artist ?? external?.artist ?? ''}
              </Text>
            </View>
            {current ? (
              <View style={{ marginTop: 10 }}>
                <VibeBadge verdict={current.vibe.verdict} onDark />
              </View>
            ) : null}
          </View>

          {current ? (
            <View style={{ marginTop: 22 }}>
              <TimeProgress positionMs={positionMs} durationMs={durationMs} color="#FFFFFF" track="rgba(255,255,255,0.22)" textColor={W2} />
            </View>
          ) : null}


          {/* control layer: clear glass over the dimmed artwork field */}
          {current ? (
            mod ? (
              <GlassGroup spacing={24} style={{ flexDirection: 'row', justifyContent: 'center', alignItems: 'center', gap: 20, marginTop: 26 }}>
                <Transport icon="backward.fill" label={t('np.previous')} onPress={() => actions.command('previous')} size={60} />
                <Transport icon={playing ? 'pause.fill' : 'play.fill'} label={playing ? t('np.pause') : t('np.play')} onPress={() => actions.command(playing ? 'pause' : 'play')} size={76} />
                <Transport icon="forward.fill" label={t('np.skip')} onPress={() => actions.command('skip')} size={60} />
              </GlassGroup>
            ) : (
              <Pressable
                onPress={() => actions.skipVote(votedSkip)}
                accessibilityRole="button"
                accessibilityLabel={votedSkip ? t('np.unvoteSkip') : t('np.voteSkip')}
                style={({ pressed }) => ({ marginTop: 26, transform: [{ scale: pressed ? 0.97 : 1 }] })}>
                <Glass variant="clear" interactive scheme="dark" tint={votedSkip ? 'rgba(255,255,255,0.85)' : undefined} style={{ borderRadius: 30, paddingHorizontal: 22, paddingVertical: 14, gap: 10 }}>
                  <View style={{ flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 10 }}>
                    <Icon name="forward.fill" size={20} color={votedSkip ? '#000000' : '#FFFFFF'} />
                    <Text variant="headline" tone="inherit" style={{ color: votedSkip ? '#000000' : '#FFFFFF' }}>
                      {votedSkip ? t('np.unvoteSkip') : t('np.voteSkip')}
                    </Text>
                  </View>
                  {skip ? (
                    <View style={{ gap: 6 }}>
                      <ProgressBar value={skip.threshold ? skip.votes / skip.threshold : 0} color={votedSkip ? '#000000' : '#FFFFFF'} track={votedSkip ? 'rgba(0,0,0,0.15)' : 'rgba(255,255,255,0.22)'} />
                      <Text variant="caption1" tone="inherit" style={{ color: votedSkip ? 'rgba(0,0,0,0.6)' : W2, textAlign: 'center', fontWeight: '600' }}>
                        {t('np.skipProgress', { votes: skip.votes, threshold: skip.threshold })}
                      </Text>
                    </View>
                  ) : null}
                </Glass>
              </Pressable>
            )
          ) : null}

          {current ? (
            <View style={{ marginTop: 30, gap: 14 }}>
              <View style={{ flexDirection: 'row', alignItems: 'center', gap: 10 }}>
                <Avatar name={current.addedBy.displayName} color={dj ? '#AF52DE' : current.addedBy.avatarColor} size={30} dj={dj} />
                <Text variant="subhead" tone="inherit" style={{ color: W2, flex: 1 }} numberOfLines={1}>
                  {dj ? t('queue.dj') : current.addedBy.id === user?.id ? t('queue.addedByYou') : t('queue.addedBy', { name: current.addedBy.displayName })}
                </Text>
              </View>
              {current.vibe.reason || current.aiNote ? (
                <View style={{ flexDirection: 'row', gap: 10 }}>
                  <Icon name={current.aiNote ? 'wand.and.sparkles' : 'sparkles'} size={16} color={W2} style={{ marginTop: 2 }} />
                  <Text variant="subhead" tone="inherit" style={{ color: W2, flex: 1 }}>
                    {current.aiNote ?? current.vibe.reason}
                  </Text>
                </View>
              ) : null}
            </View>
          ) : null}

          {next ? (
            <View style={{ marginTop: 30 }}>
              <Text variant="footnote" tone="inherit" style={{ color: W3, fontWeight: '700', letterSpacing: 0.5, textTransform: 'uppercase', marginBottom: 10 }}>
                {t('np.upNext')}
              </Text>
              <View style={{ flexDirection: 'row', alignItems: 'center', gap: 12, padding: 10, borderRadius: 20, backgroundColor: 'rgba(255,255,255,0.1)' }}>
                <Artwork uri={next.track.artworkSmallUrl ?? next.track.artworkUrl} color={next.track.artworkColor} size={46} radius={10} />
                <View style={{ flex: 1 }}>
                  <Text variant="subhead" tone="white" style={{ fontWeight: '600' }} numberOfLines={1}>
                    {next.track.title}
                  </Text>
                  <Text variant="footnote" tone="inherit" style={{ color: W2 }} numberOfLines={1}>
                    {next.track.artist}
                  </Text>
                </View>
                <Text variant="footnote" tone="inherit" style={{ color: W3, fontWeight: '600' }}>
                  {next.source === 'aiDj' ? t('queue.dj') : next.addedBy.displayName}
                </Text>
              </View>
            </View>
          ) : null}
        </View>
      </ScrollView>
    </View>
  );
}
