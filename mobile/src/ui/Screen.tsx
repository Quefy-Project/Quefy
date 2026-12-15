import type { ReactNode } from 'react';
import { Platform, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { Text } from './Text';

/**
 * Large, bold, left-aligned page title for Android and the web, with the toolbar actions as `trailing` (iOS draws
 * the native large-title nav bar and `Stack.Toolbar`). Renders nothing on iOS.
 */
export function LargeTitle({ title, subtitle, trailing }: { title: string; subtitle?: string; trailing?: ReactNode }) {
  const insets = useSafeAreaInsets();
  if (Platform.OS === 'ios') return null;
  return (
    <View
      style={{
        paddingHorizontal: 20,
        // Android draws under the status bar (edge to edge).
        paddingTop: Platform.OS === 'android' ? insets.top + 16 : 20,
        paddingBottom: 12,
        flexDirection: 'row',
        alignItems: 'flex-end',
        gap: 12,
      }}>
      <View style={{ flex: 1 }}>
        {subtitle ? (
          <Text variant="footnote" tone="secondary" style={{ fontWeight: '600', marginBottom: 2 }}>
            {subtitle}
          </Text>
        ) : null}
        <Text variant="largeTitle" numberOfLines={2} accessibilityRole="header">
          {title}
        </Text>
      </View>
      {trailing}
    </View>
  );
}

/** Max readable content width on wide (web/iPad) screens, centred. */
export const contentWidth = { width: '100%' as const, maxWidth: 680, alignSelf: 'center' as const };
