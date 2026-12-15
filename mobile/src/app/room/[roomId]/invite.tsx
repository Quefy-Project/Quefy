import { router } from 'expo-router';
import { View, useWindowDimensions } from 'react-native';

import { CodeDisplay } from '@/components/InviteCard';
import { t } from '@/i18n';
import { copyText, shareInvite } from '@/lib/dialogs';
import { useRoomStore } from '@/realtime/roomStore';
import { Button } from '@/ui/Button';
import { QrCode } from '@/ui/QrCode';
import { SheetScreen } from '@/ui/SheetHeader';
import { Text } from '@/ui/Text';

/** Big QR to hold up for the room: guests scan it with the Camera app, no install needed. */
export default function InviteSheet() {
  const { width } = useWindowDimensions();
  const room = useRoomStore((s) => s.room);
  const size = Math.min(width - 112, 300);

  return (
    <SheetScreen header={{ title: t('invite.title'), onClose: () => router.back() }}>
      {room ? (
        <View style={{ alignItems: 'center', paddingHorizontal: 24, gap: 18, marginTop: 8 }}>
          <Text variant="title2" style={{ textAlign: 'center' }} numberOfLines={2}>
            {room.name}
          </Text>
          <QrCode value={room.inviteUrl} size={size} label={t('invite.title')} />
          <View style={{ alignItems: 'center', gap: 2, marginTop: 4 }}>
            <Text variant="footnote" tone="secondary" style={{ fontWeight: '600' }}>
              {t('party.code')}
            </Text>
            <CodeDisplay code={room.code} size={40} />
          </View>
          <Text variant="subhead" tone="secondary" style={{ textAlign: 'center', maxWidth: 320 }}>
            {t('party.inviteBody')}
          </Text>
          <View style={{ width: '100%', maxWidth: 420, gap: 10, marginTop: 6 }}>
            <Button title={t('common.share')} icon="square.and.arrow.up" variant="prominent" size="large" onPress={() => shareInvite(room.inviteUrl)} />
            <Button title={t('common.copyLink')} icon="link" variant="gray" size="large" onPress={() => copyText(room.inviteUrl)} />
          </View>
        </View>
      ) : null}
    </SheetScreen>
  );
}
