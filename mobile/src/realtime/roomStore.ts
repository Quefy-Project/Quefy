import { create } from 'zustand';

import type {
  Guid,
  MembersDto,
  NoticeDto,
  PlaybackDto,
  QueueDto,
  QueueItemDto,
  RoomDto,
  RoomRole,
  RoomSnapshotDto,
  SkipStatusDto,
  VibeStateDto,
} from '@/api/types';

export type ConnectionState = 'connecting' | 'connected' | 'reconnecting' | 'disconnected';

export interface RoomState {
  roomId: Guid | null;
  connection: ConnectionState;
  /** A fatal hub error (`not_room_member`, `banned_from_room`, `room_not_found`). */
  fatal: string | null;
  ended: boolean;
  room: RoomDto | null;
  snapshotRole: RoomRole;
  members: MembersDto | null;
  queue: QueueDto | null;
  playback: PlaybackDto | null;
  /** Local clock time when `playback` arrived, for progress interpolation without clock skew. */
  playbackAt: number;
  vibe: VibeStateDto | null;

  reset: (roomId: Guid | null) => void;
  setConnection: (c: ConnectionState) => void;
  setFatal: (code: string) => void;
  setEnded: () => void;
  applySnapshot: (s: RoomSnapshotDto) => void;
  applyQueue: (q: QueueDto) => void;
  applyPlayback: (p: PlaybackDto) => void;
  applyMembers: (m: MembersDto) => void;
  applyRoom: (r: RoomDto) => void;
  applyVibe: (v: VibeStateDto) => void;
  /** Skip-vote status from a REST response (keeps the playback clock untouched). */
  applySkip: (skip: SkipStatusDto) => void;
  /** Optimistic vote; the next `queue` event from the server replaces it. */
  optimisticVote: (itemId: Guid, userId: Guid, value: 1 | -1 | 0) => void;
  optimisticRemove: (itemId: Guid) => void;
}

const empty = {
  connection: 'connecting' as ConnectionState,
  fatal: null,
  ended: false,
  room: null,
  snapshotRole: 'guest' as RoomRole,
  members: null,
  queue: null,
  playback: null,
  playbackAt: 0,
  vibe: null,
};

/** Apply only events at or after the version already shown (events can arrive out of order). */
const newer = <T extends { version: number }>(incoming: T, current: T | null) =>
  !current || incoming.version >= current.version;

function voteOn(item: QueueItemDto, userId: Guid, value: 1 | -1 | 0): QueueItemDto {
  const wasUp = item.upvoterIds.includes(userId);
  const wasDown = item.downvoterIds.includes(userId);
  const upvoterIds = item.upvoterIds.filter((id) => id !== userId);
  const downvoterIds = item.downvoterIds.filter((id) => id !== userId);
  if (value === 1) upvoterIds.push(userId);
  if (value === -1) downvoterIds.push(userId);
  return {
    ...item,
    upvoterIds,
    downvoterIds,
    upvotes: item.upvotes - (wasUp ? 1 : 0) + (value === 1 ? 1 : 0),
    downvotes: item.downvotes - (wasDown ? 1 : 0) + (value === -1 ? 1 : 0),
  };
}

export const useRoomStore = create<RoomState>((set) => ({
  roomId: null,
  ...empty,

  reset: (roomId) => set({ roomId, ...empty }),
  setConnection: (connection) => set({ connection }),
  setFatal: (fatal) => set({ fatal }),
  setEnded: () => set({ ended: true }),

  applySnapshot: (s) =>
    set((st) => ({
      room: s.room,
      snapshotRole: s.myRole,
      members: s.members,
      queue: s.queue,
      playback: s.playback,
      playbackAt: Date.now(),
      vibe: s.vibe,
      ended: st.ended || s.room.status === 'ended',
    })),
  applyQueue: (q) => set((st) => (newer(q, st.queue) ? { queue: q } : {})),
  applyPlayback: (p) => set((st) => (newer(p, st.playback) ? { playback: p, playbackAt: Date.now() } : {})),
  applyMembers: (m) => set((st) => (newer(m, st.members) ? { members: m } : {})),
  applyRoom: (r) =>
    set((st) => (newer(r, st.room) ? { room: r, ended: st.ended || r.status === 'ended' } : {})),
  applyVibe: (v) => set((st) => (newer(v, st.vibe) ? { vibe: v } : {})),
  applySkip: (skip) => set((st) => (st.playback ? { playback: { ...st.playback, skip } } : {})),

  optimisticVote: (itemId, userId, value) =>
    set((st) => {
      if (!st.queue) return {};
      const map = (items: QueueItemDto[]) => items.map((i) => (i.id === itemId ? voteOn(i, userId, value) : i));
      return { queue: { ...st.queue, items: map(st.queue.items), awaitingApproval: map(st.queue.awaitingApproval) } };
    }),
  optimisticRemove: (itemId) =>
    set((st) => {
      if (!st.queue) return {};
      return {
        queue: {
          ...st.queue,
          items: st.queue.items.filter((i) => i.id !== itemId),
          awaitingApproval: st.queue.awaitingApproval.filter((i) => i.id !== itemId),
        },
      };
    }),
}));

// ───────────────────────── notices (personal toasts) ─────────────────────────

type NoticeListener = (n: NoticeDto) => void;
const noticeListeners = new Set<NoticeListener>();

export const notices = {
  emit: (n: NoticeDto) => noticeListeners.forEach((l) => l(n)),
  subscribe: (l: NoticeListener) => {
    noticeListeners.add(l);
    return () => {
      noticeListeners.delete(l);
    };
  },
};

/** Toasts about one queue item share this key, so "Added" → "playing now" / "off the vibe" update one banner. */
export const itemToastKey = (itemId: Guid) => `item:${itemId}`;

const ownActions = new Map<Guid, number>();
/**
 * Items this device just skipped, removed or rejected. The server's notice about them ("“X” was skipped by
 * the host") is then an echo of what you did yourself, not news: the room layout drops it.
 */
export const selfActions = {
  mark: (itemId: Guid | null | undefined) => {
    if (itemId) ownActions.set(itemId, Date.now() + 15_000);
  },
  has: (itemId: Guid | null | undefined) => {
    const until = itemId ? ownActions.get(itemId) : undefined;
    if (until === undefined) return false;
    if (until < Date.now()) ownActions.delete(itemId!);
    return until >= Date.now();
  },
};
