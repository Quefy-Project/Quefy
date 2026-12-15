import { useMemo } from 'react';

import { isApiError } from '@/api/client';
import { api } from '@/api/endpoints';
import { errorCode, errorMessage } from '@/api/errors';
import type { CatalogTrackDto, Guid, QueueItemDto, ReactionKind } from '@/api/types';
import { t } from '@/i18n';
import { uuid } from '@/lib/uuid';
import { haptics } from '@/lib/haptics';
import { useSession } from '@/session/session';
import { toast } from '@/ui/Toast';

import { sendReaction } from './reactions';
import { itemToastKey, selfActions, useRoomStore } from './roomStore';

/** What happened to an add (see `add`). */
export type AddResult = 'queued' | 'held' | 'offVibe' | 'duplicate' | 'failed';

/** Optional hooks for `add` (the search tab uses them for the add cooldown and "Add All"). */
export interface AddOptions {
  /** Sees the error before its toast, e.g. to honour `retryAfterSeconds` of `add_cooldown`. */
  onError?: (e: unknown) => void;
  /** No success toast/haptic: the caller sums up (warnings and errors still show). */
  quiet?: boolean;
}

const resync = (roomId: Guid) => {
  api.queue(roomId).then((q) => useRoomStore.getState().applyQueue(q)).catch(() => undefined);
};

let skipInFlight = false;

// One idempotency key per (room, track) add attempt, reused on retry after a network error.
const pendingAddKeys = new Map<string, string>();

/** Room commands with optimistic UI, haptics and localized error toasts. */
export function useRoomActions() {
  const roomId = useRoomStore((s) => s.roomId);
  const { user } = useSession();

  return useMemo(() => {
    const rid = roomId ?? '';
    const fail = (e: unknown) => {
      haptics.error();
      toast.error(errorMessage(e));
    };

    const vote = async (item: QueueItemDto, value: 1 | -1 | 0) => {
      if (!user) return;
      if (item.addedBy.id === user.id) {
        toast.show({ message: t('item.ownTrack'), icon: 'info.circle' });
        return;
      }
      haptics.selection();
      useRoomStore.getState().optimisticVote(item.id, user.id, value);
      try {
        await api.vote(rid, item.id, value);
      } catch (e) {
        fail(e);
        resync(rid);
      }
    };

    const voteById = async (itemId: Guid, value: 1 | -1 | 0) => {
      const s = useRoomStore.getState();
      const item = s.queue?.items.find((i) => i.id === itemId) ?? s.queue?.awaitingApproval.find((i) => i.id === itemId);
      if (item) return vote(item, value);
      haptics.selection();
      try {
        await api.vote(rid, itemId, value);
        toast.success(t('notice.voted'), 'hand.thumbsup.fill');
      } catch (e) {
        fail(e);
      }
    };

    /**
     * Adds a catalog track. The result says what happened, so the row can show it: `queued`, `held`
     * (waiting for host approval), `offVibe` (queued but flagged), `duplicate` (already in the queue)
     * or `failed` (an error toast was shown).
     */
    const add = async (track: Pick<CatalogTrackDto, 'ref' | 'title'>, opts?: AddOptions): Promise<AddResult> => {
      const keyId = `${rid}:${track.ref}`;
      const key = pendingAddKeys.get(keyId) ?? uuid();
      pendingAddKeys.set(keyId, key);
      try {
        const item = await api.addTrack(rid, track.ref, key);
        pendingAddKeys.delete(keyId);
        if (!opts?.quiet) haptics.success();
        if (item.status === 'awaitingApproval') {
          toast.show({ message: t('notice.track_held_for_approval', { title: track.title }), icon: 'clock', tone: 'warning', key: itemToastKey(item.id) });
          return 'held';
        }
        if (item.vibe.verdict === 'off') {
          haptics.warning();
          toast.show({ message: t('notice.track_off_vibe', { title: track.title }), icon: 'exclamationmark.triangle.fill', tone: 'warning', key: itemToastKey(item.id) });
          return 'offVibe';
        }
        // Keyed: if it starts right away, the "playing now" notice replaces this banner instead of stacking.
        if (!opts?.quiet) toast.success(t('notice.added', { title: track.title }), undefined, itemToastKey(item.id));
        return 'queued';
      } catch (e) {
        opts?.onError?.(e);
        if (!(isApiError(e) && e.status === 0)) pendingAddKeys.delete(keyId);
        if (isApiError(e, 'track_already_queued')) {
          const existing = e.problem?.queueItemId as Guid | undefined;
          haptics.warning();
          toast.show({
            message: t('error.track_already_queued'),
            icon: 'music.note.list',
            tone: 'warning',
            action: existing ? { label: t('search.upvoteInstead'), onPress: () => voteById(existing, 1) } : undefined,
          });
          return 'duplicate';
        }
        fail(e);
        return 'failed';
      }
    };

    const run = (fn: () => Promise<unknown>, success?: () => void) => async () => {
      try {
        await fn();
        success?.();
      } catch (e) {
        fail(e);
        resync(rid);
      }
    };

    return {
      vote,
      add,
      remove: (item: QueueItemDto) => {
        haptics.impact();
        useRoomStore.getState().optimisticRemove(item.id);
        selfActions.mark(item.id);
        return run(() => api.removeItem(rid, item.id))();
      },
      pin: (item: QueueItemDto) => run(() => (item.isPinned ? api.unpin(rid, item.id) : api.pin(rid, item.id)), haptics.success)(),
      approve: (item: QueueItemDto) => run(() => api.approve(rid, item.id), haptics.success)(),
      reject: (item: QueueItemDto) => {
        selfActions.mark(item.id);
        return run(() => api.reject(rid, item.id), haptics.impact)();
      },
      skipVote: async (voted: boolean) => {
        // One request at a time: a double tap must not send POST then DELETE (or two POSTs).
        if (skipInFlight) return;
        skipInFlight = true;
        haptics.impact();
        try {
          if (voted) await api.unskipVote(rid);
          else useRoomStore.getState().applySkip(await api.skipVote(rid));
        } catch (e) {
          fail(e);
          resync(rid);
        } finally {
          skipInFlight = false;
        }
      },
      command: async (cmd: 'play' | 'pause' | 'skip' | 'previous') => {
        haptics.impact();
        const before = useRoomStore.getState().playback;
        // Skip/previous end the current song: its owner's "skipped by the host" notice would be your own echo.
        if (cmd === 'skip' || cmd === 'previous') selfActions.mark(before?.current?.id);
        // Play/pause flips the icon immediately; the server echo confirms it (and a failure rolls it back).
        if (before && (cmd === 'play' || cmd === 'pause')) useRoomStore.setState({ playback: { ...before, isPlaying: cmd === 'play' }, playbackAt: Date.now() });
        try {
          await api.command(rid, cmd);
        } catch (e) {
          if (before && (cmd === 'play' || cmd === 'pause')) useRoomStore.setState({ playback: before });
          fail(e);
          resync(rid);
        }
      },
      /**
       * Sends a live reaction to everyone in the room (light haptic). Never throws and never toasts:
       * the server drops bursts silently, and an offline room already shows its connection state.
       * Resolves `true` when the reaction went out.
       */
      react: async (kind: ReactionKind): Promise<boolean> => {
        haptics.light();
        try {
          await sendReaction(rid, kind);
          return true;
        } catch (e) {
          if (__DEV__ && errorCode(e) !== 'rate_limited' && errorCode(e) !== 'not_connected') console.warn('[reactions] send failed', e);
          return false;
        }
      },
    };
  }, [roomId, user]);
}
