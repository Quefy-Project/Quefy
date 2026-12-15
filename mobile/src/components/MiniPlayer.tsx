import { router } from 'expo-router';
import { View } from 'react-native';

import { t } from '@/i18n';
import { useRoomActions } from '@/realtime/actions';
import { useIsModerator } from '@/realtime/hooks';
import { useRoomStore } from '@/realtime/roomStore';
import { useSession } from '@/session/session';
import { useTheme } from '@/theme/theme';
import { Artwork } from '@/ui/Artwork';
import { Icon } from '@/ui/Icon';
import { Pressable } from '@/ui/Pressable';
import type { IconName } from '@/ui/icons';
import { Text } from '@/ui/Text';

function Control({ icon, label, onPress, color, badge }: { icon: IconName; label: string; onPress: () => void; color?: string; badge?: string }) {
  const { colors } = useTheme();
  return (
    <Pressable
      onPress={onPress}
      hitSlop={6}
      accessibilityRole="button"
      accessibilityLabel={label}
      style={({ pressed }) => ({ height: 44, minWidth: 44, paddingHorizontal: 6, flexDirection: 'row', alignItems: 'center', justifyContent: 'center', gap: 3, opacity: pressed ? 0.5 : 1 })}>
      <Icon name={icon} size={22} color={color ?? colors.label} weight="semibold" />
      {badge ? (
        <Text variant="caption1" tone="inherit" style={{ color: color ?? colors.label, fontWeight: '700', fontVariant: ['tabular-nums'] }}>
          {badge}
        </Text>
      ) : null}
    </Pressable>
  );
}

/**
 * Persistent playback (iOS 26 tab bar accessory; a glass capsule on web). `inline` is the
 * compact placement next to the minimised tab bar.
 */
export function MiniPlayer({ placement = 'regular' }: { placement?: 'regular' | 'inline' }) {
  const { colors } = useTheme();
  const { user } = useSession();
  const roomId = useRoomStore((s) => s.roomId);
  const playback = useRoomStore((s) => s.playback);
  const loaded = useRoomStore((s) => !!s.room);
  const mod = useIsModerator();
  const actions = useRoomActions();

  const current = playback?.current ?? null;
  const external = !current ? playback?.external : null;
  const speakerOnline = !!playback?.speaker?.isOnline;
  const skip = playback?.skip;
  const votedSkip = !!user && !!skip?.voterIds.includes(user.id);
  const inline = placement === 'inline';

  const title = current?.track.title ?? external?.title ?? (!loaded ? t('common.reconnecting') : !speakerOnline ? t('queue.noSpeaker') : t('queue.nothingPlaying'));
  const subtitle = current
    ? current.track.artist
    : external
      ? t('queue.outside')
      : loaded && !speakerOnline
        ? mod
          ? t('queue.connectSpeaker')
          : t('queue.miniIdle') // a tap opens Search; the hero card already says the host must connect one
        : loaded
          ? t('queue.miniIdle')
          : '';

  const open = () => {
    if (!roomId) return;
    if (current || external) router.push(`/room/${roomId}/now-playing`);
    else if (mod && !speakerOnline) router.push(`/room/${roomId}/speaker`);
    else router.navigate(`/room/${roomId}/search`);
  };

  return (
    <View style={{ flex: 1, justifyContent: 'center' }}>
      <View style={{ flexDirection: 'row', alignItems: 'center', paddingLeft: inline ? 6 : 8, paddingRight: inline ? 4 : 8, gap: inline ? 8 : 10 }}>
        <Pressable
          onPress={open}
          accessibilityRole="button"
          accessibilityLabel={`${t('np.title')}: ${title}, ${subtitle}`}
          style={{ flex: 1, flexDirection: 'row', alignItems: 'center', gap: inline ? 8 : 10, minHeight: 44 }}>
          {current || external ? (
            <Artwork
              uri={current?.track.artworkSmallUrl ?? current?.track.artworkUrl ?? external?.artworkUrl}
              color={current?.track.artworkColor}
              size={inline ? 28 : 34}
              radius={inline ? 7 : 8}
            />
          ) : (
            <View
              style={{
                width: inline ? 28 : 34,
                height: inline ? 28 : 34,
                borderRadius: 8,
                backgroundColor: colors.fill3,
                alignItems: 'center',
                justifyContent: 'center',
              }}>
              <Icon name={loaded && !speakerOnline ? 'hifispeaker.fill' : 'music.note'} size={15} color={colors.label2} />
            </View>
          )}
          <View style={{ flex: 1 }}>
            <Text variant={inline ? 'footnote' : 'subhead'} style={{ fontWeight: '600' }} numberOfLines={1}>
              {title}
            </Text>
            {!inline ? (
              <Text variant="caption1" tone="secondary" numberOfLines={1}>
                {subtitle}
              </Text>
            ) : null}
          </View>
        </Pressable>

        {current ? (
          mod ? (
            <View style={{ flexDirection: 'row' }}>
              <Control
                icon={playback?.isPlaying ? 'pause.fill' : 'play.fill'}
                label={playback?.isPlaying ? t('np.pause') : t('np.play')}
                onPress={() => actions.command(playback?.isPlaying ? 'pause' : 'play')}
              />
              <Control icon="forward.fill" label={t('np.skip')} onPress={() => actions.command('skip')} />
            </View>
          ) : (
            <Control
              icon="forward.fill"
              label={votedSkip ? t('np.unvoteSkip') : t('np.voteSkip')}
              color={votedSkip ? colors.accent : undefined}
              badge={skip && skip.votes > 0 ? `${skip.votes}/${skip.threshold}` : undefined}
              onPress={() => actions.skipVote(votedSkip)}
            />
          )
        ) : mod && loaded && !speakerOnline ? (
          <Control icon="plus.circle.fill" label={t('queue.connectSpeaker')} color={colors.accent} onPress={open} />
        ) : null}
      </View>
    </View>
  );
}
