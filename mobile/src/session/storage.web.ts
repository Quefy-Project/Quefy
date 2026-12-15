/** Web storage: localStorage (documented, accepted risk for anonymous guest tokens). */
export class StorageUnavailableError extends Error {
  constructor(cause: unknown) {
    super(`storage_unavailable: ${cause instanceof Error ? cause.message : String(cause)}`);
    this.name = 'StorageUnavailableError';
  }
}

const safe = <T,>(fn: () => T, fallback: T): T => {
  try {
    return fn();
  } catch {
    return fallback;
  }
};

export const storage = {
  get: async (key: string): Promise<string | null> => {
    try {
      return window.localStorage.getItem(key);
    } catch (e) {
      throw new StorageUnavailableError(e);
    }
  },
  getSync: (key: string): string | null => safe(() => window.localStorage.getItem(key), null),
  set: async (key: string, value: string): Promise<void> => safe(() => window.localStorage.setItem(key, value), undefined),
  remove: async (key: string): Promise<void> => safe(() => window.localStorage.removeItem(key), undefined),
};
