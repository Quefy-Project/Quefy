import { router, useLocalSearchParams } from 'expo-router';
import { View } from 'react-native';

import { t } from '@/i18n';
import { withAlpha } from '@/lib/color';
import { describeFactor } from '@/lib/factors';
import { formatDuration } from '@/lib/format';
import { useRoomActions } from '@/realtime/actions';
import { myVote, useIsModerator, useQueueItem } from '@/realtime/hooks';
import { useRoomStore } from '@/realtime/roomStore';
import { useSession } from '@/session/session';
import { useTheme } from '@/theme/theme';
import { Artwork } from '@/ui/Artwork';
import { AvatarStack } from '@/ui/Avatar';
import { EmptyState } from '@/ui/EmptyState';
import { Icon } from '@/ui/Icon';
import { Row, Section } from '@/ui/List';
import { ProgressBar } from '@/ui/Progress';
import { SheetScreen } from '@/ui/SheetHeader';
import { Text } from '@/ui/Text';
import { useVerdictColor, VibeBadge } from '@/ui/VibeBadge';
import { VoteControl } from '@/ui/VoteControl';

const NO_MEMBERS: never[] = [];

export default function ItemSheet() {
  const { itemId } = useLocalSearchParams<{ roomId: string; itemId: string }>();
  const { colors } = useTheme();
  const { user } = useSession();
  const item = useQueueItem(itemId);
  const members = useRoomStore((s) => s.members?.members) ?? NO_MEMBERS;
  const mod = useIsModerator();
  const actions = useRoomActions();
  const verdictColor = useVerdictColor(item?.vibe.verdict ?? 'unknown');
  const close = () => router.back();

  if (!item) {
    return (
      <SheetScreen header={{ onClose: close }}>
        <EmptyState icon="music.note.list" title={t('item.gone')} />
      </SheetScreen>
    );
  }

  const own = item.addedBy.id === user?.id;
  const mine = myVote(item, user?.id);
  const awaiting = item.status === 'awaitingApproval';
  const votable = !own && (item.status === 'pending' || item.status === 'next' || awaiting);
  const statusText =
    item.status === 'playing'
      ? t('item.isPlaying')
      : item.status === 'next' || item.position === 0
        ? t('item.isNext')
        : awaiting
          ? t('queue.needsApproval')
          : item.position
            ? t('item.position', { n: item.position })
            : '';
  const factors = item.factors.map((f) => ({ f, v: describeFactor(f, item, colors, user?.id) }));
  const byId = new Map(members.map((m) => [m.userId, m]));
  const voters = item.upvoterIds
    .map((id) => byId.get(id))
    .filter((m): m is NonNullable<typeof m> => !!m)
    .map((m) => ({ id: m.userId, name: m.displayName, color: m.avatarColor }));

  return (
    <SheetScreen header={{ onClose: close }}>
      <View style={{ flexDirection: 'row', gap: 16, paddingHorizontal: 20, marginTop: 4, marginBottom: 20, alignItems: 'center' }}>
        <Artwork uri={item.track.artworkUrl} color={item.track.artworkColor} size={84} radius={14} elevated />
        <View style={{ flex: 1, gap: 2 }}>
          <Text variant="title3" style={{ fontWeight: '700' }} numberOfLines={2} accessibilityRole="header">
            {item.track.title}
          </Text>
          <Text variant="subhead" tone="secondary" numberOfLines={1}>
            {item.track.artist} · {formatDuration(item.track.durationMs)}
          </Text>
          {statusText ? (
            <Text variant="footnote" tone="accent" style={{ fontWeight: '600', marginTop: 4 }}>
              {statusText}
            </Text>
          ) : null}
        </View>
      </View>

      {votable && !awaiting ? (
        <View style={{ paddingHorizontal: 20, marginBottom: 24, flexDirection: 'row', alignItems: 'center', gap: 12 }}>
          <VoteControl size="large" up={item.upvotes} down={item.downvotes} mine={mine} onVote={(v) => actions.vote(item, v)} />
          <Text variant="footnote" tone="secondary" style={{ flex: 1 }}>
            {t('item.votesA11y', { up: item.upvotes, down: item.downvotes })}
          </Text>
        </View>
      ) : null}

      {factors.length > 0 ? (
        <Section header={t('item.whyTitle')} footer={t('item.whyFooter')}>
          {factors.map(({ f, v }) => (
            <Row
              key={f.kind}
              title={v.text}
              leading={
                <View
                  style={{ width: 32, height: 32, borderRadius: 9, backgroundColor: withAlpha(v.color, 0.16), alignItems: 'center', justifyContent: 'center' }}>
                  <Icon name={v.icon} size={16} color={v.color} />
                </View>
              }
              separatorInset={62}
              trailing={
                v.value !== 0 ? (
                  <Text
                    variant="subhead"
                    tone="inherit"
                    style={{ color: v.value > 0 ? colors.green : colors.red, fontWeight: '700', fontVariant: ['tabular-nums'] }}>
                    {v.value > 0 ? '+' : '−'}
                    {Math.abs(v.value).toFixed(1)}
                  </Text>
                ) : undefined
              }
            />
          ))}
        </Section>
      ) : null}

      {item.vibe.verdict !== 'unknown' ? (
        <Section header={t('item.vibe')}>
          <View style={{ padding: 16, gap: 12 }}>
            <View style={{ flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' }}>
              <VibeBadge verdict={item.vibe.verdict} />
              {item.vibe.score !== null ? (
                <Text variant="title3" tone="inherit" style={{ color: verdictColor, fontWeight: '700', fontVariant: ['tabular-nums'] }}>
                  {item.vibe.score}
                </Text>
              ) : null}
            </View>
            {item.vibe.score !== null ? <ProgressBar value={item.vibe.score / 100} color={verdictColor} track={colors.fill3} height={6} /> : null}
            {item.vibe.reason ? (
              <Text variant="subhead" tone="secondary">
                {item.vibe.reason}
              </Text>
            ) : null}
          </View>
        </Section>
      ) : null}

      {item.aiNote ? (
        <Section header={t('item.djNote')}>
          <Row title={item.aiNote} icon="wand.and.sparkles" iconColor={colors.purple} />
        </Section>
      ) : null}

      <Section header={t('item.voters')}>
        <View style={{ padding: 16, flexDirection: 'row', alignItems: 'center', gap: 12 }}>
          {voters.length > 0 ? (
            <AvatarStack people={voters} size={30} />
          ) : (
            <Text variant="subhead" tone="secondary">
              {t('item.noVotes')}
            </Text>
          )}
        </View>
      </Section>

      {mod || own ? (
        <Section>
          {mod && awaiting ? (
            <Row
              title={t('item.approve')}
              icon="checkmark"
              iconColor={colors.green}
              tinted
              separatorInset={60}
              onPress={() => actions.approve(item).then(close)}
            />
          ) : null}
          {mod && awaiting ? (
            <Row
              title={t('item.reject')}
              icon="xmark"
              iconColor={colors.red}
              destructive
              separatorInset={60}
              onPress={() => actions.reject(item).then(close)}
            />
          ) : null}
          {mod && !awaiting && item.status !== 'playing' ? (
            <Row
              title={item.isPinned ? t('item.unpin') : t('item.playNext')}
              icon={item.isPinned ? 'pin.slash' : 'pin.fill'}
              iconColor={colors.orange}
              separatorInset={60}
              onPress={() => actions.pin(item)}
            />
          ) : null}
          {!awaiting && item.status !== 'playing' ? (
            <Row
              title={t('item.remove')}
              icon="trash"
              iconColor={colors.red}
              destructive
              onPress={() => {
                actions.remove(item);
                close();
              }}
            />
          ) : null}
        </Section>
      ) : null}
    </SheetScreen>
  );
}
