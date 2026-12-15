import SegmentedControlClass, { type SegmentedControlProps } from '@react-native-segmented-control/segmented-control';
import { forwardRef, type ComponentType } from 'react';
import { Platform, Switch, TextInput, View, type StyleProp, type TextInputInstance, type TextInputProps, type ViewStyle } from 'react-native';

import { haptics } from '@/lib/haptics';
import { withAlpha } from '@/lib/color';
import { useTheme } from '@/theme/theme';

import { Icon } from './Icon';
import { Pressable } from './Pressable';
import type { IconName } from './icons';
import { LIST_RADIUS } from './List';
import { Text } from './Text';

// 2.5.7 (the version Expo Go bundles) types its class with `NativeMethods`, which RN 0.88 removed, so the class
// is no longer a valid JSX type. Its props are still right: use them directly.
const SegmentedControl = SegmentedControlClass as unknown as ComponentType<SegmentedControlProps>;

/** Text field inside a grouped container (content layer). */
export const Field = forwardRef<TextInputInstance, TextInputProps & { containerStyle?: StyleProp<ViewStyle>; multiline?: boolean }>(
  function Field({ containerStyle, style, multiline, ...rest }, ref) {
    const { colors } = useTheme();
    return (
      <View
        style={[
          {
            backgroundColor: colors.grouped2,
            borderRadius: multiline ? 22 : LIST_RADIUS,
            paddingHorizontal: 18,
            minHeight: 52,
            justifyContent: 'center',
          },
          containerStyle,
        ]}>
        <TextInput
          ref={ref}
          placeholderTextColor={colors.label3}
          selectionColor={colors.accent}
          multiline={multiline}
          style={[
            {
              fontSize: 17,
              lineHeight: multiline ? 22 : undefined,
              color: colors.label,
              paddingVertical: multiline ? 14 : 12,
              minHeight: multiline ? 88 : undefined,
              textAlignVertical: multiline ? 'top' : 'center',
            },
            Platform.OS === 'web' && ({ outlineStyle: 'none' } as object),
            style,
          ]}
          {...rest}
        />
      </View>
    );
  },
);

/** Native segmented control (UISegmentedControl on iOS). */
export function Segmented({
  values,
  selectedIndex,
  onChange,
  style,
}: {
  values: string[];
  selectedIndex: number;
  onChange: (index: number) => void;
  style?: StyleProp<ViewStyle>;
}) {
  const { dark } = useTheme();
  return (
    <SegmentedControl
      values={values}
      selectedIndex={selectedIndex}
      appearance={dark ? 'dark' : 'light'}
      onChange={(e) => {
        haptics.selection();
        onChange(e.nativeEvent.selectedSegmentIndex);
      }}
      style={[{ height: 36 }, style]}
    />
  );
}

/** System switch (green when on, like Settings). */
export function Toggle({ value, onChange, disabled, label }: { value: boolean; onChange: (v: boolean) => void; disabled?: boolean; label: string }) {
  const { colors } = useTheme();
  return (
    <Switch
      value={value}
      onValueChange={(v) => {
        haptics.selection();
        onChange(v);
      }}
      disabled={disabled}
      accessibilityLabel={label}
      trackColor={Platform.OS === 'web' ? { true: colors.green, false: colors.fill } : undefined}
      thumbColor={Platform.OS === 'web' ? '#FFFFFF' : undefined}
      {...(Platform.OS === 'web' ? ({ activeThumbColor: '#FFFFFF' } as object) : {})}
    />
  );
}

/** − / + stepper capsule (matches UIStepper metrics). */
export function Stepper({
  value,
  min,
  max,
  step = 1,
  onChange,
  disabled,
  label,
}: {
  value: number;
  min: number;
  max: number;
  step?: number;
  onChange: (v: number) => void;
  disabled?: boolean;
  label: string;
}) {
  const { colors } = useTheme();
  const set = (v: number) => {
    const next = Math.min(max, Math.max(min, Math.round(v / step) * step));
    if (next !== value) {
      haptics.selection();
      onChange(next);
    }
  };
  const seg = (icon: IconName, delta: number, can: boolean, a11y: string) => (
    <Pressable
      disabled={disabled || !can}
      onPress={() => set(value + delta)}
      accessibilityRole="button"
      accessibilityLabel={`${a11y} ${label}`}
      style={({ pressed }) => ({
        width: 47,
        height: 32,
        alignItems: 'center',
        justifyContent: 'center',
        opacity: !can || disabled ? 0.3 : pressed ? 0.5 : 1,
      })}>
      <Icon name={icon} size={15} color={colors.label} weight="semibold" />
    </Pressable>
  );
  return (
    <View
      accessibilityRole="adjustable"
      accessibilityLabel={label}
      accessibilityValue={{ now: value, min, max }}
      accessibilityActions={[{ name: 'increment' }, { name: 'decrement' }]}
      onAccessibilityAction={(e) => set(value + (e.nativeEvent.actionName === 'increment' ? step : -step))}
      style={{ flexDirection: 'row', alignItems: 'center', borderRadius: 16, backgroundColor: colors.fill3 }}>
      {seg('minus', -step, value > min, '−')}
      <View style={{ width: 1, height: 18, backgroundColor: colors.separator }} />
      {seg('plus', step, value < max, '+')}
    </View>
  );
}

/** Selectable capsule chip (filters, presets, suggestions). */
export function Chip({
  label,
  icon,
  selected,
  onPress,
  color,
  disabled,
}: {
  label: string;
  icon?: IconName;
  selected?: boolean;
  onPress?: () => void;
  color?: string;
  disabled?: boolean;
}) {
  const { colors } = useTheme();
  const c = color ?? colors.accent;
  return (
    <Pressable
      onPress={() => {
        haptics.selection();
        onPress?.();
      }}
      disabled={disabled}
      accessibilityRole="button"
      accessibilityState={{ selected, disabled }}
      style={({ pressed }) => ({
        flexDirection: 'row',
        alignItems: 'center',
        gap: 6,
        minHeight: 36,
        paddingVertical: 6,
        paddingHorizontal: 14,
        borderRadius: 18,
        backgroundColor: selected ? withAlpha(c, 0.16) : colors.fill3,
        borderWidth: 1.5,
        borderColor: selected ? c : 'transparent',
        opacity: pressed ? 0.7 : disabled && !selected ? 0.5 : 1,
      })}>
      {icon ? <Icon name={icon} size={14} color={selected ? c : colors.label2} /> : null}
      <Text variant="subhead" tone="inherit" style={{ color: selected ? c : colors.label, fontWeight: selected ? '600' : '500' }}>
        {label}
      </Text>
    </Pressable>
  );
}
