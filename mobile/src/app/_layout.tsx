import '@/global.css';

import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { DarkTheme, DefaultTheme, Stack, ThemeProvider as NavigationThemeProvider } from 'expo-router';
import * as SplashScreen from 'expo-splash-screen';
import { useEffect, useMemo, type PropsWithChildren } from 'react';
import { GestureHandlerRootView } from 'react-native-gesture-handler';

import { sheetOptions } from '@/lib/navigation';
import { SessionProvider, useSession } from '@/session/session';
import { ThemeProvider, useTheme } from '@/theme/theme';
import { ToastHost } from '@/ui/Toast';
import { SystemBars } from '@/ui/SystemBars';

SplashScreen.preventAutoHideAsync().catch(() => undefined);

const queryClient = new QueryClient({
  defaultOptions: {
    queries: { retry: 1, staleTime: 15_000, refetchOnWindowFocus: false },
    mutations: { retry: 0 },
  },
});

/** Native navigation chrome follows the semantic palette (tint = accent, backgrounds = system). */
function NavigationTheme({ children }: PropsWithChildren) {
  const { dark, colors } = useTheme();
  const theme = useMemo(() => {
    const base = dark ? DarkTheme : DefaultTheme;
    return {
      ...base,
      colors: {
        ...base.colors,
        primary: colors.accent,
        background: colors.bg,
        card: colors.bg,
        text: colors.label,
        border: colors.separator,
        notification: colors.red,
      },
    };
  }, [dark, colors]);
  return <NavigationThemeProvider value={theme}>{children}</NavigationThemeProvider>;
}

function HideSplashWhenReady() {
  const { status } = useSession();
  useEffect(() => {
    if (status !== 'loading') SplashScreen.hideAsync().catch(() => undefined);
  }, [status]);
  // Never keep the splash forever (e.g. the server is slow to answer).
  useEffect(() => {
    const id = setTimeout(() => SplashScreen.hideAsync().catch(() => undefined), 2500);
    return () => clearTimeout(id);
  }, []);
  return null;
}

function RootStack() {
  const { colors, dark } = useTheme();
  return (
    <>
      <SystemBars style={dark ? 'light' : 'dark'} background={colors.bg} />
      <Stack screenOptions={{ headerShown: false, contentStyle: { backgroundColor: colors.bg } }}>
        <Stack.Screen name="index" />
        <Stack.Screen name="profile" options={sheetOptions(colors, [0.62, 1])} />
        <Stack.Screen name="host" options={sheetOptions(colors, [1])} />
        <Stack.Screen name="join/enter" options={sheetOptions(colors, [0.5, 1])} />
        <Stack.Screen
          name="join/scan"
          options={{ presentation: 'fullScreenModal', animation: 'fade', contentStyle: { backgroundColor: '#000' } }}
        />
        <Stack.Screen name="join/[code]" options={{ animation: 'fade' }} />
        <Stack.Screen name="recap/[roomId]" options={{ gestureEnabled: false, animation: 'fade' }} />
        <Stack.Screen name="room/[roomId]" options={{ gestureEnabled: false, animation: 'fade' }} />
      </Stack>
    </>
  );
}

export default function RootLayout() {
  return (
    <GestureHandlerRootView style={{ flex: 1 }}>
      <QueryClientProvider client={queryClient}>
        <ThemeProvider>
          <NavigationTheme>
            <SessionProvider>
              <HideSplashWhenReady />
              <RootStack />
            </SessionProvider>
            <ToastHost />
          </NavigationTheme>
        </ThemeProvider>
      </QueryClientProvider>
    </GestureHandlerRootView>
  );
}
