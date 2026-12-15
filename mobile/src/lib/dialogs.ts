import * as Clipboard from 'expo-clipboard';
import { Alert, Platform, Share } from 'react-native';

import { t } from '@/i18n';
import { toast } from '@/ui/Toast';

import { haptics } from './haptics';

/** Confirm before anything destructive (and only then). */
export function confirmDestructive(title: string, message: string, actionLabel: string): Promise<boolean> {
  if (Platform.OS === 'web') {
    return Promise.resolve(typeof window !== 'undefined' && window.confirm(`${title}\n\n${message}`));
  }
  return new Promise((resolve) => {
    Alert.alert(title, message, [
      { text: t('common.cancel'), style: 'cancel', onPress: () => resolve(false) },
      { text: actionLabel, style: 'destructive', onPress: () => resolve(true) },
    ]);
  });
}

export async function copyText(text: string) {
  await Clipboard.setStringAsync(text);
  haptics.success();
  toast.success(t('common.copied'), 'doc.on.doc');
}

/** System share sheet; falls back to copying the link where sharing isn't available. */
export async function shareInvite(url: string) {
  const message = t('party.shareMessage', { url });
  try {
    if (Platform.OS === 'web') {
      const nav = typeof navigator !== 'undefined' ? (navigator as Navigator & { share?: (d: ShareData) => Promise<void> }) : null;
      if (nav?.share) {
        await nav.share({ title: 'Quefy', text: message, url });
        return;
      }
      await copyText(url);
      return;
    }
    await Share.share(Platform.OS === 'ios' ? { message: t('party.shareMessage', { url: '' }).trim(), url } : { message });
  } catch {
    /* dismissed */
  }
}
