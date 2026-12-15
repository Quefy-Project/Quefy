import { LinearGradient } from 'expo-linear-gradient';
import { router } from 'expo-router';
import { Platform, View } from 'react-native';

import { t } from '@/i18n';
import { artworkGradient } from '@/lib/color';
import { useRoomActions } from '@/realtime/actions';
import { useIsModerator, usePlaybackPosition } from '@/realtime/hooks';
import { useRoomStore } from '@/realtime/roomStore';
import { useSession } from '@/session/session';
import { Artwork } from '@/ui/Artwork';
import { Avatar } from '@/ui/Avatar';
import { Button } from '@/ui/Button';
import { Icon } from '@/ui/Icon';
import { Pressable } from '@/ui/Pressable';
import type { IconName } from '@/ui/icons';
import { TimeProgress } from '@/ui/Progress';
import { Text } from '@/ui/Text';
import { VibeBadge } from '@/ui/VibeBadge';

const W2 = 'rgba(255,255,255,0.75)';
const W3 = 'rgba(255,255,255,0.55)';
const FILL = 'rgba(255,255,255,0.18)';
const RADIUS = 30;
const PAD = 16;

function RoundControl({ icon, label, onPress, size = 44, active }: { icon: IconName; label: string; onPress: () => void; size?: number; active?: boolean }) {
  return (
    <Pressable
      onPress={onPress}
      accessibilityRole="button"
      accessibilityLabel={label}
      style={({ pressed }) => ({
        width: size,
        height: size,
        borderRadius: size / 2,
        backgroundColor: active ? '#FFFFFF' : FILL,
        alignItems: 'center',
        justifyContent: 'center',
        transform: [{ scale: pressed ? 0.92 : 1 }],
      })}>
      <Icon name={icon} size={Math.round(size * 0.42)} color={active ? '#000000' : '#FFFFFF'} />
    </Pressable>
  );
}

/** Speaker missing / nothing playing: a card that says why and what to do. */
function IdleCard({ roomId }: { roomId: string }) {
  const mod = useIsModerator();
  const speakerOnline = useRoomStore((s) => !!s.playback?.speaker?.isOnline);
  const noSpeaker = !speakerOnline;
  return (
    <View style={{ marginHorizontal: 16, borderRadius: RADIUS, overflow: 'hidden' }}>
      <LinearGradient colors={noSpeaker ? ['#3B3B8F', '#26264F'] : ['#2C3E8F', '#1E2550']} style={{ padding: 20, gap: 10 }}>
        <View style={{ width: 52, height: 52, borderRadius: 16, backgroundColor: FILL, alignItems: 'center', justifyContent: 'center' }}>
          <Icon name={noSpeaker ? 'hifispeaker.fill' : 'music.note'} size={26} color="#FFFFFF" />
        </View>
        <Text variant="title2" tone="white" style={{ marginTop: 6 }}>
          {noSpeaker ? t('queue.noSpeaker') : t('queue.nothingPlaying')}
        </Text>
        <Text variant="subhead" tone="inherit" style={{ color: W2 }}>
          {noSpeaker ? (mod ? t('queue.noSpeakerHost') : t('queue.noSpeakerGuest')) : t('queue.nothingPlayingBody')}
        </Text>
        {noSpeaker && mod ? (
          <Button
            title={t('queue.connectSpeaker')}
            icon="hifispeaker.fill"
            variant="prominent"
            color="#FFFFFF"
            labelColor="#1E1E50"
            glassScheme="light"
            onPress={() => router.push(`/room/${roomId}/speaker`)}
            style={{ alignSelf: 'flex-start', marginTop: 8 }}
          />
        ) : !noSpeaker ? (
          <Button
            title={t('queue.emptyAction')}
            icon="magnifyingglass"
            variant="glass"
            glassScheme="dark"
            labelColor="#FFFFFF"
            onPress={() => router.navigate(`/room/${roomId}/search`)}
            style={{ alignSelf: 'flex-start', marginTop: 8 }}
          />
        ) : null}
      </LinearGradient>
    </View>
  );
}

/**
 * Now Playing at the top of the queue: content-layer card coloured by the artwork, with progress,
 * who added it, the vibe verdict and the skip / transport controls.
 */
export function NowPlayingHero({ roomId }: { roomId: string }) {
  const playback = useRoomStore((s) => s.playback);
  const { user } = useSession();
  const mod = useIsModerator();
  const actions = useRoomActions();
  const { positionMs, durationMs } = usePlaybackPosition(500);

  const current = playback?.current;
  const external = playback?.external;
  if (!current && !external) return <IdleCard roomId={roomId} />;

  const track = current?.track;
  const [g1, g2, g3] = artworkGradient(track?.artworkColor);
  const dj = current?.source === 'aiDj';
  const skip = playback?.skip;
  const votedSkip = !!user && !!skip?.voterIds.includes(user.id);
  const addedByYou = current?.addedBy.id === user?.id;

  return (
    <Pressable
      onPress={() => router.push(`/room/${roomId}/now-playing`)}
      // The card holds its own buttons; on web a button role would nest <button>s (invalid HTML).
      accessibilityRole={Platform.OS === 'web' ? undefined : 'button'}
      accessibilityLabel={`${t('np.title')}: ${track?.title ?? external?.title}, ${track?.artist ?? external?.artist}`}
      style={({ pressed }) => ({ marginHorizontal: 16, transform: [{ scale: pressed ? 0.985 : 1 }] })}>
      <LinearGradient colors={[g1, g2, g3]} start={{ x: 0, y: 0 }} end={{ x: 0.4, y: 1 }} style={{ borderRadius: RADIUS, padding: PAD, gap: 16 }}>
        <View style={{ flexDirection: 'row', gap: 14 }}>
          {/* concentric: card radius 30 − padding 16 → 14 */}
          <Artwork uri={track?.artworkUrl ?? external?.artworkUrl} color={track?.artworkColor} size={116} radius={RADIUS - PAD} elevated />
          <View style={{ flex: 1, justifyContent: 'space-between', paddingVertical: 2 }}>
            <View style={{ gap: 3 }}>
              <View style={{ flexDirection: 'row', alignItems: 'center', gap: 6 }}>
                <Icon name={playback?.isPlaying ? 'waveform' : 'pause.fill'} size={13} color={W3} />
                <Text variant="caption1" tone="inherit" style={{ color: W3, fontWeight: '700', letterSpacing: 0.5, textTransform: 'uppercase' }}>
                  {external && !current ? t('queue.outside') : playback?.isPlaying ? t('np.title') : t('queue.paused')}
                </Text>
              </View>
              <Text variant="title3" tone="white" style={{ fontWeight: '700' }} numberOfLines={2}>
                {track?.title ?? external?.title}
              </Text>
              <Text variant="subhead" tone="inherit" style={{ color: W2 }} numberOfLines={1}>
                {track?.artist ?? external?.artist}
              </Text>
            </View>
            {current ? (
              <View style={{ flexDirection: 'row', alignItems: 'center', gap: 6 }}>
                <Avatar name={current.addedBy.displayName} color={dj ? '#AF52DE' : current.addedBy.avatarColor} size={18} dj={dj} />
                <Text variant="footnote" tone="inherit" style={{ color: W2, flexShrink: 1 }} numberOfLines={1}>
                  {dj ? t('queue.dj') : addedByYou ? t('queue.addedByYou') : t('queue.addedBy', { name: current.addedBy.displayName })}
                </Text>
              </View>
            ) : null}
          </View>
        </View>

        {current ? <TimeProgress positionMs={positionMs} durationMs={durationMs} color="#FFFFFF" track="rgba(255,255,255,0.25)" textColor={W2} /> : null}

        {current ? (
          <View style={{ flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 10 }}>
            <View>
              <VibeBadge verdict={current.vibe.verdict} onDark />
            </View>
            <View style={{ flexDirection: 'row', alignItems: 'center', gap: 10 }}>
              {mod ? (
                <>
                  <RoundControl
                    icon={playback?.isPlaying ? 'pause.fill' : 'play.fill'}
                    label={playback?.isPlaying ? t('np.pause') : t('np.play')}
                    onPress={() => actions.command(playback?.isPlaying ? 'pause' : 'play')}
                  />
                  <RoundControl icon="forward.fill" label={t('np.skip')} onPress={() => actions.command('skip')} />
                </>
              ) : (
                <Pressable
                  onPress={() => actions.skipVote(votedSkip)}
                  accessibilityRole="button"
                  accessibilityLabel={votedSkip ? t('np.unvoteSkip') : t('np.voteSkip')}
                  style={({ pressed }) => ({
                    height: 40,
                    paddingHorizontal: 14,
                    borderRadius: 20,
                    flexDirection: 'row',
                    alignItems: 'center',
                    gap: 6,
                    backgroundColor: votedSkip ? '#FFFFFF' : FILL,
                    opacity: pressed ? 0.75 : 1,
                  })}>
                  <Icon name="forward.fill" size={14} color={votedSkip ? '#000000' : '#FFFFFF'} />
                  <Text variant="subhead" tone="inherit" style={{ color: votedSkip ? '#000000' : '#FFFFFF', fontWeight: '600', fontVariant: ['tabular-nums'] }}>
                    {skip && skip.votes > 0 ? `${skip.votes}/${skip.threshold}` : t('np.skip')}
                  </Text>
                </Pressable>
              )}
            </View>
          </View>
        ) : null}
      </LinearGradient>
    </Pressable>
  );
}
