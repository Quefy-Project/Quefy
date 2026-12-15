import { Stack, useLocalSearchParams, useRouter } from 'expo-router';
import { useEffect } from 'react';

import { t, tMaybe } from '@/i18n';
import { haptics } from '@/lib/haptics';
import { sheetOptions } from '@/lib/navigation';
import { connectRoom } from '@/realtime/roomConnection';
import { itemToastKey, notices, selfActions, useRoomStore } from '@/realtime/roomStore';
import { stopPreviewSpeaker, useSpeakerState } from '@/speaker/previewSpeaker';
import { useTheme } from '@/theme/theme';
import { SystemBars } from '@/ui/SystemBars';
import { toast } from '@/ui/Toast';

/** Owns the room's realtime connection while any room screen is mounted. */
function useRoomLifecycle(roomId: string) {
  const router = useRouter();
  // Only this room's state counts: until `reset(roomId)` runs, the store still holds the previous room's.
  const fatal = useRoomStore((s) => (s.roomId === roomId ? s.fatal : null));
  const ended = useRoomStore((s) => s.roomId === roomId && s.ended);

  useEffect(() => {
    if (!roomId) return;
    useRoomStore.getState().reset(roomId);
    const stop = connectRoom(roomId);
    return () => {
      stop();
    };
  }, [roomId]);

  useEffect(() => {
    if (!ended) return;
    haptics.warning();
    toast.show({ message: t('notice.ended'), icon: 'party.popper.fill' });
    if (useSpeakerState.getState().roomId === roomId) stopPreviewSpeaker();
    if (router.canDismiss()) router.dismissAll();
    router.replace({ pathname: '/recap/[roomId]', params: { roomId } });
  }, [ended, roomId, router]);

  useEffect(() => {
    if (!fatal) return;
    const code = useRoomStore.getState().room?.code;
    if (useSpeakerState.getState().roomId === roomId) stopPreviewSpeaker();
    if (fatal === 'banned_from_room') {
      haptics.error();
      toast.error(t('error.banned_from_room'));
      router.replace('/');
    } else if (fatal === 'room_not_found') {
      toast.error(t('error.room_not_found'));
      router.replace('/');
    } else {
      // Not (or no longer) a member: go through the join preview.
      router.replace(code ? `/join/${code}` : '/');
    }
  }, [fatal, roomId, router]);
}

/** Personal notices from the server (your song is playing, was skipped, is off the vibe, …) as toasts. */
function useRoomNotices(roomId: string) {
  useEffect(
    () =>
      notices.subscribe((n) => {
        if (n.roomId !== roomId) return;
        // You skipped / removed / rejected it yourself a moment ago: the notice is your own echo.
        if (n.kind !== 'track_playing' && selfActions.has(n.itemId)) return;
        const title = n.trackTitle ?? '';
        // Same banner per song: "Added “X”" becomes "“X” is playing now" instead of a second toast.
        const key = n.itemId ? itemToastKey(n.itemId) : undefined;
        switch (n.kind) {
          case 'track_playing':
            haptics.success();
            toast.show({ message: t('notice.track_playing', { title }), icon: 'music.note', tone: 'success', key });
            return;
          case 'track_approved':
            toast.success(t('notice.track_approved', { title }), undefined, key);
            return;
          case 'track_off_vibe':
          case 'track_held_for_approval': {
            // detail = the vibe judge's reason
            haptics.warning();
            const message = t(`notice.${n.kind}`, { title });
            toast.show({ message: n.detail ? `${message}: ${n.detail}` : message, icon: 'exclamationmark.triangle.fill', tone: 'warning', duration: 6000, key });
            return;
          }
          case 'track_skipped':
            toast.show({ message: tMaybe(`notice.track_skipped.${n.detail}`, { title }) ?? t('notice.track_skipped', { title }), icon: 'forward.fill', key });
            return;
          case 'role_changed': {
            const role = ({ CoHost: 'coHost', Host: 'host', Guest: 'guest' } as Record<string, string>)[n.detail ?? ''] ?? 'guest';
            haptics.success();
            toast.show({ message: t('notice.role_changed', { role: (tMaybe(`role.${role}`) ?? role).toLocaleLowerCase() }), icon: 'crown.fill' });
            return;
          }
          case 'removed_from_room':
            // Bans are announced by the fatal-error handler.
            if (n.detail !== 'banned') toast.show({ message: t('notice.removed_from_room'), icon: 'person.badge.minus', tone: 'error' });
            return;
          default: {
            const message = tMaybe(`notice.${n.kind}`, { title });
            if (message) toast.show({ message, icon: 'info.circle' });
          }
        }
      }),
    [roomId],
  );
}

export default function RoomLayout() {
  const { roomId } = useLocalSearchParams<{ roomId: string }>();
  const { colors, dark } = useTheme();
  useRoomLifecycle(roomId);
  useRoomNotices(roomId);

  return (
    <>
      {/* Welcome (a dark poster) stays mounted under the room: the room declares its own bars. */}
      <SystemBars style={dark ? 'light' : 'dark'} background={colors.bg} />
      <Stack screenOptions={{ headerShown: false, contentStyle: { backgroundColor: colors.bg } }}>
        <Stack.Screen name="(tabs)" />
        <Stack.Screen name="now-playing" options={{ ...sheetOptions(colors, [1]), contentStyle: { backgroundColor: '#101018' } }} />
        <Stack.Screen name="item/[itemId]" options={sheetOptions(colors, [0.66, 1])} />
        <Stack.Screen name="invite" options={sheetOptions(colors, [0.86, 1])} />
        <Stack.Screen name="speaker" options={sheetOptions(colors, [0.8, 1])} />
        <Stack.Screen name="vibe" options={sheetOptions(colors, [1])} />
        <Stack.Screen name="rules" options={sheetOptions(colors, [1])} />
        <Stack.Screen name="history" options={sheetOptions(colors, [0.66, 1])} />
      </Stack>
    </>
  );
}
