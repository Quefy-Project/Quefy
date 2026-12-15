import { router } from 'expo-router';
import { View } from 'react-native';

import { t } from '@/i18n';
import { copyText, shareInvite } from '@/lib/dialogs';
import { useRoomStore } from '@/realtime/roomStore';
import { useTheme } from '@/theme/theme';
import { Button } from '@/ui/Button';
import { Pressable } from '@/ui/Pressable';
import { QrCode } from '@/ui/QrCode';
import { Text } from '@/ui/Text';

/** Code in large, spaced characters (e.g. "K7M 4QX"). */
export function CodeDisplay({ code, size = 34 }: { code: string; size?: number }) {
  return (
    <Text
      accessibilityLabel={code.split('').join(' ')}
      style={{ fontSize: size, lineHeight: size * 1.2, fontWeight: '800', letterSpacing: size * 0.18, fontVariant: ['tabular-nums'] }}
      // One line always: Roboto (Android) and large Dynamic Type are wider than SF at the same size.
      numberOfLines={1}
      adjustsFontSizeToFit
      minimumFontScale={0.6}
      selectable>
      {code.slice(0, 3)} {code.slice(3)}
    </Text>
  );
}

/** Invite: QR (opens the big version), the code, share and copy. */
export function InviteCard({ roomId, compact }: { roomId: string; compact?: boolean }) {
  const { colors } = useTheme();
  const room = useRoomStore((s) => s.room);
  if (!room) return null;
  return (
    <View style={{ marginHorizontal: 16, marginBottom: 28, padding: 20, borderRadius: 30, backgroundColor: colors.grouped2, gap: 16 }}>
      <View style={{ flexDirection: compact ? 'row' : 'column', alignItems: 'center', gap: 18 }}>
        <Pressable onPress={() => router.push(`/room/${roomId}/invite`)} accessibilityRole="button" accessibilityLabel={t('invite.title')} style={({ pressed }) => ({ transform: [{ scale: pressed ? 0.97 : 1 }] })}>
          <QrCode value={room.inviteUrl} size={compact ? 116 : 188} label={t('invite.title')} />
        </Pressable>
        <View style={{ flex: compact ? 1 : undefined, alignItems: compact ? 'flex-start' : 'center', gap: 4 }}>
          <Text variant="footnote" tone="secondary" style={{ fontWeight: '600' }}>
            {t('party.code')}
          </Text>
          <CodeDisplay code={room.code} size={compact ? 28 : 34} />
          <Text variant="footnote" tone="secondary" style={{ textAlign: compact ? 'left' : 'center', marginTop: 2 }}>
            {t('party.inviteBody')}
          </Text>
        </View>
      </View>
      <View style={{ flexDirection: 'row', gap: 10 }}>
        <Button title={t('common.share')} icon="square.and.arrow.up" variant="tinted" onPress={() => shareInvite(room.inviteUrl)} style={{ flex: 1 }} />
        <Button title={t('common.copyLink')} icon="link" variant="gray" onPress={() => copyText(room.inviteUrl)} style={{ flex: 1 }} />
      </View>
    </View>
  );
}
