import { Platform } from 'react-native';

import type { ThemeColors } from '@/theme/palette';

type Detents = number[] | 'fitToContents';

/**
 * Sheet presentation (iOS 26: formSheet with grabber; web: bottom drawer). Sheets use the grouped
 * background like Settings (white cells on light grey): a transparent content view leaves the plain system
 * background at full height, where white rows and fields would vanish.
 */
export function sheetOptions(colors: ThemeColors, detents: Detents = [1]) {
  // Android: a full-screen dialog sliding up (Material's pattern for forms). Expo Go's bundled react-native-screens
  // lays an Android formSheet out and hit-tests it, but never slides it on screen: an invisible sheet that swallows
  // every touch (verified on Android 12, Expo Go 57.0.9). The sheet header's close button works the same.
  if (Platform.OS === 'android') {
    return {
      presentation: 'modal' as const,
      animation: 'slide_from_bottom' as const,
      headerShown: false,
      contentStyle: { backgroundColor: colors.grouped },
    };
  }
  return {
    presentation: 'formSheet' as const,
    sheetAllowedDetents: detents,
    sheetGrabberVisible: true,
    sheetInitialDetentIndex: 0,
    headerShown: false,
    contentStyle: { backgroundColor: colors.grouped },
    webModalStyle: { width: 'min(560px, 100vw)', border: 'none' },
  };
}
