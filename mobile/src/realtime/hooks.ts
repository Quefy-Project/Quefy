import { useLocalSearchParams } from 'expo-router';
import { useEffect, useState } from 'react';

import type { QueueItemDto, RoomRole } from '@/api/types';
import { useSession } from '@/session/session';

import { useRoomStore } from './roomStore';

/** My role in the current room: live from the members list, else from the snapshot. */
export function useMyRole(): RoomRole {
  const { user } = useSession();
  const snapshotRole = useRoomStore((s) => s.snapshotRole);
  const live = useRoomStore((s) => s.members?.members.find((m) => m.userId === user?.id)?.role);
  return live ?? snapshotRole;
}

export function useIsModerator() {
  const role = useMyRole();
  return role === 'host' || role === 'coHost';
}

export function useIsOwner() {
  const { user } = useSession();
  return useRoomStore((s) => !!user && s.room?.hostUserId === user.id);
}

/**
 * The current time (epoch ms), refreshed every `ms` while `active`. Components read the clock from here
 * instead of calling Date.now() during render, which the React Compiler treats as impure.
 */
export function useTicker(ms: number, active: boolean) {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    if (!active) return;
    const tick = () => setNow(Date.now());
    const first = setTimeout(tick, 0);
    const id = setInterval(tick, ms);
    return () => {
      clearTimeout(first);
      clearInterval(id);
    };
  }, [ms, active]);
  return now;
}

/** Live playback position (ms), interpolated from the last `playback` event. */
export function usePlaybackPosition(intervalMs = 500) {
  const playback = useRoomStore((s) => s.playback);
  const at = useRoomStore((s) => s.playbackAt);
  const playing = !!playback?.isPlaying && !!playback.current;
  const now = useTicker(intervalMs, playing);
  if (!playback) return { positionMs: 0, durationMs: 0, playing: false };
  const durationMs = playback.durationMs || playback.current?.track.durationMs || 0;
  const elapsed = playing ? Math.max(0, now - at) : 0;
  const positionMs = Math.min(durationMs || Infinity, Math.max(0, playback.positionMs + elapsed));
  return { positionMs, durationMs, playing };
}

export function useQueueItem(itemId: string | undefined): QueueItemDto | null {
  return useRoomStore((s) => {
    if (!itemId) return null;
    if (s.playback?.current?.id === itemId) return s.playback.current;
    return s.queue?.items.find((i) => i.id === itemId) ?? s.queue?.awaitingApproval.find((i) => i.id === itemId) ?? null;
  });
}

export function myVote(item: QueueItemDto, userId: string | undefined): 1 | -1 | 0 {
  if (!userId) return 0;
  if (item.upvoterIds.includes(userId)) return 1;
  if (item.downvoterIds.includes(userId)) return -1;
  return 0;
}

const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/**
 * The current room id. Route params are only trusted when they look like a GUID: from the Party tab the
 * parent `[roomId]` param isn't always forwarded, which sent `/rooms/undefined/…` (a bare 404, "That isn't
 * available any more") for End Party, Rules and Recently Played. The store always knows the joined room.
 */
export function useRoomId(): string {
  const param = useLocalSearchParams<{ roomId?: string | string[] }>().roomId;
  const fromParam = Array.isArray(param) ? param[0] : param;
  const stored = useRoomStore((s) => s.roomId);
  if (fromParam && GUID.test(fromParam)) return fromParam;
  if (__DEV__ && !stored) console.warn('[useRoomId] no room id', fromParam);
  return stored ?? '';
}
