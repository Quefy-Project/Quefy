import type { RoomSettings } from '@/api/types';
import type { ThemeColors } from '@/theme/palette';
import type { IconName } from '@/ui/icons';

export const PRESET_KEYS = ['party', 'chill', 'focus', 'workout', 'drive', 'dinner', 'throwback', 'indie'] as const;
export type PresetKey = (typeof PRESET_KEYS)[number];

const LOOK: Record<PresetKey, { icon: IconName; color: keyof ThemeColors }> = {
  party: { icon: 'party.popper.fill', color: 'pink' },
  chill: { icon: 'leaf.fill', color: 'mint' },
  focus: { icon: 'headphones', color: 'blue' },
  workout: { icon: 'figure.run', color: 'orange' },
  drive: { icon: 'car.fill', color: 'teal' },
  dinner: { icon: 'fork.knife', color: 'yellow' },
  throwback: { icon: 'clock.arrow.circlepath', color: 'purple' },
  indie: { icon: 'guitars.fill', color: 'indigo' },
};

export function presetLook(key: string | null | undefined, colors: ThemeColors) {
  const look = key && key in LOOK ? LOOK[key as PresetKey] : null;
  return look ? { icon: look.icon, color: colors[look.color] } : { icon: 'sparkles' as IconName, color: colors.accent };
}

export const isPresetKey = (k: string | null | undefined): k is PresetKey => !!k && (PRESET_KEYS as readonly string[]).includes(k);

/** Server defaults (docs/api-and-realtime.md §6). */
export const DEFAULT_SETTINGS: RoomSettings = {
  maxPendingPerGuest: 3,
  addCooldownSeconds: 20,
  skipRatio: 0.5,
  allowExplicit: true,
  maxTrackMinutes: 10,
  recentRepeatMinutes: 60,
  vibePolicy: 'warn',
  autoFill: true,
  guestsCanAdd: true,
  maxMembers: 150,
  aiBudget: 400,
};
