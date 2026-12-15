import { useLocalSearchParams } from 'expo-router';
import { TabList, TabSlot, TabTrigger, Tabs, type TabTriggerSlotProps } from 'expo-router/ui';
import { forwardRef } from 'react';
import { Platform, View, type ViewInstance } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { t } from '@/i18n';
import { useIsModerator } from '@/realtime/hooks';
import { useRoomStore } from '@/realtime/roomStore';
import { useTheme } from '@/theme/theme';
import { Glass } from '@/ui/Glass';
import { Icon } from '@/ui/Icon';
import { Pressable } from '@/ui/Pressable';
import type { IconName } from '@/ui/icons';
import { Text } from '@/ui/Text';

import { MiniPlayer } from './MiniPlayer';

type TabButtonProps = TabTriggerSlotProps & { icon: IconName; label: string; badge?: number; round?: boolean };

const TabButton = forwardRef<ViewInstance, TabButtonProps>(function TabButton({ icon, label, badge, isFocused, round, ...props }, ref) {
  const { colors } = useTheme();
  const color = isFocused ? colors.accent : colors.label;
  return (
    <Pressable
      ref={ref}
      {...props}
      accessibilityRole="tab"
      accessibilityLabel={label}
      accessibilityState={{ selected: isFocused }}
      style={({ pressed }) => ({
        flex: round ? undefined : 1,
        width: round ? 56 : undefined,
        height: 56,
        borderRadius: 28,
        alignItems: 'center',
        justifyContent: 'center',
        gap: 2,
        backgroundColor: isFocused && !round ? colors.fill3 : 'transparent',
        opacity: pressed ? 0.6 : 1,
      })}>
      <View>
        <Icon name={icon} size={round ? 22 : 21} color={color} />
        {badge ? (
          <View style={{ position: 'absolute', top: -6, right: -12, minWidth: 18, height: 18, borderRadius: 9, backgroundColor: colors.red, alignItems: 'center', justifyContent: 'center', paddingHorizontal: 4 }}>
            <Text variant="caption2" tone="white" style={{ fontWeight: '700' }}>
              {badge}
            </Text>
          </View>
        ) : null}
      </View>
      {!round ? (
        <Text variant="caption2" tone="inherit" style={{ color, fontWeight: '600' }}>
          {label}
        </Text>
      ) : null}
    </Pressable>
  );
});

/**
 * Android and web tabs in the iOS 26 shape: a floating capsule with Queue and Party, a separate round Search
 * button, and the mini player capsule above them (iOS uses the real UITabBarController, RoomTabs.ios.tsx).
 */
export function RoomTabs() {
  const { roomId } = useLocalSearchParams<{ roomId: string }>();
  const mod = useIsModerator();
  const pending = useRoomStore((s) => s.queue?.awaitingApproval.length ?? 0);
  const insets = useSafeAreaInsets();

  // Expo Router only registers routes from a TabList that is a direct child of <Tabs>: a hidden one
  // defines the tabs, the visible capsule below uses name-only triggers.
  return (
    <Tabs style={{ flex: 1 }}>
      <TabSlot style={{ flex: 1 }} />
      <TabList style={{ display: 'none' }}>
        <TabTrigger name="queue" href={`/room/${roomId}/queue`} />
        <TabTrigger name="party" href={`/room/${roomId}/party`} />
        <TabTrigger name="search" href={`/room/${roomId}/search`} />
      </TabList>
      <View
        pointerEvents="box-none"
        style={{
          position: Platform.OS === 'web' ? ('fixed' as 'absolute') : 'absolute',
          left: 0,
          right: 0,
          bottom: 0,
          paddingHorizontal: 16,
          // Android draws edge to edge: stay above the gesture / 3-button navigation bar.
          paddingBottom: Platform.OS === 'web' ? 14 : insets.bottom + 10,
          alignItems: 'center',
        }}>
        <View style={{ width: '100%', maxWidth: 560, gap: 10 }}>
          <Glass style={{ height: 56, borderRadius: 28 }}>
            <MiniPlayer />
          </Glass>
          <View accessibilityRole="tablist" style={{ flexDirection: 'row', gap: 10 }}>
            <Glass style={{ flex: 1, flexDirection: 'row', borderRadius: 32, padding: 4 }}>
              <TabTrigger name="queue" asChild>
                <TabButton icon="list.bullet" label={t('tabs.queue')} badge={mod ? pending : 0} />
              </TabTrigger>
              <TabTrigger name="party" asChild>
                <TabButton icon="party.popper.fill" label={t('tabs.party')} />
              </TabTrigger>
            </Glass>
            <Glass style={{ width: 64, height: 64, borderRadius: 32, alignItems: 'center', justifyContent: 'center' }}>
              <TabTrigger name="search" asChild>
                <TabButton icon="magnifyingglass" label={t('tabs.search')} round />
              </TabTrigger>
            </Glass>
          </View>
        </View>
      </View>
    </Tabs>
  );
}
