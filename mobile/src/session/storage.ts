import * as SecureStore from 'expo-secure-store';

/**
 * Device storage. iOS: Keychain via SecureStore (tokens never touch plain files).
 *
 * `get` resolves `null` only when the key is genuinely absent and **rejects** when the keychain can't be
 * read (e.g. the app was launched in the background before the first unlock): callers must never treat a
 * failed read as "no identity" and register a new device. Writes use `AFTER_FIRST_UNLOCK` so a token is
 * readable whenever the phone has been unlocked once since boot.
 */
const OPTIONS: SecureStore.SecureStoreOptions = { keychainAccessible: SecureStore.AFTER_FIRST_UNLOCK };

// Items written by older builds keep their original accessibility (an update never changes it): the first
// write of a key per launch re-creates the item with the new attribute.
const upgraded = new Set<string>();

export class StorageUnavailableError extends Error {
  constructor(cause: unknown) {
    super(`storage_unavailable: ${cause instanceof Error ? cause.message : String(cause)}`);
    this.name = 'StorageUnavailableError';
  }
}

export const storage = {
  async get(key: string): Promise<string | null> {
    try {
      return await SecureStore.getItemAsync(key, OPTIONS);
    } catch (e) {
      throw new StorageUnavailableError(e);
    }
  },
  /** Synchronous read for small preferences needed before the first render; `null` when absent or unreadable. */
  getSync(key: string): string | null {
    try {
      return SecureStore.getItem(key, OPTIONS);
    } catch {
      return null;
    }
  },
  async set(key: string, value: string): Promise<void> {
    try {
      if (!upgraded.has(key)) {
        upgraded.add(key);
        await SecureStore.deleteItemAsync(key, OPTIONS).catch(() => undefined);
      }
      await SecureStore.setItemAsync(key, value, OPTIONS);
    } catch (e) {
      if (__DEV__) console.warn('[storage] write failed', key, e);
    }
  },
  remove: (key: string) => SecureStore.deleteItemAsync(key, OPTIONS).catch(() => undefined),
};
