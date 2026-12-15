import { useQuery } from '@tanstack/react-query';
import { LinearGradient } from 'expo-linear-gradient';
import { useCanGoBack, useLocalSearchParams, useRouter } from 'expo-router';
import { useState } from 'react';
import { ActivityIndicator, KeyboardAvoidingView, Platform, ScrollView, View } from 'react-native';
import Animated, { FadeInDown } from 'react-native-reanimated';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { isApiError } from '@/api/client';
import { api } from '@/api/endpoints';
import { errorMessage } from '@/api/errors';
import { t } from '@/i18n';
import { artworkMesh } from '@/lib/color';
import { normalizeCode } from '@/lib/format';
import { haptics } from '@/lib/haptics';
import { useSession } from '@/session/session';
import { BRAND_MESH } from '@/theme/brand';
import { useTheme } from '@/theme/theme';
import { Artwork } from '@/ui/Artwork';
import { Avatar } from '@/ui/Avatar';
import { Button, IconButton } from '@/ui/Button';
import { Field } from '@/ui/Controls';
import { Icon } from '@/ui/Icon';
import type { IconName } from '@/ui/icons';
import { Mesh } from '@/ui/Mesh';
import { contentWidth } from '@/ui/Screen';
import { Text } from '@/ui/Text';
import { toast } from '@/ui/Toast';
import { SystemBars } from '@/ui/SystemBars';

const W2 = 'rgba(255,255,255,0.72)';
const W3 = 'rgba(255,255,255,0.5)';
const PILL = 'rgba(255,255,255,0.14)';

function Pill({ icon, label }: { icon: IconName; label: string }) {
  return (
    <View style={{ flexDirection: 'row', alignItems: 'center', gap: 6, height: 32, paddingHorizontal: 12, borderRadius: 16, backgroundColor: PILL }}>
      <Icon name={icon} size={14} color="#FFFFFF" />
      <Text variant="subhead" tone="white" style={{ fontWeight: '600' }}>
        {label}
      </Text>
    </View>
  );
}

/** Party preview → Join. The zero-install web entry point (QR → camera → browser). */
export default function JoinPreview() {
  const params = useLocalSearchParams<{ code: string }>();
  const code = normalizeCode(params.code ?? '');
  const router = useRouter();
  const canGoBack = useCanGoBack(); // not router.canGoBack() in render: expo-router 58 warns (stale value)
  const insets = useSafeAreaInsets();
  const { reduceMotion } = useTheme();
  const { status, user, nameConfirmed, updateProfile, retry } = useSession();
  const [name, setName] = useState('');
  const [joining, setJoining] = useState(false);

  const preview = useQuery({
    queryKey: ['preview', code],
    queryFn: () => api.previewRoom(code),
    enabled: status === 'ready' && code.length === 6,
    retry: (n, e) => !(isApiError(e) && e.status >= 400 && e.status < 500) && n < 2,
  });
  const room = preview.data;
  const errorCode = isApiError(preview.error) ? preview.error.code : null;

  const home = () => (canGoBack ? router.back() : router.replace('/'));
  const mesh = room?.nowPlaying?.artworkColor ? artworkMesh(room.nowPlaying.artworkColor) : BRAND_MESH;
  const rejoin = !!room?.myRole;
  const needsName = !nameConfirmed && !rejoin;
  const canJoin = !!room && room.isActive && !room.isBanned && (!needsName || name.trim().length > 0) && !joining;

  const join = async () => {
    if (!room || !user || !canJoin) return;
    setJoining(true);
    try {
      if (needsName) await updateProfile({ displayName: name.trim(), avatarColor: user.avatarColor });
      const res = await api.joinRoom(code);
      haptics.success();
      router.replace(`/room/${res.roomId}/queue`);
    } catch (e) {
      haptics.error();
      toast.error(errorMessage(e));
      // The party may have filled up, ended or banned us meanwhile: show its real state instead of a dead button.
      if (isApiError(e) && e.status >= 400 && e.status < 500) preview.refetch();
      setJoining(false);
    }
  };

  let body: React.ReactNode;
  if (status === 'loading' || (preview.isLoading && status === 'ready')) {
    body = (
      <View style={{ flex: 1, alignItems: 'center', justifyContent: 'center', minHeight: 360 }}>
        <ActivityIndicator color="#FFFFFF" size="large" />
      </View>
    );
  } else if (status === 'offline' || (preview.isError && !errorCode?.startsWith('room_not_found'))) {
    body = (
      <View style={{ gap: 12, marginTop: 80 }}>
        <Icon name="wifi.slash" size={40} color="#FFFFFF" />
        <Text variant="title1" tone="white">
          {t('welcome.offlineTitle')}
        </Text>
        <Text variant="body" tone="inherit" style={{ color: W2 }}>
          {preview.error ? errorMessage(preview.error) : t('welcome.offlineBody')}
        </Text>
        <Button title={t('common.retry')} icon="arrow.clockwise" variant="glass" glassScheme="dark" labelColor="#FFFFFF" onPress={() => (status === 'offline' ? retry() : preview.refetch())} style={{ alignSelf: 'flex-start', marginTop: 8 }} />
      </View>
    );
  } else if (!room || errorCode === 'room_not_found' || code.length !== 6 || !room.isActive || room.isBanned) {
    const kind = room?.isBanned ? 'banned' : room && !room.isActive ? 'ended' : 'notFound';
    body = (
      <View style={{ gap: 12, marginTop: 80 }}>
        <Icon name={kind === 'banned' ? 'nosign' : kind === 'ended' ? 'clock.arrow.circlepath' : 'magnifyingglass'} size={40} color="#FFFFFF" />
        <Text variant="title1" tone="white" accessibilityRole="header">
          {t(`join.${kind}Title`)}
        </Text>
        <Text variant="body" tone="inherit" style={{ color: W2 }}>
          {t(`join.${kind}Body`)}
        </Text>
        <Button title={t('join.home')} variant="glass" glassScheme="dark" labelColor="#FFFFFF" onPress={() => router.replace('/')} style={{ alignSelf: 'flex-start', marginTop: 8 }} />
      </View>
    );
  } else {
    body = (
      <Animated.View entering={reduceMotion ? undefined : FadeInDown.springify().damping(18)} style={{ gap: 0 }}>
        <View style={{ flexDirection: 'row', alignItems: 'center', gap: 12, marginTop: 36 }}>
          <Avatar name={room.host.displayName} color={room.host.avatarColor} size={44} />
          <Text variant="subhead" tone="inherit" style={{ color: W2, fontWeight: '600', flex: 1 }} numberOfLines={1}>
            {t('join.hosting', { name: room.host.displayName })}
          </Text>
        </View>
        <Text tone="white" accessibilityRole="header" style={{ fontSize: 40, lineHeight: 46, fontWeight: '800', marginTop: 14, letterSpacing: Platform.OS === 'web' ? -1 : 0 }} numberOfLines={3}>
          {room.name}
        </Text>
        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8, marginTop: 16 }}>
          <Pill icon="person.2.fill" label={t('common.people', { count: room.memberCount })} />
          {room.vibeName ? <Pill icon="sparkles" label={room.vibeName} /> : null}
          <Pill icon="qrcode" label={room.code} />
        </View>

        {room.nowPlaying ? (
          <View style={{ flexDirection: 'row', alignItems: 'center', gap: 14, marginTop: 28, padding: 12, borderRadius: 24, backgroundColor: PILL }}>
            <Artwork uri={room.nowPlaying.artworkSmallUrl ?? room.nowPlaying.artworkUrl} color={room.nowPlaying.artworkColor} size={60} radius={12} />
            <View style={{ flex: 1, gap: 2 }}>
              <Text variant="caption1" tone="inherit" style={{ color: W3, fontWeight: '700', textTransform: 'uppercase', letterSpacing: 0.4 }}>
                {t('join.nowPlaying')}
              </Text>
              <Text variant="headline" tone="white" numberOfLines={1}>
                {room.nowPlaying.title}
              </Text>
              <Text variant="subhead" tone="inherit" style={{ color: W2 }} numberOfLines={1}>
                {room.nowPlaying.artist}
              </Text>
            </View>
            <Icon name="waveform" size={20} color="#FFFFFF" />
          </View>
        ) : null}

        {needsName ? (
          <View style={{ marginTop: 28, gap: 8 }}>
            <Text variant="headline" tone="white" style={{ marginLeft: 4 }}>
              {t('join.joinAs')}
            </Text>
            <Field
              value={name}
              onChangeText={setName}
              placeholder={t('profile.namePlaceholder')}
              placeholderTextColor={W3}
              maxLength={32}
              autoFocus={Platform.OS === 'web'}
              textContentType="nickname"
              returnKeyType="join"
              onSubmitEditing={join}
              accessibilityLabel={t('profile.name')}
              containerStyle={{ backgroundColor: PILL }}
              style={{ color: '#FFFFFF' }}
              selectionColor="#FFFFFF"
            />
          </View>
        ) : user ? (
          <View style={{ flexDirection: 'row', alignItems: 'center', gap: 10, marginTop: 28 }}>
            <Text variant="subhead" tone="inherit" style={{ color: W2 }}>
              {t('join.joinAs')}
            </Text>
            <Avatar name={user.displayName} color={user.avatarColor} size={26} />
            <Text variant="subhead" tone="white" style={{ fontWeight: '600', flexShrink: 1 }} numberOfLines={1}>
              {user.displayName}
            </Text>
            <Button title={t('common.edit')} variant="plain" size="small" labelColor="#FFFFFF" onPress={() => router.push('/profile')} style={{ alignSelf: 'auto' }} />
          </View>
        ) : null}
      </Animated.View>
    );
  }

  const showJoin = !!room && room.isActive && !room.isBanned;

  return (
    <KeyboardAvoidingView style={{ flex: 1, backgroundColor: '#0D1035' }} behavior={Platform.OS === 'ios' ? 'padding' : undefined}>
      <SystemBars style="light" background="#0D1035" />
      <Mesh colors={mesh} />
      <LinearGradient colors={['rgba(0,0,0,0.05)', 'rgba(0,0,0,0.45)']} style={{ position: 'absolute', top: 0, left: 0, right: 0, bottom: 0 }} pointerEvents="none" />

      <ScrollView keyboardShouldPersistTaps="handled" contentContainerStyle={{ paddingTop: insets.top + 8, paddingBottom: insets.bottom + 140, flexGrow: 1 }}>
        <View style={[contentWidth, { paddingHorizontal: 24, maxWidth: 560 }]}>
          <View style={{ height: 52, justifyContent: 'center' }}>
            <IconButton icon={canGoBack ? 'xmark' : 'music.note.list'} label={t('common.close')} onPress={home} scheme="dark" color="#FFFFFF" />
          </View>
          {body}
        </View>
      </ScrollView>

      {showJoin ? (
        <View style={{ position: 'absolute', left: 0, right: 0, bottom: 0, paddingHorizontal: 24, paddingBottom: insets.bottom + 12 }}>
          <Button
            title={rejoin ? t('join.rejoin') : t('join.join')}
            loadingTitle={t('join.joining')}
            icon="party.popper.fill"
            variant="prominent"
            color="#FFFFFF"
            labelColor="#0B0B1A"
            glassScheme="light"
            size="large"
            loading={joining}
            disabled={!canJoin}
            onPress={join}
            style={[contentWidth, { maxWidth: 480 }]}
          />
        </View>
      ) : null}
    </KeyboardAvoidingView>
  );
}
