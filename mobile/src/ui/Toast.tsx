import { BlurView } from 'expo-blur';
import { useEffect } from 'react';
import { AccessibilityInfo, Platform, StyleSheet, View } from 'react-native';
import { GestureDetector, GestureHandlerRootView, usePanGesture } from 'react-native-gesture-handler';
import Animated, { FadeIn, FadeOut, useAnimatedStyle, useSharedValue, withSpring } from 'react-native-reanimated';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { FullWindowOverlay } from 'react-native-screens';
import { scheduleOnRN } from 'react-native-worklets';
import { create } from 'zustand';

import { withAlpha } from '@/lib/color';
import { useTheme } from '@/theme/theme';

import { Icon } from './Icon';
import { Pressable } from './Pressable';
import type { IconName } from './icons';
import { Text } from './Text';

type Tone = 'default' | 'success' | 'warning' | 'error';

export interface ToastOptions {
  message: string;
  icon?: IconName;
  tone?: Tone;
  action?: { label: string; onPress: () => void };
  duration?: number;
  /**
   * Toasts about the same thing share a key: a newer one updates the visible toast in place (and restarts
   * its timer) instead of stacking, e.g. "Added “X”" → "“X” is playing now".
   */
  key?: string;
}

interface ToastItem extends ToastOptions {
  id: number;
}

interface ToastState {
  items: ToastItem[];
  push: (t: ToastOptions) => void;
  dismiss: (id: number) => void;
}

let nextId = 1;

const useToasts = create<ToastState>((set) => ({
  items: [],
  push: (t) =>
    set((s) => {
      const same = t.key ? s.items.find((i) => i.key === t.key) : undefined;
      // Same id → the view stays mounted, swaps its text and restarts its timer (no second banner).
      if (same) return { items: s.items.map((i) => (i === same ? { ...t, id: same.id } : i)) };
      // Same message again: don't stack duplicates.
      const rest = s.items.filter((i) => i.message !== t.message);
      return { items: [...rest, { ...t, id: nextId++ }].slice(-2) };
    }),
  dismiss: (id) => set((s) => ({ items: s.items.filter((i) => i.id !== id) })),
}));

/** Transient feedback that floats over content (control layer → glass). */
export const toast = {
  show: (t: ToastOptions) => useToasts.getState().push(t),
  success: (message: string, icon: IconName = 'checkmark.circle.fill', key?: string) =>
    useToasts.getState().push({ message, icon, tone: 'success', key }),
  error: (message: string) => useToasts.getState().push({ message, icon: 'exclamationmark.triangle.fill', tone: 'error' }),
};

function ToastView({ item }: { item: ToastItem }) {
  const { colors, reduceTransparency: reduce } = useTheme();
  // Android: expo-blur can't blur live content in Expo Go, so a translucent toast just looks washed out.
  const reduceTransparency = reduce || Platform.OS === 'android';
  const dismiss = useToasts((s) => s.dismiss);
  const ty = useSharedValue(0);

  useEffect(() => {
    // iOS doesn't read a plain alert role aloud when it appears.
    AccessibilityInfo.announceForAccessibility(item.message);
    const id = setTimeout(() => dismiss(item.id), item.duration ?? (item.action ? 6000 : 2800));
    return () => clearTimeout(id);
  }, [item, dismiss]);

  // Swipe up to dismiss, like a system banner.
  // Gesture Handler 3 hook API (the `Gesture.Pan()` builder is deprecated).
  const swipe = usePanGesture({
    activeOffsetY: -6,
    failOffsetX: [-24, 24],
    onUpdate: (e) => {
      ty.value = Math.min(0, e.translationY);
    },
    onDeactivate: (e) => {
      if (e.translationY < -24 || e.velocityY < -500) scheduleOnRN(dismiss, item.id);
      else ty.value = withSpring(0, { damping: 18, stiffness: 260 });
    },
  });
  const dragStyle = useAnimatedStyle(() => ({ transform: [{ translateY: ty.value }] }));

  const iconColor = item.tone === 'success' ? colors.green : item.tone === 'warning' ? colors.orange : item.tone === 'error' ? colors.red : colors.accent;

  return (
    <Animated.View
      entering={FadeIn}
      exiting={FadeOut}
      style={{ alignSelf: 'center', maxWidth: 560, width: '100%', paddingHorizontal: 16 }}>
      <GestureDetector gesture={swipe}>
        <Animated.View style={[{ alignSelf: 'center' }, dragStyle]}>
          {/* Opaque-enough chrome material with a hairline and a soft shadow, so it reads over light and dark content alike. */}
          <View
            style={{
              borderRadius: 24,
              borderWidth: StyleSheet.hairlineWidth,
              borderColor: colors.separator,
              backgroundColor: reduceTransparency ? colors.bg3 : withAlpha(colors.bg3, 0.72),
              shadowColor: '#000',
              shadowOpacity: 0.2,
              shadowRadius: 22,
              shadowOffset: { width: 0, height: 8 },
              elevation: 10,
            }}>
            {!reduceTransparency ? (
              <BlurView
                intensity={80}
                tint="systemThickMaterial"
                style={{ position: 'absolute', top: 0, left: 0, right: 0, bottom: 0, borderRadius: 24, overflow: 'hidden' }}
              />
            ) : null}
            {/* Dismiss and action are siblings: nesting them hides the action from VoiceOver. */}
            <View style={{ flexDirection: 'row', alignItems: 'center', paddingRight: item.action ? 8 : 0, minHeight: 48 }}>
              <Pressable
                onPress={() => dismiss(item.id)}
                accessibilityRole="alert"
                accessibilityLabel={item.message}
                style={{ flexShrink: 1, flexDirection: 'row', alignItems: 'center', gap: 10, paddingLeft: 16, paddingRight: item.action ? 10 : 18 }}>
                {item.icon ? <Icon name={item.icon} size={18} color={iconColor} /> : null}
                <Text variant="subhead" style={{ flexShrink: 1, fontWeight: '600', paddingVertical: 14 }} numberOfLines={3}>
                  {item.message}
                </Text>
              </Pressable>
              {item.action ? (
                <Pressable
                  onPress={() => {
                    item.action?.onPress();
                    dismiss(item.id);
                  }}
                  accessibilityRole="button"
                  accessibilityLabel={item.action.label}
                  hitSlop={6}
                  style={({ pressed }) => ({
                    minHeight: 44,
                    paddingHorizontal: 14,
                    borderRadius: 22,
                    justifyContent: 'center',
                    backgroundColor: colors.accent,
                    opacity: pressed ? 0.8 : 1,
                  })}>
                  <Text variant="subhead" tone="white" style={{ fontWeight: '600' }}>
                    {item.action.label}
                  </Text>
                </Pressable>
              ) : null}
            </View>
          </View>
        </Animated.View>
      </GestureDetector>
    </Animated.View>
  );
}

/** Where banners sit: just under the status bar / Dynamic Island, above any navigation bar. */
export function ToastHost() {
  const items = useToasts((s) => s.items);
  const insets = useSafeAreaInsets();
  const host = (
    <View
      pointerEvents="box-none"
      style={{
        position: Platform.OS === 'web' ? ('fixed' as 'absolute') : 'absolute',
        top: Math.max(insets.top, 20) + 6,
        left: 0,
        right: 0,
        gap: 8,
        zIndex: 1000,
      }}>
      {items.map((item) => (
        <ToastView key={item.id} item={item} />
      ))}
    </View>
  );
  // iOS: a window-level overlay so toasts also float above native sheets.
  // It is its own UIWindow, so gestures need their own root view in there.
  if (Platform.OS === 'ios') {
    return items.length ? (
      <FullWindowOverlay>
        <GestureHandlerRootView style={{ flex: 1 }} pointerEvents="box-none">
          {host}
        </GestureHandlerRootView>
      </FullWindowOverlay>
    ) : null;
  }
  return host;
}
