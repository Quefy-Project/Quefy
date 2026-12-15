import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useMemo,
  useRef,
  useState,
  type PropsWithChildren,
} from 'react';

import { auth, isApiError } from '@/api/client';
import { api } from '@/api/endpoints';
import type { UserDto } from '@/api/types';
import { lang, t } from '@/i18n';
import { AVATAR_COLORS } from '@/theme/palette';

import { storage } from './storage';

const PROFILE_KEY = 'quefy.profile';

interface StoredProfile {
  displayName: string;
  avatarColor: string;
  /** The person chose this name themselves (otherwise it's a generated "Guest 1234"). */
  confirmed: boolean;
}

type Status = 'loading' | 'ready' | 'offline';

interface Session {
  status: Status;
  user: UserDto | null;
  /** False until the person has picked a name (we ask inline before joining). */
  nameConfirmed: boolean;
  updateProfile: (p: { displayName: string; avatarColor: string }) => Promise<void>;
  retry: () => void;
}

const SessionContext = createContext<Session | null>(null);

function generatedProfile(): StoredProfile {
  const n = 1000 + Math.floor(Math.random() * 9000);
  return {
    displayName: t('profile.defaultName', { n }),
    avatarColor: AVATAR_COLORS[Math.floor(Math.random() * AVATAR_COLORS.length)],
    confirmed: false,
  };
}

async function readProfile(): Promise<StoredProfile | null> {
  const raw = await storage.get(PROFILE_KEY);
  if (!raw) return null;
  try {
    return JSON.parse(raw) as StoredProfile;
  } catch {
    return null;
  }
}

const writeProfile = (p: StoredProfile) => storage.set(PROFILE_KEY, JSON.stringify(p));

/**
 * Anonymous device identity: registers silently on first launch (a generated name the person can
 * change), keeps the rotating refresh token in secure storage, and re-registers if it's revoked.
 */
export function SessionProvider({ children }: PropsWithChildren) {
  const [status, setStatus] = useState<Status>('loading');
  const [user, setUser] = useState<UserDto | null>(null);
  const [profile, setProfile] = useState<StoredProfile | null>(null);
  const profileRef = useRef<StoredProfile | null>(null);
  const [attempt, setAttempt] = useState(0);

  const register = useCallback(async () => {
    const p = profileRef.current ?? generatedProfile();
    const res = await api.registerDevice({ displayName: p.displayName, avatarColor: p.avatarColor, locale: lang });
    await auth.apply(res);
    if (!profileRef.current) {
      profileRef.current = p;
      setProfile(p);
      await writeProfile(p);
    }
    return res;
  }, []);

  useEffect(() => auth.onUser(setUser), []);

  useEffect(() => {
    // The refresh token was definitively rejected: this identity is gone, register the device again.
    auth.setAuthLostHandler(register);
    return () => auth.setAuthLostHandler(null);
  }, [register]);

  useEffect(() => {
    let alive = true;
    (async () => {
      setStatus('loading');
      try {
        const stored = await readProfile();
        profileRef.current = stored;
        if (alive) setProfile(stored);

        const refresh = await auth.loadRefreshToken();
        if (refresh) {
          // Refreshes (or re-registers if the token was revoked), then loads the profile.
          const me = await api.me();
          if (alive) setUser(me);
        } else {
          const res = await register();
          if (alive) setUser(res.user);
        }
        if (alive) setStatus('ready');
      } catch (e) {
        if (!alive) return;
        // Only a definitive "this account doesn't exist" starts a fresh identity. Network errors, timeouts,
        // 429s, 5xx and a locked keychain keep the stored token: wiping it would orphan every party the
        // person hosted or joined. (A rejected refresh token is already handled inside the API client.)
        if (isApiError(e, 'user_not_found') || (isApiError(e) && e.status === 401 && e.code === 'unauthorized' && !auth.hasSession)) {
          try {
            await auth.clear();
            const res = await register();
            if (alive) {
              setUser(res.user);
              setStatus('ready');
            }
            return;
          } catch {
            /* fall through to offline */
          }
        }
        if (alive) setStatus('offline');
      }
    })();
    return () => {
      alive = false;
    };
  }, [attempt, register]);

  const updateProfile = useCallback(async (p: { displayName: string; avatarColor: string }) => {
    const next: StoredProfile = { displayName: p.displayName.trim(), avatarColor: p.avatarColor, confirmed: true };
    const me = await api.updateMe({ displayName: next.displayName, avatarColor: next.avatarColor, locale: lang });
    profileRef.current = next;
    setProfile(next);
    setUser(me);
    await writeProfile(next);
  }, []);

  const retry = useCallback(() => setAttempt((a) => a + 1), []);

  const value = useMemo<Session>(
    () => ({ status, user, nameConfirmed: profile?.confirmed ?? false, updateProfile, retry }),
    [status, user, profile, updateProfile, retry],
  );

  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

export function useSession(): Session {
  const s = useContext(SessionContext);
  if (!s) throw new Error('useSession must be used inside SessionProvider');
  return s;
}
