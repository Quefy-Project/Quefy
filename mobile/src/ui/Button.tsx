import { ActivityIndicator, View, type StyleProp, type ViewStyle } from 'react-native';

import { useTheme } from '@/theme/theme';

import { Glass } from './Glass';
import { Icon } from './Icon';
import type { IconName } from './icons';
import { PressableScale } from './Pressable';
import { Text } from './Text';

export type ButtonVariant = 'prominent' | 'glass' | 'gray' | 'tinted' | 'plain' | 'destructive';
export type ButtonSize = 'regular' | 'large' | 'small';

export interface ButtonProps {
  title: string;
  onPress?: () => void;
  icon?: IconName;
  variant?: ButtonVariant;
  size?: ButtonSize;
  loading?: boolean;
  /** Label shown while loading ("Joining…"). */
  loadingTitle?: string;
  disabled?: boolean;
  /** Use the artwork/brand colour instead of the accent (prominent / tinted). */
  color?: string;
  /** Label colour override (e.g. black on a white prominent button). */
  labelColor?: string;
  /** Force the glass appearance on always-dark screens. */
  glassScheme?: 'light' | 'dark';
  style?: StyleProp<ViewStyle>;
  accessibilityHint?: string;
  testID?: string;
}

const heights: Record<ButtonSize, number> = { small: 34, regular: 44, large: 52 };

/**
 * Capsule button with a press state. Exactly one `prominent` (tinted) button per view; the rest
 * are `glass` (control layer), `gray` / `tinted` fills, or `plain` text. Destructive uses red and is
 * never the prominent one.
 */
export function Button({
  title,
  onPress,
  icon,
  variant = 'gray',
  size = 'regular',
  loading,
  loadingTitle,
  disabled,
  color,
  labelColor,
  glassScheme,
  style,
  accessibilityHint,
  testID,
}: ButtonProps) {
  const { colors } = useTheme();
  const accent = color ?? colors.accent;
  const height = heights[size];
  const inactive = disabled || loading;

  const fg =
    labelColor ??
    (variant === 'prominent'
      ? '#FFFFFF'
      : variant === 'destructive'
        ? colors.red
        : variant === 'tinted' || variant === 'plain'
          ? accent
          : colors.label);

  const content = (
    <View
      style={{
        height,
        paddingHorizontal: variant === 'plain' ? 8 : size === 'small' ? 14 : 22,
        flexDirection: 'row',
        alignItems: 'center',
        justifyContent: 'center',
        gap: 7,
      }}>
      {loading ? (
        <ActivityIndicator color={fg} size="small" />
      ) : icon ? (
        <Icon name={icon} size={size === 'small' ? 14 : 17} color={fg} />
      ) : null}
      <Text
        variant={size === 'small' ? 'subhead' : 'headline'}
        tone="inherit"
        numberOfLines={1}
        style={{ color: fg, fontWeight: '600' }}>
        {loading && loadingTitle ? loadingTitle : title}
      </Text>
    </View>
  );

  const radius = height / 2;
  let body: React.ReactNode;
  switch (variant) {
    case 'prominent':
      body = (
        <Glass interactive tint={accent} scheme={glassScheme} style={{ borderRadius: radius }}>
          {content}
        </Glass>
      );
      break;
    case 'glass':
      body = (
        <Glass interactive scheme={glassScheme} style={{ borderRadius: radius }}>
          {content}
        </Glass>
      );
      break;
    case 'gray':
    case 'destructive':
      body = <View style={{ borderRadius: radius, backgroundColor: colors.fill3 }}>{content}</View>;
      break;
    case 'tinted':
      body = (
        <View style={{ borderRadius: radius, backgroundColor: accent, overflow: 'hidden' }}>
          <View style={{ backgroundColor: colors.bg, opacity: 0.84, position: 'absolute', top: 0, left: 0, right: 0, bottom: 0 }} />
          {content}
        </View>
      );
      break;
    default:
      body = content;
  }

  return (
    <PressableScale
      onPress={onPress}
      disabled={inactive}
      dimTo={variant === 'plain' ? 0.5 : 0.85}
      accessibilityRole="button"
      accessibilityLabel={title}
      accessibilityHint={accessibilityHint}
      accessibilityState={{ disabled: !!inactive, busy: !!loading }}
      testID={testID}
      style={[{ opacity: disabled ? 0.45 : 1, alignSelf: 'stretch' }, style]}>
      {body}
    </PressableScale>
  );
}

/** Round icon-only control (44 pt target) — glass for floating controls, fill for in-content. */
export function IconButton({
  icon,
  onPress,
  label,
  variant = 'glass',
  size = 44,
  iconSize,
  color,
  tint,
  disabled,
  scheme,
  style,
}: {
  icon: IconName;
  onPress?: () => void;
  label: string;
  variant?: 'glass' | 'gray' | 'plain' | 'tinted';
  size?: number;
  iconSize?: number;
  color?: string;
  tint?: string;
  disabled?: boolean;
  scheme?: 'light' | 'dark';
  style?: StyleProp<ViewStyle>;
}) {
  const { colors } = useTheme();
  const glyph = <Icon name={icon} size={iconSize ?? Math.round(size * 0.42)} color={color ?? colors.label} />;
  const shape: ViewStyle = { width: size, height: size, borderRadius: size / 2, alignItems: 'center', justifyContent: 'center' };
  return (
    <PressableScale
      onPress={onPress}
      disabled={disabled}
      scaleTo={0.92}
      hitSlop={size < 44 ? (44 - size) / 2 : 0}
      accessibilityRole="button"
      accessibilityLabel={label}
      style={[{ opacity: disabled ? 0.4 : 1 }, style]}>
      {variant === 'glass' ? (
        <Glass interactive tint={tint} scheme={scheme} style={shape}>
          {glyph}
        </Glass>
      ) : (
        <View
          style={[
            shape,
            variant === 'gray' && { backgroundColor: colors.fill3 },
            variant === 'tinted' && { backgroundColor: tint ?? colors.accent },
          ]}>
          {glyph}
        </View>
      )}
    </PressableScale>
  );
}
