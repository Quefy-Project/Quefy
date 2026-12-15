import { useEffect, useState } from 'react';
import { ActivityIndicator, Platform, View } from 'react-native';
import { initialWindowMetrics } from 'react-native-safe-area-context';
import Animated, { useAnimatedStyle, useSharedValue, withRepeat, withTiming } from 'react-native-reanimated';

import { t } from '@/i18n';
import { retryRoomConnection } from '@/realtime/roomConnection';
import { useRoomStore } from '@/realtime/roomStore';
import { useTheme } from '@/theme/theme';
import { Pressable } from '@/ui/Pressable';
import { Text } from '@/ui/Text';

import { WEB_TAB_SPACE } from './webTabSpace';

/** Bottom padding for tab content: the native tab bar insets itself on iOS; Android and web float their own bar. */
export const tabBottomPadding = Platform.OS === 'ios' ? 32 : WEB_TAB_SPACE + (Platform.OS === 'android' ? (initialWindowMetrics?.insets.bottom ?? 0) : 0);

/** True once `waiting` has lasted a few seconds (the first snapshot isn't coming). */
function useStuck(waiting: boolean) {
  const [stuck, setStuck] = useState(false);
  useEffect(() => {
    if (!waiting) return;
    const id = setTimeout(() => setStuck(true), 8000);
    return () => {
      clearTimeout(id);
      setStuck(false);
    };
  }, [waiting]);
  return stuck && waiting;
}

/** Shown under the title while the realtime connection is (re)connecting. */
export function ConnectionPill() {
  const { colors } = useTheme();
  const connection = useRoomStore((s) => s.connection);
  const loaded = useRoomStore((s) => !!s.room);
  const stuck = useStuck(!loaded && connection !== 'connected');
  if (stuck) {
    return (
      <View style={{ alignItems: 'center', gap: 12, paddingVertical: 32, paddingHorizontal: 32 }}>
        <Text variant="headline">{t('common.cantConnect')}</Text>
        <Text variant="subhead" tone="secondary" style={{ textAlign: 'center' }}>
          {t('common.cantConnectHint')}
        </Text>
        <Pressable
          accessibilityRole="button"
          onPress={retryRoomConnection}
          style={{ minHeight: 44, justifyContent: 'center', paddingHorizontal: 20, borderRadius: 22, backgroundColor: colors.fill3 }}>
          <Text variant="body" style={{ fontWeight: '600' }}>
            {t('common.retry')}
          </Text>
        </Pressable>
      </View>
    );
  }
  if (connection === 'connected' || !loaded) return null;
  return (
    <View
      accessibilityLiveRegion="polite"
      style={{
        alignSelf: 'flex-start',
        marginHorizontal: 16,
        marginBottom: 12,
        flexDirection: 'row',
        alignItems: 'center',
        gap: 8,
        height: 30,
        paddingHorizontal: 12,
        borderRadius: 15,
        backgroundColor: colors.fill3,
      }}>
      <ActivityIndicator size="small" color={colors.label2} />
      <Text variant="footnote" tone="secondary" style={{ fontWeight: '600' }}>
        {t('common.reconnecting')}
      </Text>
    </View>
  );
}

/** Skeleton content (beats an empty screen) while the first snapshot loads. */
export function QueueSkeleton() {
  const { colors, reduceMotion } = useTheme();
  const o = useSharedValue(1);
  useEffect(() => {
    if (!reduceMotion) o.value = withRepeat(withTiming(0.45, { duration: 800 }), -1, true);
  }, [o, reduceMotion]);
  const pulse = useAnimatedStyle(() => ({ opacity: o.value }));
  return (
    <Animated.View style={[{ gap: 14 }, pulse]} accessibilityLabel={t('common.loading')} accessibilityRole="progressbar">
      <View style={{ marginHorizontal: 16, height: 236, borderRadius: 30, backgroundColor: colors.fill3 }} />
      <View style={{ marginHorizontal: 16, width: 120, height: 24, borderRadius: 8, backgroundColor: colors.fill3, marginTop: 12 }} />
      {[0, 1, 2, 3].map((i) => (
        <View key={i} style={{ flexDirection: 'row', gap: 12, paddingHorizontal: 16, alignItems: 'center' }}>
          <View style={{ width: 54, height: 54, borderRadius: 10, backgroundColor: colors.fill3 }} />
          <View style={{ flex: 1, gap: 8 }}>
            <View style={{ width: '70%', height: 14, borderRadius: 7, backgroundColor: colors.fill3 }} />
            <View style={{ width: '45%', height: 12, borderRadius: 6, backgroundColor: colors.fill4 }} />
          </View>
        </View>
      ))}
    </Animated.View>
  );
}
