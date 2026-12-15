import { useState, type ReactNode, type Ref } from 'react';
import { Pressable as RNPressable, type PressableProps, type StyleProp, type ViewInstance, type ViewStyle } from 'react-native';
import Animated, { useAnimatedStyle, withSpring, withTiming } from 'react-native-reanimated';

import { useTheme } from '@/theme/theme';

/**
 * Drop-in for React Native's `Pressable` with NativeWind's interop switched off.
 *
 * With `jsxImportSource: 'nativewind'` every `Pressable` is wrapped by react-native-css-interop, whose style
 * resolver only understands style objects / arrays: a `style={({ pressed }) => ...}` function is silently dropped
 * on native (react-native-web handles it itself, so the web build never showed the bug). This keeps the plain
 * React Native semantics (style and children functions), and therefore has no `className`.
 * Always import Pressable from here, never from 'react-native'.
 */
export function Pressable({ ref, ...props }: PressableProps & { ref?: Ref<ViewInstance> }) {
  return <RNPressable cssInterop={false} ref={ref} {...props} />;
}

// Not interop'd either: the animated style is a Reanimated object the CSS interop must not touch.
const AnimatedPressable = Animated.createAnimatedComponent(RNPressable);

export interface PressableScaleProps extends Omit<PressableProps, 'style' | 'children'> {
  style?: StyleProp<ViewStyle>;
  /** Scale while pressed (Apple-style press state); 1 disables. */
  scaleTo?: number;
  /** Dim while pressed instead of / in addition to scaling. */
  dimTo?: number;
  children?: ReactNode;
}

/** A press state on every custom control: a quick spring scale (cross-fade under Reduce Motion). */
export function PressableScale({ scaleTo = 0.97, dimTo = 1, style, children, onPressIn, onPressOut, ...rest }: PressableScaleProps) {
  const { reduceMotion } = useTheme();
  const [pressed, setPressed] = useState(false);

  const animated = useAnimatedStyle(() => {
    const scale = reduceMotion ? 1 : pressed ? scaleTo : 1;
    const opacity = pressed ? (reduceMotion ? Math.min(dimTo, 0.7) : dimTo) : 1;
    return {
      transform: [{ scale: withSpring(scale, { damping: 18, stiffness: 420, mass: 0.6 }) }],
      opacity: withTiming(opacity, { duration: pressed ? 60 : 180 }),
    };
    // No dependency array: the worklets Babel plugin infers it, and Reanimated 4.7 warns about one on native.
  });

  return (
    <AnimatedPressable
      {...rest}
      onPressIn={(e) => {
        setPressed(true);
        onPressIn?.(e);
      }}
      onPressOut={(e) => {
        setPressed(false);
        onPressOut?.(e);
      }}
      style={[style, animated]}>
      {children}
    </AnimatedPressable>
  );
}
