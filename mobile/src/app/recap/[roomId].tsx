import { useQuery } from '@tanstack/react-query';
import { LinearGradient } from 'expo-linear-gradient';
import { useLocalSearchParams, useRouter } from 'expo-router';
import { ActivityIndicator, ScrollView, Share, View } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';

import { api } from '@/api/endpoints';
import { errorMessage } from '@/api/errors';
import type { RecapTrackDto } from '@/api/types';
import { t, tMaybe } from '@/i18n';
import { BRAND_MESH } from '@/theme/brand';
import { Artwork } from '@/ui/Artwork';
import { Avatar } from '@/ui/Avatar';
import { Button } from '@/ui/Button';
import { Mesh } from '@/ui/Mesh';
import { contentWidth } from '@/ui/Screen';
import { Text } from '@/ui/Text';
import { SystemBars } from '@/ui/SystemBars';

const W2 = 'rgba(255,255,255,0.72)';
const W3 = 'rgba(255,255,255,0.5)';
const PILL = 'rgba(255,255,255,0.14)';

function Stat({ value, label }: { value: string | number; label: string }) {
  return (
    <View
      accessible
      accessibilityLabel={`${value} ${label}`}
      style={{ flexBasis: '47%', flexGrow: 1, padding: 16, borderRadius: 22, backgroundColor: PILL, gap: 2 }}>
      <Text tone="white" style={{ fontSize: 34, lineHeight: 40, fontWeight: '800' }}>
        {value}
      </Text>
      <Text variant="subhead" tone="inherit" style={{ color: W2 }}>
        {label}
      </Text>
    </View>
  );
}

function TrackLine({ item, rank }: { item: RecapTrackDto; rank: number }) {
  return (
    <View style={{ flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 8 }}>
      <Text variant="headline" tone="inherit" style={{ color: W3, width: 20, textAlign: 'center' }}>
        {rank}
      </Text>
      <Artwork uri={item.track.artworkSmallUrl ?? item.track.artworkUrl} color={item.track.artworkColor} size={48} radius={10} />
      <View style={{ flex: 1 }}>
        <Text variant="headline" tone="white" numberOfLines={1}>
          {item.track.title}
        </Text>
        <Text variant="subhead" tone="inherit" style={{ color: W2 }} numberOfLines={1}>
          {item.track.artist} · {item.addedBy ? item.addedBy.displayName : t('queue.dj')}
        </Text>
      </View>
      {item.upvotes > 0 ? (
        <Text variant="subhead" tone="white" style={{ fontWeight: '600' }}>
          {`▲ ${item.upvotes}`}
        </Text>
      ) : null}
    </View>
  );
}

/** The party in numbers: shown when a party ends, and from Home for past parties. */
export default function RecapScreen() {
  const { roomId } = useLocalSearchParams<{ roomId: string }>();
  const router = useRouter();
  const insets = useSafeAreaInsets();
  const recap = useQuery({ queryKey: ['recap', roomId], queryFn: () => api.recap(roomId), enabled: !!roomId, staleTime: 60_000 });
  const r = recap.data;
  const done = () => {
    if (router.canDismiss()) router.dismissAll();
    router.replace('/');
  };

  let body: React.ReactNode;
  if (recap.isLoading) {
    body = (
      <View style={{ alignItems: 'center', minHeight: 360, justifyContent: 'center' }}>
        <ActivityIndicator color="#FFFFFF" size="large" />
      </View>
    );
  } else if (!r) {
    body = (
      <View style={{ gap: 12, marginTop: 80 }}>
        <Text variant="title1" tone="white">
          {t('recap.unavailable')}
        </Text>
        <Text variant="body" tone="inherit" style={{ color: W2 }}>
          {recap.error ? errorMessage(recap.error) : ''}
        </Text>
        <View style={{ flexDirection: 'row', gap: 8, marginTop: 8 }}>
          <Button title={t('common.retry')} variant="glass" glassScheme="dark" labelColor="#FFFFFF" onPress={() => recap.refetch()} />
          <Button title={t('common.done')} variant="plain" labelColor="#FFFFFF" onPress={done} />
        </View>
      </View>
    );
  } else {
    const vibe = r.vibeName ? (tMaybe(`preset.${r.vibeName}`) ?? r.vibeName) : null;
    const share = () => {
      const lines = [
        t('recap.shareTitle', { name: r.name }),
        t('recap.shareStats', { songs: r.songsPlayed, minutes: r.minutesPlayed, people: r.people }),
        r.topTracks[0] ? t('recap.shareTop', { title: r.topTracks[0].track.title, artist: r.topTracks[0].track.artist }) : '',
      ].filter(Boolean);
      Share.share({ message: lines.join('\n') }).catch(() => undefined);
    };
    body = (
      <View>
        <Text variant="subhead" tone="inherit" style={{ color: W2, fontWeight: '600', marginTop: 28, textTransform: 'uppercase', letterSpacing: 0.5 }}>
          {r.isActive ? t('recap.live') : t('recap.over')}
        </Text>
        <Text tone="white" accessibilityRole="header" style={{ fontSize: 38, lineHeight: 44, fontWeight: '800', marginTop: 6 }} numberOfLines={3}>
          {r.name}
        </Text>
        {vibe ? (
          <Text variant="body" tone="inherit" style={{ color: W2, marginTop: 4 }}>
            {vibe}
          </Text>
        ) : null}

        <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 10, marginTop: 24 }}>
          <Stat value={r.songsPlayed} label={t('recap.songs')} />
          <Stat value={r.minutesPlayed} label={t('recap.minutes')} />
          <Stat value={r.people} label={t('recap.people')} />
          <Stat value={r.votesCast} label={t('recap.votes')} />
        </View>

        {r.songsPlayed === 0 ? (
          <Text variant="body" tone="inherit" style={{ color: W2, marginTop: 28 }}>
            {t('recap.noSongs')}
          </Text>
        ) : null}

        {r.topTracks.length > 0 ? (
          <View style={{ marginTop: 32 }}>
            <Text variant="title3" tone="white" accessibilityRole="header" style={{ marginBottom: 6 }}>
              {t('recap.topTracks')}
            </Text>
            {r.topTracks.map((item, i) => (
              <TrackLine key={`${item.track.ref}-${i}`} item={item} rank={i + 1} />
            ))}
          </View>
        ) : null}

        {r.topContributors.length > 0 ? (
          <View style={{ marginTop: 32 }}>
            <Text variant="title3" tone="white" accessibilityRole="header" style={{ marginBottom: 6 }}>
              {t('recap.contributors')}
            </Text>
            {r.topContributors.map((c) => (
              <View key={c.person.id} style={{ flexDirection: 'row', alignItems: 'center', gap: 12, paddingVertical: 8 }}>
                <Avatar name={c.person.displayName} color={c.person.avatarColor} size={40} />
                <Text variant="headline" tone="white" style={{ flex: 1 }} numberOfLines={1}>
                  {c.person.displayName}
                </Text>
                <Text variant="subhead" tone="inherit" style={{ color: W2 }}>
                  {t('recap.songCount', { count: c.songsPlayed })}
                </Text>
              </View>
            ))}
          </View>
        ) : null}

        {r.aiDjSongs > 0 ? (
          <Text variant="footnote" tone="inherit" style={{ color: W3, marginTop: 24 }}>
            {t('recap.aiDj', { count: r.aiDjSongs })}
          </Text>
        ) : null}

        <View style={{ gap: 10, marginTop: 36 }}>
          <Button title={t('recap.share')} icon="square.and.arrow.up" variant="glass" glassScheme="dark" labelColor="#FFFFFF" size="large" onPress={share} />
          <Button title={t('common.done')} variant="plain" labelColor="#FFFFFF" onPress={done} />
        </View>
      </View>
    );
  }

  return (
    <View style={{ flex: 1, backgroundColor: '#0D1035' }}>
      <SystemBars style="light" background="#0D1035" />
      <Mesh colors={BRAND_MESH} />
      <LinearGradient colors={['rgba(0,0,0,0.05)', 'rgba(0,0,0,0.5)']} style={{ position: 'absolute', top: 0, left: 0, right: 0, bottom: 0 }} pointerEvents="none" />
      <ScrollView contentContainerStyle={{ paddingTop: insets.top + 8, paddingBottom: insets.bottom + 40 }} showsVerticalScrollIndicator={false}>
        <View style={[contentWidth, { paddingHorizontal: 24 }]}>{body}</View>
      </ScrollView>
    </View>
  );
}
