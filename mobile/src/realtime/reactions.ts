import type { Guid, ReactionDto, ReactionKind } from '@/api/types';

export type { ReactionDto, ReactionKind } from '@/api/types';

/** Order of the reaction tray (SF Symbols, not emoji: see `REACTION_LOOK` in the UI). */
export const REACTION_KINDS: ReactionKind[] = ['heart', 'fire', 'clap', 'party', 'wow'];

type Listener = (r: ReactionDto) => void;
type Sender = (roomId: Guid, kind: ReactionKind) => Promise<void>;

const listeners = new Set<Listener>();
let sender: Sender | null = null;

/**
 * Live reactions (ephemeral, never stored): the room hub's `reaction` event fans out through
 * `reactions.emit`; screens subscribe to float them over Now Playing.
 */
export const reactions = {
  emit(r: ReactionDto) {
    listeners.forEach((l) => l(r));
  },
  subscribe(listener: Listener) {
    listeners.add(listener);
    return () => {
      listeners.delete(listener);
    };
  },
};

/** Wired by `roomConnection` to `connection.invoke('React', roomId, kind)` while a room is connected. */
export function setReactionSender(fn: Sender | null) {
  sender = fn;
}

/** Sends a reaction to everyone in the room. Rejects when the room isn't connected. */
export async function sendReaction(roomId: Guid, kind: ReactionKind): Promise<void> {
  if (!sender) throw new Error('not_connected');
  await sender(roomId, kind);
}
