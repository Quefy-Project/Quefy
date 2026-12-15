import { Stack } from 'expo-router';
import { Platform } from 'react-native';

import { useTheme } from '@/theme/theme';

/**
 * Stack inside each tab: transparent large-title nav bar (iOS 26 glass bar buttons, scroll edge
 * effect, content runs underneath). The web draws its own large title instead.
 */
export function TabStack({ grouped }: { grouped?: boolean }) {
  const { colors } = useTheme();
  return (
    <Stack
      screenOptions={{
        headerShown: Platform.OS === 'ios',
        headerTransparent: true,
        headerLargeTitle: true,
        headerLargeTitleShadowVisible: false,
        headerShadowVisible: false,
        headerTintColor: colors.accent,
        headerTitleStyle: { color: colors.label },
        headerLargeTitleStyle: { color: colors.label },
        headerBackButtonDisplayMode: 'minimal',
        contentStyle: { backgroundColor: grouped ? colors.grouped : colors.bg },
      }}
    />
  );
}
