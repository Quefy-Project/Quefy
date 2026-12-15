import type { QueueItemDto, RankFactor } from '@/api/types';
import { t } from '@/i18n';
import type { ThemeColors } from '@/theme/palette';
import type { IconName } from '@/ui/icons';

export interface FactorView {
  icon: IconName;
  text: string;
  /** Score contribution (+ lifts the song, − lowers it). */
  value: number;
  color: string;
}

/** A Fair-Play ranking term, in words ("Waiting 6 min", "Max had 70% of recent airtime"). */
export function describeFactor(f: RankFactor, item: QueueItemDto, colors: ThemeColors, youId?: string): FactorView {
  const name = item.addedBy.id === youId ? t('common.you') : item.addedBy.displayName;
  const d = f.detail ?? 0;
  switch (f.kind) {
    case 'votes':
      return {
        icon: d >= 0 ? 'hand.thumbsup.fill' : 'hand.thumbsdown.fill',
        text: t(d >= 0 ? 'factor.votes_up' : 'factor.votes_down', { value: d > 0 ? `+${d}` : d }),
        value: f.value,
        color: d >= 0 ? colors.green : colors.orange,
      };
    case 'waiting':
      return { icon: 'clock', text: Math.round(d) < 1 ? t('factor.justAdded') : t('factor.waiting', { value: Math.round(d) }), value: f.value, color: colors.blue };
    case 'ownerOrdinal':
      return {
        icon: 'person.2.fill',
        text: item.addedBy.id === youId ? t('factor.ownerOrdinalYou', { value: d }) : t('factor.ownerOrdinal', { name, value: d }),
        value: f.value,
        color: colors.gray,
      };
    case 'airtime':
      return { icon: 'chart.pie.fill', text: t('factor.airtime', { name, value: Math.round(d) }), value: f.value, color: colors.purple };
    case 'offVibe':
      return { icon: 'exclamationmark.triangle.fill', text: t('factor.offVibe', { value: Math.round(d) }), value: f.value, color: colors.orange };
    case 'pinned':
      return { icon: 'pin.fill', text: t('factor.pinned'), value: 0, color: colors.orange };
    case 'aiDj':
      return { icon: 'wand.and.sparkles', text: t('factor.aiDj'), value: 0, color: colors.purple };
    default:
      return { icon: 'info.circle', text: String(f.kind), value: f.value, color: colors.gray };
  }
}

/** The most telling factor for a compact row hint. */
export function topFactor(item: QueueItemDto): RankFactor | null {
  const candidates = item.factors.filter((f) => f.kind !== 'pinned' && f.kind !== 'aiDj' && Math.abs(f.value) >= 0.3);
  if (candidates.length === 0) return item.factors.find((f) => f.kind === 'waiting') ?? null;
  return candidates.reduce((a, b) => (Math.abs(b.value) > Math.abs(a.value) ? b : a));
}
