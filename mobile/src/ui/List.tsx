import { Children, Fragment, isValidElement, type ReactNode } from 'react';
import { StyleSheet, View, type StyleProp, type ViewStyle } from 'react-native';

import { useTheme } from '@/theme/theme';

import { Icon } from './Icon';
import { Pressable } from './Pressable';
import type { IconName } from './icons';
import { Text } from './Text';

export const LIST_RADIUS = 26;
export const MARGIN = 16;

/** Inset grouped section (content layer): opaque, capsule-derived corners, never glass. */
export function Section({
  header,
  footer,
  children,
  style,
  inset = MARGIN,
}: {
  header?: ReactNode;
  footer?: ReactNode;
  children: ReactNode;
  style?: StyleProp<ViewStyle>;
  inset?: number;
}) {
  const { colors } = useTheme();
  const rows = Children.toArray(children).filter(isValidElement);
  if (rows.length === 0) return null;
  return (
    <View style={[{ marginHorizontal: inset, marginBottom: 28 }, style]}>
      {typeof header === 'string' ? (
        <Text variant="headline" style={{ marginBottom: 8, marginLeft: 4 }} accessibilityRole="header">
          {header}
        </Text>
      ) : (
        header
      )}
      <View style={{ backgroundColor: colors.grouped2, borderRadius: LIST_RADIUS, overflow: 'hidden' }}>
        {rows.map((row, i) => (
          <Fragment key={row.key ?? i}>
            {row}
            {i < rows.length - 1 && <Separator inset={(row.props as { separatorInset?: number }).separatorInset ?? 16} />}
          </Fragment>
        ))}
      </View>
      {typeof footer === 'string' ? (
        <Text variant="footnote" tone="secondary" style={{ marginTop: 8, marginHorizontal: 16 }}>
          {footer}
        </Text>
      ) : (
        footer
      )}
    </View>
  );
}

export function Separator({ inset = 16 }: { inset?: number }) {
  const { colors } = useTheme();
  return <View style={{ height: StyleSheet.hairlineWidth, backgroundColor: colors.separator, marginLeft: inset }} />;
}

/** Settings-style leading symbol in a coloured rounded square. */
export function RowIcon({ name, color }: { name: IconName; color: string }) {
  return (
    <View style={{ width: 30, height: 30, borderRadius: 8, backgroundColor: color, alignItems: 'center', justifyContent: 'center' }}>
      <Icon name={name} size={17} color="#FFFFFF" />
    </View>
  );
}

export interface RowProps {
  title: string;
  subtitle?: string;
  detail?: string;
  leading?: ReactNode;
  trailing?: ReactNode;
  icon?: IconName;
  iconColor?: string;
  onPress?: () => void;
  chevron?: boolean;
  destructive?: boolean;
  tinted?: boolean;
  /** Where the separator under this row starts (aligns with the title). */
  separatorInset?: number;
  accessibilityHint?: string;
  disabled?: boolean;
}

export function Row({
  title,
  subtitle,
  detail,
  leading,
  trailing,
  icon,
  iconColor,
  onPress,
  chevron,
  destructive,
  tinted,
  accessibilityHint,
  disabled,
}: RowProps) {
  const { colors } = useTheme();
  const lead = leading ?? (icon ? <RowIcon name={icon} color={iconColor ?? colors.accent} /> : null);
  const titleColor = destructive ? colors.red : tinted ? colors.accent : colors.label;
  const body = (pressed: boolean) => (
    <View
      style={{
        minHeight: 52,
        paddingHorizontal: 16,
        paddingVertical: 10,
        flexDirection: 'row',
        alignItems: 'center',
        gap: 14,
        backgroundColor: pressed ? colors.fill4 : 'transparent',
      }}>
      {lead}
      <View style={{ flex: 1, gap: 2 }}>
        {/* Three lines, not an ellipsis, when a stepper squeezes the title (Roboto and large text run wider). */}
        <Text variant="body" tone="inherit" style={{ color: titleColor }} numberOfLines={3}>
          {title}
        </Text>
        {subtitle ? (
          <Text variant="footnote" tone="secondary" numberOfLines={2}>
            {subtitle}
          </Text>
        ) : null}
      </View>
      {detail ? (
        <Text variant="body" tone="secondary" numberOfLines={1} style={{ maxWidth: '50%' }}>
          {detail}
        </Text>
      ) : null}
      {trailing}
      {chevron ? <Icon name="chevron.right" size={13} color={colors.label3} weight="bold" /> : null}
    </View>
  );
  // A row with its own control (switch, stepper, menu) must not swallow it into one VoiceOver element.
  if (!onPress) {
    return trailing ? <View>{body(false)}</View> : <View accessible accessibilityLabel={[title, subtitle, detail].filter(Boolean).join(', ')}>{body(false)}</View>;
  }
  return (
    <Pressable
      onPress={onPress}
      disabled={disabled}
      accessibilityRole="button"
      accessibilityLabel={[title, subtitle, detail].filter(Boolean).join(', ')}
      accessibilityHint={accessibilityHint}
      style={{ opacity: disabled ? 0.45 : 1 }}>
      {({ pressed }) => body(pressed)}
    </Pressable>
  );
}
