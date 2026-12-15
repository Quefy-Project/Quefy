import { NavigationBar } from 'expo-navigation-bar';
import { StatusBar } from 'expo-status-bar';
import * as SystemUI from 'expo-system-ui';
import { useEffect } from 'react';
import { Platform } from 'react-native';

// Like expo-status-bar: the most recently mounted SystemBars wins, and unmounting restores the previous one
// (Welcome stays mounted under a pushed room).
const backgrounds: { color: string }[] = [];

function applyBackground() {
  const top = backgrounds[backgrounds.length - 1];
  if (top) SystemUI.setBackgroundColorAsync(top.color).catch(() => undefined);
}

/**
 * Status bar and Android navigation bar glyphs for the screen (`light` = light glyphs for dark screens), plus the
 * Android window colour in `background`: Expo Go on Android < 15 doesn't draw the app under the navigation bar,
 * so the window shows through there (a white strip under dark screens). Edge-to-edge builds draw the app there.
 */
export function SystemBars({ style, background }: { style: 'light' | 'dark'; background?: string }) {
  useEffect(() => {
    if (!background || Platform.OS !== 'android') return;
    const entry = { color: background };
    backgrounds.push(entry);
    applyBackground();
    return () => {
      backgrounds.splice(backgrounds.indexOf(entry), 1);
      applyBackground();
    };
  }, [background]);

  return (
    <>
      <StatusBar style={style} />
      <NavigationBar style={style} />
    </>
  );
}
