import { useQuery } from '@tanstack/react-query';
import { LinearGradient } from 'expo-linear-gradient';
import { useRouter } from 'expo-router';
import { ActivityIndicator, Platform, ScrollView, View } from 'react-native';
import Animated, { FadeInDown } from 'react-native-reanimated';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { api } from '@/api/endpoints';
import type { MyRoomDto } from '@/api/types';
import { t } from '@/i18n';
import { haptics } from '@/lib/haptics';
import { useSession } from '@/session/session';
import { BRAND_MESH } from '@/theme/brand';
import { useTheme } from '@/theme/theme';
import { Avatar } from '@/ui/Avatar';
import { Button } from '@/ui/Button';
import { Glass } from '@/ui/Glass';
import { Icon } from '@/ui/Icon';
import type { IconName } from '@/ui/icons';
import { Mesh } from '@/ui/Mesh';
import { Pressable, PressableScale } from '@/ui/Pressable';
import { contentWidth } from '@/ui/Screen';
import { Text } from '@/ui/Text';
import { SystemBars } from '@/ui/SystemBars';

const WHITE_2 = 'rgba(255,255,255,0.72)';
const WHITE_3 = 'rgba(255,255,255,0.5)';

function Feature({ icon, title, body, index }: { icon: IconName; title: string; body: string; index: number }) {
  const { reduceMotion } = useTheme();
  return (
    <Animated.View
      entering={reduceMotion ? undefined : FadeInDown.delay(180 + index * 90).springify().damping(18)}
      style={{ flexDirection: 'row', gap: 16, alignItems: 'flex-start' }}>
      <View style={{ width: 36, alignItems: 'center', paddingTop: 2 }}>
        <Icon name={icon} size={26} color="#FFFFFF" weight="medium" />
      </View>
      <View style={{ flex: 1, gap: 2 }}>
        <Text variant="headline" tone="white">
          {title}
        </Text>
        <Text variant="subhead" tone="inherit" style={{ color: WHITE_2 }}>
          {body}
        </Text>
      </View>
    </Animated.View>
  );
}

function RecentRow({ room, onPress }: { room: MyRoomDto; onPress: () => void }) {
  return (
    <Pressable
      onPress={onPress}
      accessibilityRole="button"
      accessibilityLabel={`${room.name}, ${t(`role.${room.role}`)}, ${room.isActive ? t('welcome.live') : t('welcome.ended')}`}
      style={({ pressed }) => ({
        flexDirection: 'row',
        alignItems: 'center',
        gap: 14,
        paddingHorizontal: 16,
        minHeight: 64,
        backgroundColor: pressed ? 'rgba(255,255,255,0.08)' : 'transparent',
      })}>
      <View
        style={{
          width: 40,
          height: 40,
          borderRadius: 12,
          backgroundColor: 'rgba(255,255,255,0.14)',
          alignItems: 'center',
          justifyContent: 'center',
        }}>
        <Icon name={room.role === 'guest' ? 'music.note.list' : 'crown.fill'} size={18} color="#FFFFFF" />
      </View>
      <View style={{ flex: 1, gap: 2 }}>
        <Text variant="body" tone="white" style={{ fontWeight: '600' }} numberOfLines={1}>
          {room.name}
        </Text>
        <Text variant="footnote" tone="inherit" style={{ color: WHITE_3 }} numberOfLines={1}>
          {t(`role.${room.role}`)} · {t('common.people', { count: room.memberCount })}
        </Text>
      </View>
      {room.isActive ? (
        <View style={{ flexDirection: 'row', alignItems: 'center', gap: 6 }}>
          <View style={{ width: 8, height: 8, borderRadius: 4, backgroundColor: '#30D158' }} />
          <Text variant="footnote" tone="white" style={{ fontWeight: '600' }}>
            {t('welcome.live')}
          </Text>
        </View>
      ) : (
        <Text variant="footnote" tone="inherit" style={{ color: WHITE_3 }}>
          {t('welcome.ended')}
        </Text>
      )}
      <Icon name="chevron.right" size={13} color={WHITE_3} weight="bold" />
    </Pressable>
  );
}

/**
 * Welcome: a branded poster (content layer = colour field) with the two choices that matter,
 * Join or Host, as floating glass controls at the bottom.
 */
export default function Welcome() {
  const insets = useSafeAreaInsets();
  const router = useRouter();
  const { status, user, retry } = useSession();
  const { reduceMotion } = useTheme();
  const ready = status === 'ready';

  const rooms = useQuery({ queryKey: ['myRooms', user?.id], queryFn: api.myRooms, enabled: ready });
  const recent = (rooms.data ?? [])
    .slice()
    .sort((a, b) => Number(b.isActive) - Number(a.isActive) || Date.parse(b.lastActiveAt) - Date.parse(a.lastActiveAt))
    .slice(0, 4);

  const join = () => {
    haptics.light();
    router.push(Platform.OS === 'web' ? '/join/enter' : '/join/scan');
  };

  return (
    <View style={{ flex: 1, backgroundColor: '#0D1035' }}>
      <SystemBars style="light" background="#0D1035" />
      <Mesh colors={BRAND_MESH} />
      <LinearGradient
        colors={['rgba(8,8,28,0)', 'rgba(8,8,28,0.65)']}
        style={{ position: 'absolute', left: 0, right: 0, bottom: 0, height: '50%' }}
        pointerEvents="none"
      />

      <ScrollView
        contentContainerStyle={{ paddingTop: insets.top + 8, paddingBottom: insets.bottom + 210 }}
        showsVerticalScrollIndicator={false}>
        <View style={[contentWidth, { paddingHorizontal: 24 }]}>
          {/* top bar: profile */}
          <View style={{ height: 52, flexDirection: 'row', justifyContent: 'flex-end', alignItems: 'center' }}>
            {user ? (
              <PressableScale
                onPress={() => router.push('/profile')}
                accessibilityRole="button"
                accessibilityLabel={`${t('welcome.profile')}: ${user.displayName}`}
                scaleTo={0.92}>
                <Glass interactive scheme="dark" style={{ borderRadius: 24, padding: 4, flexDirection: 'row', alignItems: 'center', gap: 8, paddingRight: 14 }}>
                  <Avatar name={user.displayName} color={user.avatarColor} size={36} />
                  <Text variant="subhead" tone="white" style={{ fontWeight: '600', maxWidth: 160 }} numberOfLines={1}>
                    {user.displayName}
                  </Text>
                </Glass>
              </PressableScale>
            ) : null}
          </View>

          {/* hero */}
          <Animated.View entering={reduceMotion ? undefined : FadeInDown.springify().damping(18)} style={{ marginTop: 28 }}>
            <LinearGradient
              colors={['#7D6BFF', '#C24BD0', '#FF5E8A']}
              start={{ x: 0, y: 0 }}
              end={{ x: 1, y: 1 }}
              style={{
                width: 76,
                height: 76,
                borderRadius: 20,
                alignItems: 'center',
                justifyContent: 'center',
                borderWidth: 1,
                borderColor: 'rgba(255,255,255,0.28)',
              }}>
              <Icon name="music.note.list" size={36} color="#FFFFFF" weight="semibold" />
            </LinearGradient>
            <Text
              tone="white"
              accessibilityRole="header"
              style={{ fontSize: 58, lineHeight: 64, fontWeight: '800', marginTop: 22, letterSpacing: Platform.OS === 'web' ? -1.5 : 0 }}>
              Quefy
            </Text>
            <Text variant="title3" tone="inherit" style={{ color: WHITE_2, fontWeight: '500', marginTop: 4, maxWidth: 360 }}>
              {t('welcome.tagline')}
            </Text>
          </Animated.View>

          {/* status / recents / features */}
          <View style={{ marginTop: 40 }}>
            {status === 'loading' ? (
              <View style={{ flexDirection: 'row', alignItems: 'center', gap: 10 }}>
                <ActivityIndicator color="#FFFFFF" />
                <Text variant="subhead" tone="inherit" style={{ color: WHITE_2 }}>
                  {t('welcome.connecting')}
                </Text>
              </View>
            ) : status === 'offline' ? (
              <View style={{ backgroundColor: 'rgba(255,255,255,0.1)', borderRadius: 24, padding: 18, gap: 10 }}>
                <View style={{ flexDirection: 'row', gap: 10, alignItems: 'center' }}>
                  <Icon name="wifi.slash" size={20} color="#FFFFFF" />
                  <Text variant="headline" tone="white" style={{ flex: 1 }}>
                    {t('welcome.offlineTitle')}
                  </Text>
                </View>
                <Text variant="subhead" tone="inherit" style={{ color: WHITE_2 }}>
                  {t('welcome.offlineBody')}
                </Text>
                <Button title={t('common.retry')} icon="arrow.clockwise" variant="glass" glassScheme="dark" labelColor="#FFFFFF" size="small" onPress={retry} style={{ alignSelf: 'flex-start' }} />
              </View>
            ) : ready && rooms.isLoading ? (
              // Don't flash the onboarding to a returning user while their parties load.
              <View style={{ gap: 10 }} accessibilityLabel={t('common.loading')} accessibilityRole="progressbar">
                <View style={{ width: 120, height: 20, borderRadius: 8, backgroundColor: 'rgba(255,255,255,0.14)' }} />
                <View style={{ height: 72, borderRadius: 24, backgroundColor: 'rgba(255,255,255,0.1)' }} />
              </View>
            ) : ready && rooms.isError ? (
              <View style={{ backgroundColor: 'rgba(255,255,255,0.1)', borderRadius: 24, padding: 18, gap: 10 }}>
                <Text variant="headline" tone="white">
                  {t('welcome.recentsError')}
                </Text>
                <Button title={t('common.retry')} icon="arrow.clockwise" variant="glass" glassScheme="dark" labelColor="#FFFFFF" size="small" onPress={() => rooms.refetch()} style={{ alignSelf: 'flex-start' }} />
              </View>
            ) : recent.length > 0 ? (
              <View>
                <Text variant="headline" tone="white" style={{ marginBottom: 10, marginLeft: 2 }} accessibilityRole="header">
                  {t('welcome.recent')}
                </Text>
                <View style={{ backgroundColor: 'rgba(255,255,255,0.1)', borderRadius: 24, overflow: 'hidden' }}>
                  {recent.map((r, i) => (
                    <View key={r.roomId}>
                      {i > 0 && <View style={{ height: 0.5, backgroundColor: 'rgba(255,255,255,0.14)', marginLeft: 70 }} />}
                      <RecentRow
                        room={r}
                        onPress={() => {
                          haptics.light();
                          if (r.isActive) router.push(`/room/${r.roomId}/queue`);
                          else router.push({ pathname: '/recap/[roomId]', params: { roomId: r.roomId } });
                        }}
                      />
                    </View>
                  ))}
                </View>
              </View>
            ) : (
              <View style={{ gap: 22 }}>
                <Feature index={0} icon="person.2.fill" title={t('welcome.f1.title')} body={t('welcome.f1.body')} />
                <Feature index={1} icon="forward.fill" title={t('welcome.f2.title')} body={t('welcome.f2.body')} />
                <Feature index={2} icon="sparkles" title={t('welcome.f3.title')} body={t('welcome.f3.body')} />
              </View>
            )}
          </View>
        </View>
      </ScrollView>

      {/* control layer */}
      <View
        pointerEvents="box-none"
        style={{ position: 'absolute', left: 0, right: 0, bottom: 0, paddingBottom: insets.bottom + 12, paddingHorizontal: 24 }}>
        <View style={[contentWidth, { maxWidth: 480, gap: 12 }]}>
          <Button
            title={t('welcome.join')}
            icon={Platform.OS === 'web' ? 'keyboard' : 'qrcode.viewfinder'}
            variant="prominent"
            color="#FFFFFF"
            labelColor="#0B0B1A"
            size="large"
            glassScheme="light"
            disabled={!ready}
            onPress={join}
            testID="join"
          />
          <Button
            title={t('welcome.host')}
            icon="party.popper.fill"
            variant="glass"
            glassScheme="dark"
            labelColor="#FFFFFF"
            size="large"
            disabled={!ready}
            onPress={() => {
              haptics.light();
              router.push('/host');
            }}
            testID="host"
          />
          {Platform.OS !== 'web' ? (
            <Button
              title={t('welcome.enterCode')}
              variant="plain"
              labelColor={WHITE_2}
              size="small"
              disabled={!ready}
              onPress={() => router.push('/join/enter')}
              style={{ alignSelf: 'center' }}
            />
          ) : null}
        </View>
      </View>
    </View>
  );
}
