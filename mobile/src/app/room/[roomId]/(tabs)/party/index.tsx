import { Stack, router } from 'expo-router';
import { Platform, ScrollView, View } from 'react-native';

import { api } from '@/api/endpoints';
import { errorMessage } from '@/api/errors';
import type { MemberDto } from '@/api/types';
import { InviteCard } from '@/components/InviteCard';
import { ConnectionPill, tabBottomPadding } from '@/components/RoomBits';
import { t } from '@/i18n';
import { confirmDestructive, shareInvite } from '@/lib/dialogs';
import { haptics } from '@/lib/haptics';
import { isPresetKey } from '@/lib/vibes';
import { useIsModerator, useIsOwner, useRoomId } from '@/realtime/hooks';
import { useRoomStore } from '@/realtime/roomStore';
import { useSession } from '@/session/session';
import { stopPreviewSpeaker, useSpeakerState } from '@/speaker/previewSpeaker';
import { useTheme } from '@/theme/theme';
import { ActionMenu, type MenuAction } from '@/ui/ActionMenu';
import { Avatar } from '@/ui/Avatar';
import { IconButton } from '@/ui/Button';
import { Icon } from '@/ui/Icon';
import { Row, Section } from '@/ui/List';
import { contentWidth, LargeTitle } from '@/ui/Screen';
import { Text } from '@/ui/Text';
import { toast } from '@/ui/Toast';

function RoleBadge({ role }: { role: MemberDto['role'] }) {
  const { colors } = useTheme();
  if (role === 'guest') return null;
  const color = role === 'host' ? colors.orange : colors.accent;
  return (
    <View style={{ flexDirection: 'row', alignItems: 'center', gap: 4, height: 22, paddingHorizontal: 8, borderRadius: 11, backgroundColor: colors.fill3 }}>
      <Icon name={role === 'host' ? 'crown.fill' : 'person.fill'} size={11} color={color} />
      <Text variant="caption1" tone="inherit" style={{ color, fontWeight: '600' }}>
        {t(`role.${role}`)}
      </Text>
    </View>
  );
}

export default function PartyScreen() {
  const roomId = useRoomId();
  const { colors } = useTheme();
  const { user } = useSession();
  const room = useRoomStore((s) => s.room);
  const members = useRoomStore((s) => s.members);
  const playback = useRoomStore((s) => s.playback);
  const vibe = useRoomStore((s) => s.vibe);
  const mod = useIsModerator();
  const owner = useIsOwner();
  const hereSpeaker = useSpeakerState((s) => s.roomId === roomId);

  const speaker = playback?.speaker;
  const vibeName = vibe?.vibe ? (isPresetKey(vibe.vibe.presetKey) ? t(`preset.${vibe.vibe.presetKey}`) : vibe.vibe.profile.name) : t('party.vibeNone');
  const sorted = [...(members?.members ?? [])].sort(
    (a, b) =>
      (b.role === 'host' ? 2 : b.role === 'coHost' ? 1 : 0) - (a.role === 'host' ? 2 : a.role === 'coHost' ? 1 : 0) ||
      Number(b.isOnline) - Number(a.isOnline) ||
      a.displayName.localeCompare(b.displayName),
  );

  const memberActions = (m: MemberDto): MenuAction[] => {
    const run = async (fn: () => Promise<unknown>) => {
      try {
        await fn();
        haptics.success();
      } catch (e) {
        haptics.error();
        toast.error(errorMessage(e));
      }
    };
    return [
      {
        id: 'role',
        title: m.role === 'coHost' ? t('party.makeGuest') : t('party.makeCoHost'),
        icon: m.role === 'coHost' ? 'person.badge.minus' : 'crown.fill',
        hidden: !owner || m.role === 'host',
        onPress: () => run(() => api.setRole(roomId, m.userId, m.role === 'coHost' ? 'guest' : 'coHost')),
      },
      {
        id: 'remove',
        title: t('party.removeMember'),
        icon: 'person.badge.minus',
        destructive: true,
        hidden: m.role === 'host',
        onPress: async () => {
          if (await confirmDestructive(t('party.removeConfirm', { name: m.displayName }), '', t('party.removeMember')))
            run(() => api.removeMember(roomId, m.userId, false));
        },
      },
      {
        id: 'ban',
        title: t('party.banMember'),
        icon: 'nosign',
        destructive: true,
        hidden: m.role === 'host',
        onPress: async () => {
          if (await confirmDestructive(t('party.banConfirm', { name: m.displayName }), '', t('party.banMember')))
            run(() => api.removeMember(roomId, m.userId, true));
        },
      },
    ];
  };

  const leave = async () => {
    const ending = owner;
    const ok = await confirmDestructive(
      ending ? t('party.endConfirmTitle') : t('party.leaveConfirmTitle'),
      ending ? t('party.endConfirmBody') : t('party.leaveConfirmBody'),
      ending ? t('party.end') : t('party.leave'),
    );
    if (!ok) return;
    try {
      if (ending) await api.endRoom(roomId);
      else await api.leaveRoom(roomId);
      // Only stop the speaker once leaving/ending succeeded: a failed request must not silence the party.
      if (hereSpeaker) await stopPreviewSpeaker();
      haptics.success();
      if (ending) router.replace({ pathname: '/recap/[roomId]', params: { roomId } });
      else router.replace('/');
    } catch (e) {
      haptics.error();
      toast.error(errorMessage(e));
    }
  };

  return (
    <>
      <Stack.Screen options={{ title: t('party.title') }} />
      {Platform.OS === 'ios' ? (
        <Stack.Toolbar placement="right">
          <Stack.Toolbar.Button icon="square.and.arrow.up" accessibilityLabel={t('common.share')} onPress={() => room && shareInvite(room.inviteUrl)} />
        </Stack.Toolbar>
      ) : null}

      <ScrollView contentInsetAdjustmentBehavior="automatic" contentContainerStyle={{ paddingBottom: tabBottomPadding }} style={{ backgroundColor: colors.grouped }}>
        <View style={contentWidth}>
          <LargeTitle
            title={t('party.title')}
            subtitle={room?.name}
            trailing={room ? <IconButton icon="square.and.arrow.up" label={t('common.share')} onPress={() => shareInvite(room.inviteUrl)} /> : undefined}
          />
          <ConnectionPill />
          {Platform.OS === 'ios' && room ? (
            <Text variant="subhead" tone="secondary" style={{ marginHorizontal: 20, marginBottom: 12 }} numberOfLines={1}>
              {room.name}
            </Text>
          ) : null}

          <InviteCard roomId={roomId} compact />

          <Section header={t('party.playback')}>
            <Row
              title={t('party.speaker')}
              icon="hifispeaker.fill"
              iconColor={speaker?.isOnline ? colors.green : colors.orange}
              detail={speaker ? (speaker.isOnline ? speaker.name : t('speaker.offline')) : t('party.speakerNone')}
              chevron
              separatorInset={60}
              onPress={() => router.push(`/room/${roomId}/speaker`)}
            />
            <Row
              title={t('party.vibe')}
              icon="sparkles"
              iconColor={colors.purple}
              detail={vibeName}
              subtitle={vibe ? t(`vibe.policy.${vibe.policy}.s`) : undefined}
              chevron
              separatorInset={60}
              onPress={() => router.push(`/room/${roomId}/vibe`)}
            />
            {mod ? (
              <Row
                title={t('party.rules')}
                icon="slider.horizontal.3"
                iconColor={colors.gray}
                chevron
                separatorInset={60}
                onPress={() => router.push(`/room/${roomId}/rules`)}
              />
            ) : null}
            <Row title={t('party.history')} icon="clock.arrow.circlepath" iconColor={colors.blue} chevron onPress={() => router.push(`/room/${roomId}/history`)} />
          </Section>

          <Section
            header={
              <View style={{ flexDirection: 'row', alignItems: 'baseline', marginBottom: 8, marginLeft: 4, gap: 8 }}>
                <Text variant="headline" accessibilityRole="header">
                  {t('party.people')}
                </Text>
                <Text variant="footnote" tone="secondary">
                  {t('party.online', { count: members?.activeListeners ?? 0 })}
                </Text>
              </View>
            }>
            {sorted.map((m) => {
              const me = m.userId === user?.id;
              const canModerate = mod && !me && m.role !== 'host' && (owner || m.role === 'guest');
              return (
                <Row
                  key={m.userId}
                  title={me ? `${m.displayName} (${t('common.you')})` : m.displayName}
                  subtitle={t('party.tracksAdded', { count: m.tracksAdded })}
                  leading={<Avatar name={m.displayName} color={m.avatarColor} size={38} online={m.isOnline} />}
                  separatorInset={68}
                  trailing={
                    <View style={{ flexDirection: 'row', alignItems: 'center', gap: 6 }}>
                      <RoleBadge role={m.role} />
                      {canModerate ? (
                        <ActionMenu actions={memberActions(m)} title={m.displayName}>
                          <View style={{ width: 36, height: 36, alignItems: 'center', justifyContent: 'center' }} accessibilityLabel={t('common.more')}>
                            <Icon name="ellipsis" size={18} color={colors.label2} />
                          </View>
                        </ActionMenu>
                      ) : null}
                    </View>
                  }
                />
              );
            })}
          </Section>

          <Section>
            <Row title={owner ? t('party.end') : t('party.leave')} icon="rectangle.portrait.and.arrow.right" iconColor={colors.red} destructive onPress={leave} />
          </Section>
        </View>
      </ScrollView>
    </>
  );
}
