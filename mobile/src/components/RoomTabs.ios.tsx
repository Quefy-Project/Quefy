import { NativeTabs } from 'expo-router/native-tabs';

import { t } from '@/i18n';
import { useIsModerator } from '@/realtime/hooks';
import { useRoomStore } from '@/realtime/roomStore';
import { useTheme } from '@/theme/theme';

import { MiniPlayer } from './MiniPlayer';

function Accessory() {
  const placement = NativeTabs.BottomAccessory.usePlacement();
  return <MiniPlayer placement={placement} />;
}

/**
 * The real UITabBarController: Liquid Glass bar that minimises on scroll, a separate trailing
 * Search tab, and the mini player as the bottom accessory on every tab.
 */
export function RoomTabs() {
  const { colors } = useTheme();
  const mod = useIsModerator();
  const pending = useRoomStore((s) => s.queue?.awaitingApproval.length ?? 0);

  return (
    <NativeTabs minimizeBehavior="onScrollDown" tintColor={colors.accent}>
      <NativeTabs.BottomAccessory>
        <Accessory />
      </NativeTabs.BottomAccessory>
      <NativeTabs.Trigger name="queue">
        <NativeTabs.Trigger.Label>{t('tabs.queue')}</NativeTabs.Trigger.Label>
        <NativeTabs.Trigger.Icon sf="music.note.list" />
        {/* Rendered only when there is something to show: a non-empty child overrides `hidden` ("0" is truthy). */}
        {mod && pending > 0 ? <NativeTabs.Trigger.Badge>{String(pending)}</NativeTabs.Trigger.Badge> : null}
      </NativeTabs.Trigger>
      <NativeTabs.Trigger name="party">
        <NativeTabs.Trigger.Label>{t('tabs.party')}</NativeTabs.Trigger.Label>
        <NativeTabs.Trigger.Icon sf="party.popper.fill" />
      </NativeTabs.Trigger>
      <NativeTabs.Trigger name="search" role="search">
        <NativeTabs.Trigger.Label>{t('tabs.search')}</NativeTabs.Trigger.Label>
      </NativeTabs.Trigger>
    </NativeTabs>
  );
}
