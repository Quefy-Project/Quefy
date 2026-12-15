import { useMutation, useQuery } from '@tanstack/react-query';
import * as Device from 'expo-device';
import { router } from 'expo-router';
import { useEffect, useState } from 'react';
import { ActivityIndicator, Platform, View } from 'react-native';
import Animated, { FadeIn } from 'react-native-reanimated';

import { api } from '@/api/endpoints';
import { errorMessage } from '@/api/errors';
import { CodeDisplay } from '@/components/InviteCard';
import { t } from '@/i18n';
import { withAlpha } from '@/lib/color';
import { copyText } from '@/lib/dialogs';
import { formatDuration } from '@/lib/format';
import { haptics } from '@/lib/haptics';
import { useIsModerator, useTicker, useRoomId } from '@/realtime/hooks';
import { useRoomStore } from '@/realtime/roomStore';
import { startPreviewSpeaker, stopPreviewSpeaker, useSpeakerState } from '@/speaker/previewSpeaker';
import { useTheme } from '@/theme/theme';
import { Button } from '@/ui/Button';
import { Icon } from '@/ui/Icon';
import { Pressable } from '@/ui/Pressable';
import type { IconName } from '@/ui/icons';
import { Row, Section } from '@/ui/List';
import { SheetScreen } from '@/ui/SheetHeader';
import { Text } from '@/ui/Text';
import { toast } from '@/ui/Toast';

const tablet = Device.deviceType === Device.DeviceType.TABLET;
// Apple product names on iOS only; Android gets the generic word.
const deviceWord = Platform.OS === 'ios' ? (tablet ? 'iPad' : 'iPhone') : tablet ? t('speaker.tablet') : t('speaker.phone');
const deviceLabel = Platform.OS === 'web' ? t('speaker.thisBrowser') : t('speaker.thisDevice', { device: deviceWord });

function Option({
  icon,
  title,
  body,
  selected,
  onPress,
  busy,
  color,
}: {
  icon: IconName;
  title: string;
  body: string;
  selected?: boolean;
  onPress: () => void;
  busy?: boolean;
  color: string;
}) {
  const { colors } = useTheme();
  return (
    <Pressable
      onPress={onPress}
      disabled={busy}
      accessibilityRole="button"
      accessibilityState={{ selected, busy }}
      style={({ pressed }) => ({
        flexDirection: 'row',
        gap: 14,
        padding: 16,
        borderRadius: 26,
        backgroundColor: selected ? withAlpha(color, 0.14) : colors.grouped2,
        borderWidth: 2,
        borderColor: selected ? color : 'transparent',
        transform: [{ scale: pressed ? 0.98 : 1 }],
      })}>
      <View style={{ width: 48, height: 48, borderRadius: 14, backgroundColor: color, alignItems: 'center', justifyContent: 'center' }}>
        <Icon name={icon} size={24} color="#FFFFFF" />
      </View>
      <View style={{ flex: 1, gap: 3 }}>
        <Text variant="headline">{title}</Text>
        <Text variant="subhead" tone="secondary">
          {body}
        </Text>
      </View>
      <View style={{ justifyContent: 'center' }}>
        {busy ? (
          <ActivityIndicator color={color} />
        ) : selected ? (
          <Icon name="checkmark.circle.fill" size={24} color={color} />
        ) : (
          <Icon name="chevron.right" size={13} color={colors.label3} weight="bold" />
        )}
      </View>
    </Pressable>
  );
}

function PairingCode({ roomId }: { roomId: string }) {
  const { colors } = useTheme();
  const code = useMutation({ mutationFn: () => api.pairingCode(roomId, 'spotifyBridge') });
  const bridgeOnline = useRoomStore((s) => s.playback?.speaker?.kind === 'spotifyBridge' && s.playback.speaker.isOnline);
  const now = useTicker(1000, !!code.data);
  const { mutate } = code;
  useEffect(() => {
    mutate();
  }, [mutate]);

  useEffect(() => {
    if (bridgeOnline && code.data) {
      haptics.success();
      toast.success(t('speaker.connected'), 'desktopcomputer');
    }
  }, [bridgeOnline, code.data]);

  const left = code.data ? Date.parse(code.data.expiresAt) - now : 0;
  const expired = !!code.data && left <= 0;

  return (
    <Animated.View entering={FadeIn} style={{ marginHorizontal: 16, marginTop: 14, padding: 20, borderRadius: 26, backgroundColor: colors.grouped2, gap: 14 }}>
      <Text variant="headline">{t('speaker.pairTitle')}</Text>
      {[t('speaker.pairStep1'), t('speaker.pairStep2'), t('speaker.pairStep3')].map((s, i) => (
        <View key={i} style={{ flexDirection: 'row', gap: 12, alignItems: 'flex-start' }}>
          <View style={{ width: 24, height: 24, borderRadius: 12, backgroundColor: colors.accent, alignItems: 'center', justifyContent: 'center' }}>
            <Text variant="caption1" tone="white" style={{ fontWeight: '700' }}>
              {i + 1}
            </Text>
          </View>
          <Text variant="subhead" style={{ flex: 1 }}>
            {s}
          </Text>
        </View>
      ))}
      {code.isPending ? (
        <ActivityIndicator style={{ marginVertical: 20 }} color={colors.label2} />
      ) : code.isError ? (
        <Text variant="subhead" tone="red">
          {errorMessage(code.error)}
        </Text>
      ) : code.data ? (
        <View style={{ alignItems: 'center', gap: 6, paddingVertical: 8 }}>
          {/* The code is single-use: once the bridge is online it is spent, so only the result stays. */}
          {!bridgeOnline ? (
            <>
              <View style={{ opacity: expired ? 0.35 : 1 }}>
                <CodeDisplay code={code.data.code} size={40} />
              </View>
              <Text variant="footnote" tone={expired ? 'red' : 'secondary'} style={{ fontVariant: ['tabular-nums'], fontWeight: '600' }}>
                {expired ? t('speaker.expired') : t('speaker.expiresIn', { time: formatDuration(left) })}
              </Text>
            </>
          ) : null}
          {!bridgeOnline ? (
            <Pressable
              onPress={() => copyText(code.data.serverUrl)}
              accessibilityRole="button"
              style={({ pressed }) => ({
                flexDirection: 'row',
                alignItems: 'center',
                gap: 8,
                marginTop: 10,
                paddingHorizontal: 14,
                height: 40,
                borderRadius: 20,
                backgroundColor: colors.fill3,
                opacity: pressed ? 0.6 : 1,
              })}>
              <Text variant="footnote" tone="secondary">
                {t('speaker.server')}
              </Text>
              <Text variant="subhead" style={{ fontWeight: '600' }} numberOfLines={1}>
                {code.data.serverUrl}
              </Text>
              <Icon name="doc.on.doc" size={14} color={colors.label2} />
            </Pressable>
          ) : null}
          {bridgeOnline ? (
            <View style={{ flexDirection: 'row', alignItems: 'center', gap: 8, marginTop: 10 }}>
              <Icon name="checkmark.circle.fill" size={18} color={colors.green} />
              <Text variant="subhead" tone="green" style={{ fontWeight: '600' }}>
                {t('speaker.connected')}
              </Text>
            </View>
          ) : (
            <View style={{ flexDirection: 'row', alignItems: 'center', gap: 8, marginTop: 10 }}>
              <ActivityIndicator size="small" color={colors.label3} />
              <Text variant="footnote" tone="secondary">
                {t('speaker.waiting')}
              </Text>
            </View>
          )}
          {expired && !bridgeOnline ? (
            <Button
              title={t('speaker.newCode')}
              icon="arrow.clockwise"
              variant="tinted"
              size="small"
              onPress={() => code.mutate()}
              style={{ alignSelf: 'center', marginTop: 8 }}
            />
          ) : null}
        </View>
      ) : null}
    </Animated.View>
  );
}

export default function SpeakerSheet() {
  const roomId = useRoomId();
  const { colors } = useTheme();
  const mod = useIsModerator();
  const speaker = useRoomStore((s) => s.playback?.speaker ?? null);
  const here = useSpeakerState();
  const playingHere = here.roomId === roomId && (here.status === 'starting' || here.status === 'connected' || here.status === 'reconnecting');
  const [mode, setMode] = useState<'none' | 'computer'>(speaker?.kind === 'spotifyBridge' ? 'computer' : 'none');
  const [busy, setBusy] = useState(false);

  const speakers = useQuery({ queryKey: ['speakers', roomId, speaker?.id, speaker?.isOnline], queryFn: () => api.speakers(roomId), enabled: mod });
  // This phone playing is already the selected card + "Stop Playing Here": don't repeat it as a status line
  // and again in the paired list (it read "iPhone · Connected" three times).
  const hereId = playingHere ? here.speakerId : null;
  const showStatus = !!speaker && !(mod && hereId === speaker.id);
  const otherSpeakers = (speakers.data ?? []).filter((s) => s.id !== hereId);

  const useThisDevice = async () => {
    if (playingHere) return;
    setBusy(true);
    try {
      await startPreviewSpeaker(roomId, Platform.OS === 'web' ? 'Quefy Web' : (Device.deviceName ?? deviceWord));
      haptics.success();
      toast.success(t('speaker.active'), 'speaker.wave.2.fill');
      router.back();
    } catch (e) {
      haptics.error();
      toast.error(errorMessage(e));
    } finally {
      setBusy(false);
    }
  };

  return (
    <SheetScreen header={{ title: t('speaker.title'), onClose: () => router.back() }}>
      {speaker && showStatus ? (
        <View style={{ marginHorizontal: 16, marginTop: 4, marginBottom: 18, flexDirection: 'row', alignItems: 'center', gap: 12 }}>
          <Icon name={speaker.kind === 'spotifyBridge' ? 'desktopcomputer' : 'iphone'} size={22} color={colors.label2} />
          <View style={{ flex: 1 }}>
            <Text variant="headline" numberOfLines={1}>
              {speaker.name}
            </Text>
            <Text variant="footnote" tone={speaker.isOnline ? 'green' : 'orange'} style={{ fontWeight: '600' }}>
              {speaker.isOnline ? t('speaker.connected') : t('speaker.offline')}
            </Text>
          </View>
        </View>
      ) : null}

      {!mod ? (
        <Text variant="subhead" tone="secondary" style={{ marginHorizontal: 20, marginTop: 8 }}>
          {t('speaker.readOnly')}
        </Text>
      ) : (
        <>
          <View style={{ marginHorizontal: 16, gap: 12 }}>
            <Option
              icon={Platform.OS === 'web' ? 'desktopcomputer' : 'iphone'}
              title={deviceLabel}
              body={t('speaker.thisDeviceBody')}
              selected={playingHere}
              busy={busy}
              color={colors.blue}
              onPress={useThisDevice}
            />
            <Option
              icon="desktopcomputer"
              title={t('speaker.computer')}
              body={t('speaker.computerBody')}
              selected={mode === 'computer' || speaker?.kind === 'spotifyBridge'}
              color={colors.green}
              onPress={() => {
                haptics.selection();
                setMode('computer');
              }}
            />
          </View>

          {playingHere ? (
            <Button
              title={t('speaker.stop')}
              icon="xmark"
              variant="destructive"
              onPress={() => stopPreviewSpeaker()}
              style={{ alignSelf: 'center', marginTop: 16 }}
            />
          ) : null}

          {mode === 'computer' ? <PairingCode roomId={roomId} /> : null}

          {otherSpeakers.length > 0 ? (
            <Section header={t('speaker.paired')} style={{ marginTop: 28 }}>
              {otherSpeakers.map((s) => (
                <Row
                  key={s.id}
                  title={s.name}
                  subtitle={s.isOnline ? t('speaker.connected') : t('speaker.offline')}
                  icon={s.kind === 'spotifyBridge' ? 'desktopcomputer' : 'iphone'}
                  iconColor={s.isOnline ? colors.green : colors.gray}
                  separatorInset={60}
                  trailing={
                    <Button
                      title={t('speaker.unpair')}
                      variant="plain"
                      size="small"
                      labelColor={colors.red}
                      onPress={async () => {
                        try {
                          if (here.speakerId === s.id) await stopPreviewSpeaker();
                          else await api.unpairSpeaker(roomId, s.id);
                          speakers.refetch();
                        } catch (e) {
                          toast.error(errorMessage(e));
                        }
                      }}
                      style={{ alignSelf: 'auto' }}
                    />
                  }
                />
              ))}
            </Section>
          ) : null}
        </>
      )}
    </SheetScreen>
  );
}
