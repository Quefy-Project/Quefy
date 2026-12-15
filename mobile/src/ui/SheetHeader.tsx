import { LinearGradient } from 'expo-linear-gradient';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Keyboard, LogBox, Platform, ScrollView, View, type StyleProp, type ViewStyle } from 'react-native';
import Animated, { useAnimatedStyle, useSharedValue, withTiming } from 'react-native-reanimated';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { t } from '@/i18n';
import { withAlpha } from '@/lib/color';
import { useTheme } from '@/theme/theme';

import { IconButton } from './Button';
import { SystemBars } from './SystemBars';
import { Text } from './Text';

/**
 * iOS 26 sheet bar: a glass close (xmark) on the leading side, the title, and an optional tinted
 * confirm (checkmark) on the trailing side. Standard symbols instead of text labels.
 */
export interface SheetHeaderProps {
  title?: string;
  onClose?: () => void;
  onConfirm?: () => void;
  confirmDisabled?: boolean;
  confirmLabel?: string;
  trailing?: ReactNode;
  /** Large left-aligned title under the bar instead of a centred inline title. */
  large?: boolean;
}

export function SheetHeader({ title, onClose, onConfirm, confirmDisabled, confirmLabel, trailing, large }: SheetHeaderProps) {
  const { colors } = useTheme();
  return (
    <View style={{ paddingTop: Platform.OS === 'ios' ? 14 : 12, paddingHorizontal: 16 }}>
      <View style={{ height: 48, flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' }}>
        <View style={{ width: 48 }}>{onClose ? <IconButton icon="xmark" label={t('common.close')} onPress={onClose} size={44} /> : null}</View>
        {!large && title ? (
          <Text variant="headline" numberOfLines={1} style={{ flex: 1, textAlign: 'center' }} accessibilityRole="header">
            {title}
          </Text>
        ) : (
          <View style={{ flex: 1 }} />
        )}
        <View style={{ minWidth: 48, alignItems: 'flex-end' }}>
          {trailing ??
            (onConfirm ? (
              <IconButton
                icon="checkmark"
                label={confirmLabel ?? t('common.done')}
                onPress={onConfirm}
                disabled={confirmDisabled}
                tint={colors.accent}
                size={44}
                color="#FFFFFF"
              />
            ) : null)}
        </View>
      </View>
      {large && title ? (
        <Text variant="title1" style={{ marginTop: 6, marginBottom: 4, marginHorizontal: 4 }} accessibilityRole="header">
          {title}
        </Text>
      ) : null}
    </View>
  );
}

// The third child (the floating footer) is fine for the frame correction below, which only reads the header
// (index 0) and the ScrollView (index 1), but react-native-screens warns about it on every layout.
LogBox.ignoreLogs(['[RNScreens] FormSheet with ScrollView expects at most 2 subviews']);

/** Widest a sheet's content gets on the web (the drawer itself is `min(560px, 100vw)`). */
const SHEET_MAX_WIDTH = 600;

/** Lifts a footer above the keyboard (iOS, where the sheet has no KeyboardAvoidingView, see `SheetScreen`). */
function useKeyboardLift(enabled: boolean, bottomInset: number) {
  const lift = useSharedValue(0);
  useEffect(() => {
    if (!enabled || Platform.OS !== 'ios') return;
    const show = Keyboard.addListener('keyboardWillShow', (e) =>
      lift.set(withTiming(Math.max(0, e.endCoordinates.height - bottomInset), { duration: e.duration || 250 })),
    );
    const hide = Keyboard.addListener('keyboardWillHide', (e) => lift.set(withTiming(0, { duration: e.duration || 250 })));
    return () => {
      show.remove();
      hide.remove();
    };
  }, [enabled, bottomInset, lift]);
  return lift;
}

/**
 * A grouped-background sheet (like iOS Settings): the header stays pinned under the grabber, the content
 * scrolls beneath it and ends clear of the home indicator, and an optional `footer` (the one primary action)
 * floats over a soft fade with the scroll content padded so nothing ever hides behind it.
 *
 * iOS: react-native-screens overrides the native frame of a formSheet's ScrollView ("frame correction" in
 * RNSScreen.mm / RNSScreenContentWrapper.mm) and gets it right for one shape only: a header view that is not
 * flattened (`collapsable={false}`) and the ScrollView as the first two *direct* children of the sheet's content
 * view. Then the corrected frame is "below the header, rest of the sheet", the same as the flex layout. Any wrapper
 * (a flex container, a KeyboardAvoidingView) makes it stretch the ScrollView over the whole sheet instead, on top of
 * the header. So on iOS this renders no wrapper: the sheet background comes from `sheetOptions` (`contentStyle`),
 * and the keyboard is handled by the ScrollView's own insets plus a lifted footer.
 */
export function SheetScreen({
  header,
  footer,
  keyboardAvoiding,
  contentStyle,
  children,
}: {
  header: SheetHeaderProps;
  footer?: ReactNode;
  /** Keep focused fields and the footer above the keyboard (sheets with text fields). */
  keyboardAvoiding?: boolean;
  contentStyle?: StyleProp<ViewStyle>;
  children: ReactNode;
}) {
  const { colors, dark } = useTheme();
  const insets = useSafeAreaInsets();
  const [footerHeight, setFooterHeight] = useState(footer ? 96 + insets.bottom : 0);
  const lift = useKeyboardLift(!!keyboardAvoiding && !!footer, insets.bottom);
  const liftStyle = useAnimatedStyle(() => ({ transform: [{ translateY: -lift.get() }] }));
  // Dev guard for the frame correction above: the native viewport must match the layout.
  const layoutHeight = useRef(0);
  // Content scrolled under the pinned header ends in a soft fade, not a hard cut (iOS 26 scroll-edge look).
  const [headerBottom, setHeaderBottom] = useState(0);
  const [scrolled, setScrolled] = useState(false);
  const scrolledRef = useRef(false);

  const parts = (
    <>
      <View collapsable={false} onLayout={(e) => setHeaderBottom(e.nativeEvent.layout.y + e.nativeEvent.layout.height)}>
        <SheetHeader {...header} />
      </View>
      <ScrollView
        style={{ flex: 1 }}
        automaticallyAdjustKeyboardInsets={keyboardAvoiding}
        keyboardShouldPersistTaps="handled"
        keyboardDismissMode="on-drag"
        onLayout={
          __DEV__
            ? (e) => {
                layoutHeight.current = e.nativeEvent.layout.height;
              }
            : undefined
        }
        onScroll={(e) => {
          const under = e.nativeEvent.contentOffset.y > 2;
          if (under !== scrolledRef.current) {
            scrolledRef.current = under;
            setScrolled(under);
          }
          if (__DEV__) {
            const native = e.nativeEvent.layoutMeasurement.height;
            if (Math.abs(native - layoutHeight.current) > 1) console.warn(`[SheetScreen] native scroll viewport ${native} != layout ${layoutHeight.current}`);
          }
        }}
        scrollEventThrottle={32}
        contentContainerStyle={[{ paddingTop: 8, paddingBottom: (footer ? footerHeight : insets.bottom) + 24 }, contentStyle]}>
        {children}
      </ScrollView>
      {/* After the ScrollView, like the footer: the frame correction only reads children 0 and 1. */}
      {scrolled && headerBottom > 0 ? (
        <LinearGradient
          pointerEvents="none"
          colors={[colors.grouped, withAlpha(colors.grouped, 0)]}
          style={{ position: 'absolute', top: headerBottom, left: 0, right: 0, height: 20 }}
        />
      ) : null}
      {footer ? (
        <Animated.View
          pointerEvents="box-none"
          onLayout={(e) => setFooterHeight(e.nativeEvent.layout.height)}
          style={[{ position: 'absolute', left: 0, right: 0, bottom: 0 }, liftStyle]}>
          <LinearGradient
            pointerEvents="none"
            colors={[withAlpha(colors.grouped, 0), withAlpha(colors.grouped, 0.94), colors.grouped]}
            locations={[0, 0.45, 1]}
            style={{ position: 'absolute', top: 0, left: 0, right: 0, bottom: 0 }}
          />
          <View pointerEvents="box-none" style={{ paddingHorizontal: 24, paddingTop: 28, paddingBottom: insets.bottom + 12 }}>
            {footer}
          </View>
        </Animated.View>
      ) : null}
    </>
  );

  if (Platform.OS === 'ios') return parts;
  // Android presents sheets full screen (see `sheetOptions`): keep the header below the status bar.
  return (
    <View style={{ flex: 1, backgroundColor: colors.grouped, paddingTop: Platform.OS === 'android' ? insets.top : 0 }}>
      {Platform.OS === 'android' ? <SystemBars style={dark ? 'light' : 'dark'} background={colors.grouped} /> : null}
      {Platform.OS === 'web' ? (
        // A sheet opened by URL (reload, shared link) is a full page: keep rows at a readable width on desktops.
        <View style={{ flex: 1, width: '100%', maxWidth: SHEET_MAX_WIDTH, alignSelf: 'center' }}>{parts}</View>
      ) : (
        parts
      )}
    </View>
  );
}
