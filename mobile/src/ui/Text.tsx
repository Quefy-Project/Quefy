import { Platform, Text as RNText, type TextProps } from 'react-native';

export type TextVariant =
  | 'largeTitle'
  | 'title1'
  | 'title2'
  | 'title3'
  | 'headline'
  | 'body'
  | 'callout'
  | 'subhead'
  | 'footnote'
  | 'caption1'
  | 'caption2';

export type TextTone = 'primary' | 'secondary' | 'tertiary' | 'accent' | 'white' | 'red' | 'green' | 'orange' | 'inherit';

/** Apple Dynamic Type roles. iOS 26 titles are bold and left-aligned. */
const variants: Record<TextVariant, string> = {
  largeTitle: 'text-large-title font-bold',
  title1: 'text-title1 font-bold',
  title2: 'text-title2 font-bold',
  title3: 'text-title3 font-semibold',
  headline: 'text-headline font-semibold',
  body: 'text-body',
  callout: 'text-callout',
  subhead: 'text-subhead',
  footnote: 'text-footnote',
  caption1: 'text-caption1',
  caption2: 'text-caption2',
};

const tones: Record<TextTone, string> = {
  primary: 'text-label',
  secondary: 'text-label-2',
  tertiary: 'text-label-3',
  accent: 'text-accent',
  white: 'text-white',
  red: 'text-red',
  green: 'text-green',
  orange: 'text-orange',
  inherit: '',
};

// SF Pro applies optical tracking natively; on the web, tighten display sizes to match.
const webTracking: Partial<Record<TextVariant, number>> = { largeTitle: -0.6, title1: -0.5, title2: -0.3, title3: -0.2 };

export interface AppTextProps extends TextProps {
  variant?: TextVariant;
  tone?: TextTone;
  className?: string;
}

export function Text({ variant = 'body', tone = 'primary', className, style, ...rest }: AppTextProps) {
  const tracking = Platform.OS === 'web' ? webTracking[variant] : undefined;
  return (
    <RNText
      className={`${variants[variant]} ${tones[tone]} ${className ?? ''}`}
      style={tracking ? [{ letterSpacing: tracking }, style] : style}
      {...rest}
    />
  );
}
