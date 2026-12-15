import { Link, router } from 'expo-router';
import { Platform, View } from 'react-native';

import type { QueueItemDto } from '@/api/types';
import { t } from '@/i18n';
import { describeFactor, topFactor } from '@/lib/factors';
import { useRoomActions } from '@/realtime/actions';
import { myVote, useIsModerator } from '@/realtime/hooks';
import { useSession } from '@/session/session';
import { useTheme } from '@/theme/theme';
import { Artwork } from '@/ui/Artwork';
import { Avatar } from '@/ui/Avatar';
import { Icon } from '@/ui/Icon';
import { Pressable } from '@/ui/Pressable';
import { Text } from '@/ui/Text';
import { VibeBadge } from '@/ui/VibeBadge';
import { VoteControl } from '@/ui/VoteControl';

export interface QueueRowProps {
  item: QueueItemDto;
  roomId: string;
  /** 1-based position among waiting songs; 0 = primed next. */
  position: number;
  /** Approval lane: approve / reject instead of votes. */
  approval?: boolean;
  /** The viewer's own song waiting for the host's approval: no votes, no position. */
  held?: boolean;
}

function RowBody({ item, position, approval, held, pressed }: QueueRowProps & { pressed: boolean }) {
  const { colors } = useTheme();
  const { user } = useSession();
  const actions = useRoomActions();
  const mine = myVote(item, user?.id);
  const own = item.addedBy.id === user?.id;
  const dj = item.source === 'aiDj';
  const factor = topFactor(item);
  const fv = factor ? describeFactor(factor, item, colors, user?.id) : null;
  // A DJ song's ranking terms ("Quefy DJ’s song #2") repeat its byline: say why the DJ picked it instead,
  // unless the room has voted on it.
  const hint = dj ? (factor?.kind === 'votes' ? fv?.text : item.aiNote) : fv?.text;

  return (
    <View
      style={{
        flexDirection: 'row',
        alignItems: 'center',
        gap: 12,
        paddingHorizontal: 16,
        paddingVertical: 9,
        minHeight: 72,
        backgroundColor: pressed ? colors.fill4 : 'transparent',
      }}>
      <View>
        <Artwork uri={item.track.artworkSmallUrl ?? item.track.artworkUrl} color={item.track.artworkColor} size={54} radius={10} />
        {position === 0 || item.isPinned ? (
          <View
            style={{
              position: 'absolute',
              bottom: -4,
              right: -4,
              height: 20,
              minWidth: 20,
              paddingHorizontal: 5,
              borderRadius: 10,
              backgroundColor: item.isPinned ? colors.orange : colors.accent,
              borderWidth: 2,
              borderColor: colors.bg,
              alignItems: 'center',
              justifyContent: 'center',
            }}>
            <Icon name={item.isPinned ? 'pin.fill' : 'forward.fill'} size={9} color="#FFFFFF" />
          </View>
        ) : null}
      </View>

      <View style={{ flex: 1, gap: 1 }}>
        <View style={{ flexDirection: 'row', alignItems: 'center', gap: 5 }}>
          <Text variant="body" style={{ fontWeight: '600', flexShrink: 1 }} numberOfLines={1}>
            {item.track.title}
          </Text>
          {item.track.explicit ? (
            <View style={{ width: 15, height: 15, borderRadius: 3, backgroundColor: colors.label3, alignItems: 'center', justifyContent: 'center' }} accessibilityLabel={t('search.explicit')}>
              <Text variant="caption2" tone="inherit" style={{ color: colors.bg, fontWeight: '800', fontSize: 9, lineHeight: 11 }}>
                E
              </Text>
            </View>
          ) : null}
        </View>
        <Text variant="subhead" tone="secondary" numberOfLines={1}>
          {item.track.artist}
        </Text>
        <View style={{ flexDirection: 'row', alignItems: 'center', gap: 5, marginTop: 3 }}>
          <Avatar name={item.addedBy.displayName} color={dj ? colors.purple : item.addedBy.avatarColor} size={15} dj={dj} />
          <Text variant="caption1" tone="secondary" numberOfLines={1} style={{ flexShrink: 1 }}>
            {dj ? t('queue.dj') : own ? t('common.you') : item.addedBy.displayName}
            {hint ? ` · ${hint}` : ''}
          </Text>
          <VibeBadge verdict={item.vibe.verdict} compact />
        </View>
      </View>

      {approval ? (
        <View style={{ flexDirection: 'row', gap: 8 }}>
          <Pressable
            onPress={() => actions.reject(item)}
            accessibilityRole="button"
            accessibilityLabel={t('item.reject')}
            hitSlop={4}
            style={({ pressed: p }) => ({ width: 40, height: 40, borderRadius: 20, backgroundColor: colors.fill3, alignItems: 'center', justifyContent: 'center', opacity: p ? 0.6 : 1 })}>
            <Icon name="xmark" size={16} color={colors.red} weight="bold" />
          </Pressable>
          <Pressable
            onPress={() => actions.approve(item)}
            accessibilityRole="button"
            accessibilityLabel={t('item.approve')}
            hitSlop={4}
            style={({ pressed: p }) => ({ width: 40, height: 40, borderRadius: 20, backgroundColor: colors.green, alignItems: 'center', justifyContent: 'center', opacity: p ? 0.7 : 1 })}>
            <Icon name="checkmark" size={16} color="#FFFFFF" weight="bold" />
          </Pressable>
        </View>
      ) : held ? (
        <View style={{ height: 28, paddingHorizontal: 10, borderRadius: 14, backgroundColor: colors.fill3, justifyContent: 'center' }}>
          <Text variant="caption1" tone="secondary" style={{ fontWeight: '600' }}>
            {t('queue.heldBadge')}
          </Text>
        </View>
      ) : (
        <VoteControl up={item.upvotes} down={item.downvotes} mine={mine} disabled={own} onVote={(v) => actions.vote(item, v)} />
      )}
    </View>
  );
}

/**
 * One song in Up Next. Tap → "why it's here" sheet; long-press (iOS) → native context menu with
 * vote / play next / remove.
 */
export function QueueRow(props: QueueRowProps) {
  const { item, roomId, position } = props;
  const { user } = useSession();
  const mod = useIsModerator();
  const actions = useRoomActions();
  const mine = myVote(item, user?.id);
  const own = item.addedBy.id === user?.id;
  const href = `/room/${roomId}/item/${item.id}` as const;
  const label = props.held
    ? `${item.track.title}, ${item.track.artist}. ${t('queue.heldA11y')}`
    : `${item.track.title}, ${item.track.artist}. ${
    position === 0 ? t('item.isNext') : t('item.position', { n: position })
  }. ${t('item.votesA11y', { up: item.upvotes, down: item.downvotes })}`;

  if (Platform.OS !== 'ios') {
    return (
      // The row holds the vote buttons; on web a button role would nest <button>s (invalid HTML).
      <Pressable onPress={() => router.push(href)} accessibilityRole={Platform.OS === 'web' ? undefined : 'button'} accessibilityLabel={label}>
        {({ pressed }) => <RowBody {...props} pressed={pressed} />}
      </Pressable>
    );
  }

  return (
    <Link href={href} asChild>
      <Link.Trigger>
        <Pressable accessibilityRole="button" accessibilityLabel={label}>
          {({ pressed }) => <RowBody {...props} pressed={pressed} />}
        </Pressable>
      </Link.Trigger>
      <Link.Menu title={item.track.title}>
        {!own && !props.approval ? (
          <Link.MenuAction
            title={mine === 1 ? t('item.clearVote') : t('item.upvote')}
            icon={mine === 1 ? 'hand.thumbsup.fill' : 'hand.thumbsup'}
            onPress={() => actions.vote(item, mine === 1 ? 0 : 1)}
          />
        ) : null}
        {!own && !props.approval ? (
          <Link.MenuAction
            title={mine === -1 ? t('item.clearVote') : t('item.downvote')}
            icon={mine === -1 ? 'hand.thumbsdown.fill' : 'hand.thumbsdown'}
            onPress={() => actions.vote(item, mine === -1 ? 0 : -1)}
          />
        ) : null}
        {mod && props.approval ? <Link.MenuAction title={t('item.approve')} icon="checkmark" onPress={() => actions.approve(item)} /> : null}
        {mod && !props.approval ? (
          <Link.MenuAction title={item.isPinned ? t('item.unpin') : t('item.playNext')} icon={item.isPinned ? 'pin.slash' : 'pin.fill'} onPress={() => actions.pin(item)} />
        ) : null}
        <Link.MenuAction title={t('item.why')} icon="info.circle" onPress={() => router.push(href)} />
        {mod && props.approval ? <Link.MenuAction title={t('item.reject')} icon="xmark" destructive onPress={() => actions.reject(item)} /> : null}
        {(own || mod) && !props.approval ? <Link.MenuAction title={t('item.remove')} icon="trash" destructive onPress={() => actions.remove(item)} /> : null}
      </Link.Menu>
    </Link>
  );
}
