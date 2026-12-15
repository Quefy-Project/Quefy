import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr';
import { AppState } from 'react-native';

import { auth } from '@/api/client';
import { errorCode } from '@/api/errors';
import type {
  Guid,
  MembersDto,
  NoticeDto,
  PlaybackDto,
  QueueDto,
  ReactionDto,
  RoomDto,
  RoomSnapshotDto,
  VibeStateDto,
} from '@/api/types';
import { API_BASE } from '@/lib/config';

import { reactions, setReactionSender } from './reactions';
import { notices, useRoomStore } from './roomStore';

const FATAL = new Set(['not_room_member', 'banned_from_room', 'room_not_found']);
const backoff = (attempt: number) => Math.min(10_000, 500 * 2 ** attempt) + Math.random() * 400;

/**
 * One SignalR connection to `/hubs/room` for the room on screen. Calls `JoinRoom` after every
 * (re)connect and replaces the snapshot, then applies versioned events to the room store.
 */
let retryNow: (() => void) | null = null;
/** Reconnect immediately (the "Can't connect" retry button). */
export const retryRoomConnection = () => retryNow?.();

export function connectRoom(roomId: Guid): () => void {
  const store = useRoomStore.getState;
  let stopped = false;
  let retryTimer: ReturnType<typeof setTimeout> | null = null;
  let attempt = 0;

  const connection: HubConnection = new HubConnectionBuilder()
    .withUrl(`${API_BASE}/hubs/room`, { accessTokenFactory: () => auth.accessToken() })
    .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (ctx) => backoff(ctx.previousRetryCount) })
    // Drops and retries surface through the connection state; SignalR's own console errors would
    // only raise Expo's error overlay on every network blip.
    .configureLogging(LogLevel.Critical)
    .build();
  connection.serverTimeoutInMilliseconds = 30_000;
  connection.keepAliveIntervalInMilliseconds = 10_000;

  const isCurrent = () => !stopped && store().roomId === roomId;

  connection.on('queue', (q: QueueDto) => isCurrent() && store().applyQueue(q));
  connection.on('playback', (p: PlaybackDto) => isCurrent() && store().applyPlayback(p));
  connection.on('members', (m: MembersDto) => isCurrent() && store().applyMembers(m));
  connection.on('room', (r: RoomDto) => isCurrent() && store().applyRoom(r));
  connection.on('vibe', (v: VibeStateDto) => isCurrent() && store().applyVibe(v));
  connection.on('ended', (e: { roomId: Guid }) => {
    if (isCurrent() && e.roomId === roomId) store().setEnded();
  });
  connection.on('notice', (n: NoticeDto) => {
    if (!isCurrent() || n.roomId !== roomId) return;
    notices.emit(n);
    if (n.kind === 'removed_from_room') store().setFatal(n.detail === 'banned' ? 'banned_from_room' : 'not_room_member');
  });
  // Live reactions: ephemeral, fanned out to whoever renders them (Now Playing, queue hero).
  connection.on('reaction', (r: ReactionDto) => {
    if (isCurrent() && r.roomId === roomId) reactions.emit(r);
  });
  setReactionSender((rid, kind) => {
    if (rid !== roomId || connection.state !== HubConnectionState.Connected) return Promise.reject(new Error('not_connected'));
    return connection.invoke('React', rid, kind);
  });

  const join = async () => {
    const snapshot = await connection.invoke<RoomSnapshotDto>('JoinRoom', roomId);
    if (isCurrent()) {
      store().applySnapshot(snapshot);
      store().setConnection('connected');
    }
  };

  const scheduleRestart = () => {
    if (stopped) return;
    if (retryTimer) clearTimeout(retryTimer);
    retryTimer = setTimeout(start, backoff(attempt++));
  };

  async function start() {
    if (stopped) return;
    try {
      if (connection.state === HubConnectionState.Disconnected) {
        store().setConnection(attempt === 0 ? 'connecting' : 'reconnecting');
        await connection.start();
      }
      await join();
      attempt = 0;
    } catch (e) {
      const code = errorCode(e);
      if (code && FATAL.has(code)) {
        store().setFatal(code);
        await connection.stop().catch(() => undefined);
        return;
      }
      if (isCurrent()) store().setConnection('reconnecting');
      scheduleRestart();
    }
  }

  connection.onreconnecting(() => isCurrent() && store().setConnection('reconnecting'));
  connection.onreconnected(() => {
    join().catch((e) => {
      const code = errorCode(e);
      if (code && FATAL.has(code)) {
        store().setFatal(code);
        return;
      }
      // A transient JoinRoom failure on a live socket would leave us 'reconnecting' forever: start over.
      if (isCurrent()) store().setConnection('reconnecting');
      connection.stop().catch(() => undefined);
    });
  });
  // Automatic reconnect gave up (or the server closed us): keep trying with our own backoff.
  connection.onclose(() => {
    if (!stopped && !store().fatal) {
      store().setConnection('reconnecting');
      scheduleRestart();
    }
  });

  // iOS suspends sockets in the background; reconnect as soon as we're back.
  const appSub = AppState.addEventListener('change', (s) => {
    if (s !== 'active' || stopped) return;
    attempt = 0;
    if (connection.state === HubConnectionState.Disconnected) scheduleRestart();
    // iOS may have frozen the socket while SignalR still says Connected: resync the snapshot.
    else if (connection.state === HubConnectionState.Connected) join().catch(() => connection.stop().catch(() => undefined));
  });

  retryNow = () => {
    if (stopped) return;
    attempt = 0;
    if (retryTimer) clearTimeout(retryTimer);
    if (connection.state === HubConnectionState.Disconnected) start();
    else join().catch(() => connection.stop().catch(() => undefined));
  };

  start();

  return () => {
    stopped = true;
    retryNow = null;
    setReactionSender(null);
    if (retryTimer) clearTimeout(retryTimer);
    appSub.remove();
    connection.stop().catch(() => undefined);
  };
}
