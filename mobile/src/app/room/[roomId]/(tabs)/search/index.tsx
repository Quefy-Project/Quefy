import { useMutation, useQuery } from '@tanstack/react-query';
import { Stack } from 'expo-router';
import { useEffect, useMemo, useRef, useState } from 'react';
import { ActivityIndicator, Keyboard, Platform, ScrollView, StyleSheet, TextInput, View } from 'react-native';
import type { SearchBarCommands } from 'react-native-screens';

import { api } from '@/api/endpoints';
import { errorMessage } from '@/api/errors';
import type { CatalogTrackDto, DjIntent } from '@/api/types';
import { tabBottomPadding } from '@/components/RoomBits';
import { TrackRow } from '@/components/TrackRow';
import { t } from '@/i18n';
import { useRoomActions } from '@/realtime/actions';
import { useIsModerator, useRoomId } from '@/realtime/hooks';
import { useRoomStore } from '@/realtime/roomStore';
import { storage } from '@/session/storage';
import { useTheme } from '@/theme/theme';
import { Chip } from '@/ui/Controls';
import { EmptyState } from '@/ui/EmptyState';
import { Icon } from '@/ui/Icon';
import { Pressable } from '@/ui/Pressable';
import { contentWidth, LargeTitle } from '@/ui/Screen';
import { Text } from '@/ui/Text';

const RECENT_KEY = 'quefy.recentSearches';

/** Quick chips send an intent key; the server turns it into a precise request that stays in the crowd's music. */
const DJ_CHIPS: { intent: DjIntent; label: () => string }[] = [
  { intent: 'similar', label: () => t('search.djChip1') },
  { intent: 'energy', label: () => t('search.djChip2') },
  { intent: 'surprise', label: () => t('search.djChip3') },
];

function useDebounced<T>(value: T, ms: number) {
  const [v, setV] = useState(value);
  useEffect(() => {
    const id = setTimeout(() => setV(value), ms);
    return () => clearTimeout(id);
  }, [value, ms]);
  return v;
}

function useRecentSearches() {
  const [recent, setRecent] = useState<string[]>([]);
  useEffect(() => {
    storage
      .get(RECENT_KEY)
      .then((raw) => {
        if (raw) setRecent(JSON.parse(raw));
      })
      .catch(() => undefined); // locked keychain or a corrupt value: start without recents
  }, []);
  const remember = (q: string) => {
    const next = [q, ...recent.filter((r) => r.toLowerCase() !== q.toLowerCase())].slice(0, 8);
    setRecent(next);
    storage.set(RECENT_KEY, JSON.stringify(next));
  };
  const clear = () => {
    setRecent([]);
    storage.remove(RECENT_KEY);
  };
  return { recent, remember, clear };
}

/** In-page search field for Android and the web (iOS uses the native search field in the tab bar). */
function SearchField({ value, onChange }: { value: string; onChange: (v: string) => void }) {
  const { colors } = useTheme();
  if (Platform.OS === 'ios') return null;
  return (
    <View style={{ marginHorizontal: 16, marginBottom: 8, height: 44, borderRadius: 22, backgroundColor: colors.fill3, flexDirection: 'row', alignItems: 'center', paddingHorizontal: 14, gap: 8 }}>
      <Icon name="magnifyingglass" size={17} color={colors.label2} />
      <TextInput
        value={value}
        onChangeText={onChange}
        placeholder={t('search.placeholder')}
        placeholderTextColor={colors.label2}
        autoFocus={Platform.OS === 'web'}
        autoCorrect={false}
        autoCapitalize="none"
        returnKeyType="search"
        accessibilityLabel={t('tabs.search')}
        style={[{ flex: 1, fontSize: 17, color: colors.label, height: 44 }, { outlineStyle: 'none' } as object]}
      />
      {value ? (
        <Pressable onPress={() => onChange('')} accessibilityLabel={t('search.clear')} hitSlop={8}>
          <Icon name="xmark.circle.fill" size={17} color={colors.label3} />
        </Pressable>
      ) : null}
    </View>
  );
}

export default function SearchScreen() {
  const roomId = useRoomId();
  const { colors } = useTheme();
  const actions = useRoomActions();
  const mod = useIsModerator();
  const guestsCanAdd = useRoomStore((s) => s.room?.settings.guestsCanAdd ?? true);
  const queuedRefs = useRoomStore((s) => {
    const refs = new Set<string>();
    s.queue?.items.forEach((i) => refs.add(i.track.ref));
    s.queue?.awaitingApproval.forEach((i) => refs.add(i.track.ref));
    if (s.playback?.current) refs.add(s.playback.current.track.ref);
    return Array.from(refs).sort().join('|');
  });
  const inQueue = useMemo(() => new Set(queuedRefs.split('|')), [queuedRefs]);
  const canAdd = guestsCanAdd || mod;

  const [query, setQuery] = useState('');
  // Same normalisation as the server (it collapses inner whitespace), so `results.data.query === q` can match.
  const q = useDebounced(query.trim().replace(/\s+/g, ' '), 250);
  const searchBar = useRef<SearchBarCommands>(null);
  const { recent, remember, clear } = useRecentSearches();

  const results = useQuery({
    queryKey: ['search', q],
    queryFn: ({ signal }) => api.search(q, signal),
    enabled: q.length >= 2,
    placeholderData: (prev) => prev,
    staleTime: 60_000,
  });

  const dj = useMutation({ mutationFn: (ask: { prompt?: string; intent?: DjIntent }) => api.djSuggest(roomId, ask) });
  const [djPrompt, setDjPrompt] = useState('');
  // One AI call at a time: the free model is slow and every call spends the room's AI budget.
  const askDj = (ask: { prompt?: string; intent?: DjIntent }) => {
    if (dj.isPending) return;
    Keyboard.dismiss();
    dj.mutate(ask);
  };
  const sendDjPrompt = () => {
    const prompt = djPrompt.trim();
    if (prompt) askDj({ prompt });
  };

  const setText = (text: string) => {
    setQuery(text);
    searchBar.current?.setText?.(text);
  };

  const add = async (track: CatalogTrackDto) => {
    if (q.length >= 2) remember(q);
    return actions.add(track);
  };

  const showResults = query.trim().length >= 2;
  const items = results.data?.query === q ? results.data.items : results.data?.items ?? [];
  const sep = <View style={{ height: StyleSheet.hairlineWidth, backgroundColor: colors.separator, marginLeft: 78 }} />;

  return (
    <>
      <Stack.Screen options={{ title: t('tabs.search') }} />
      {/* Elsewhere the search bar would switch the stack header on over LargeTitle; SearchField covers Android and web. */}
      {Platform.OS === 'ios' ? (
        <Stack.SearchBar
          ref={searchBar}
          placement="automatic"
          placeholder={t('search.placeholder')}
          autoCapitalize="none"
          onChangeText={(e) => setQuery(e.nativeEvent.text)}
          onCancelButtonPress={() => setQuery('')}
        />
      ) : null}
      <ScrollView
        contentInsetAdjustmentBehavior="automatic"
        keyboardDismissMode="on-drag"
        keyboardShouldPersistTaps="handled"
        contentContainerStyle={{ paddingBottom: tabBottomPadding }}>
        <View style={contentWidth}>
          <LargeTitle title={t('tabs.search')} />
          <SearchField value={query} onChange={setQuery} />

          {!canAdd ? (
            <View style={{ marginHorizontal: 16, marginTop: 8, marginBottom: 8, flexDirection: 'row', gap: 10, alignItems: 'center', padding: 14, borderRadius: 18, backgroundColor: colors.fill4 }}>
              <Icon name="info.circle" size={18} color={colors.label2} />
              <Text variant="subhead" tone="secondary" style={{ flex: 1 }}>
                {t('search.cantAdd')}
              </Text>
            </View>
          ) : null}

          {showResults ? (
            results.isLoading && !results.data ? (
              <View style={{ paddingTop: 60, alignItems: 'center' }}>
                <ActivityIndicator color={colors.label2} />
              </View>
            ) : results.isError ? (
              <EmptyState icon="wifi.slash" title={errorMessage(results.error)} action={{ title: t('common.retry'), onPress: () => results.refetch() }} />
            ) : items.length === 0 && q.length >= 2 && !results.isFetching ? (
              <EmptyState icon="magnifyingglass" title={t('search.noResults', { q })} message={t('search.noResultsBody')} />
            ) : (
              <View style={{ opacity: results.isFetching && results.data?.query !== q ? 0.6 : 1 }}>
                {items.map((track, i) => (
                  <View key={track.ref}>
                    {i > 0 ? sep : null}
                    <TrackRow track={track} inQueue={inQueue.has(track.ref)} canAdd={canAdd} onAdd={add} />
                  </View>
                ))}
              </View>
            )
          ) : (
            <View>
              {/* Ask the DJ */}
              <View style={{ marginHorizontal: 16, marginTop: 8, padding: 18, borderRadius: 26, backgroundColor: colors.grouped2, gap: 12, borderWidth: StyleSheet.hairlineWidth, borderColor: colors.separator }}>
                <View style={{ flexDirection: 'row', alignItems: 'center', gap: 10 }}>
                  <View style={{ width: 34, height: 34, borderRadius: 10, backgroundColor: colors.purple, alignItems: 'center', justifyContent: 'center' }}>
                    <Icon name="wand.and.sparkles" size={18} color="#FFFFFF" />
                  </View>
                  <View style={{ flex: 1 }}>
                    <Text variant="headline">{t('search.askDj')}</Text>
                    <Text variant="footnote" tone="secondary">
                      {t('search.askDjBody')}
                    </Text>
                  </View>
                </View>
                <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 8 }}>
                  {DJ_CHIPS.map(({ intent, label }) => (
                    <Chip
                      key={intent}
                      label={label()}
                      icon="sparkles"
                      color={colors.purple}
                      selected={dj.variables?.intent === intent && (dj.isPending || dj.isSuccess)}
                      disabled={dj.isPending}
                      onPress={() => askDj({ intent })}
                    />
                  ))}
                </View>
                <View style={{ flexDirection: 'row', alignItems: 'center', gap: 8, height: 44, borderRadius: 22, backgroundColor: colors.fill3, paddingLeft: 14, paddingRight: 4 }}>
                  <TextInput
                    value={djPrompt}
                    onChangeText={setDjPrompt}
                    placeholder={t('search.djPlaceholder')}
                    placeholderTextColor={colors.label3}
                    returnKeyType="send"
                    onSubmitEditing={sendDjPrompt}
                    style={[{ flex: 1, fontSize: 16, color: colors.label }, Platform.OS === 'web' && ({ outlineStyle: 'none' } as object)]}
                    accessibilityLabel={t('search.askDj')}
                  />
                  <Pressable
                    onPress={sendDjPrompt}
                    disabled={!djPrompt.trim() || dj.isPending}
                    accessibilityRole="button"
                    accessibilityLabel={t('search.djAsk')}
                    style={({ pressed }) => ({ width: 36, height: 36, borderRadius: 18, backgroundColor: djPrompt.trim() ? colors.purple : colors.fill, alignItems: 'center', justifyContent: 'center', opacity: pressed ? 0.7 : 1 })}>
                    <Icon name="arrow.up" size={16} color="#FFFFFF" weight="bold" />
                  </Pressable>
                </View>
              </View>

              {dj.isPending ? (
                <View style={{ paddingVertical: 28, alignItems: 'center', gap: 10 }} accessibilityLiveRegion="polite">
                  <ActivityIndicator color={colors.purple} />
                  <Text variant="footnote" tone="secondary">
                    {t('search.djThinking')}
                  </Text>
                </View>
              ) : dj.isError ? (
                <EmptyState
                  icon="exclamationmark.triangle.fill"
                  title={errorMessage(dj.error)}
                  action={{ title: t('common.retry'), icon: 'arrow.clockwise', onPress: () => dj.variables && dj.mutate(dj.variables) }}
                  style={{ marginTop: 12 }}
                />
              ) : dj.data && dj.data.items.length > 0 ? (
                <View style={{ marginTop: 18 }}>
                  <Text variant="footnote" tone="secondary" style={{ marginHorizontal: 16, marginBottom: 4, fontWeight: '600' }}>
                    {dj.data.source === 'llm' ? t('search.djLlm') : t('search.djRelated')}
                  </Text>
                  {dj.data.items.map((s, i) => (
                    <View key={s.track.ref}>
                      {i > 0 ? sep : null}
                      <TrackRow track={s.track} note={s.reason} inQueue={inQueue.has(s.track.ref)} canAdd={canAdd} onAdd={add} />
                    </View>
                  ))}
                </View>
              ) : dj.data ? (
                <EmptyState
                  icon="sparkles"
                  title={t('search.djEmptyTitle')}
                  message={t('search.djEmptyBody')}
                  action={{ title: t('common.retry'), icon: 'arrow.clockwise', onPress: () => dj.variables && dj.mutate(dj.variables) }}
                  style={{ marginTop: 12 }}
                />
              ) : null}

              {/* Recent searches */}
              {recent.length > 0 ? (
                <View style={{ marginTop: 28 }}>
                  <View style={{ flexDirection: 'row', alignItems: 'center', marginHorizontal: 16, marginBottom: 6 }}>
                    <Text variant="title3" style={{ flex: 1 }} accessibilityRole="header">
                      {t('search.recent')}
                    </Text>
                    <Pressable onPress={clear} accessibilityRole="button" hitSlop={8}>
                      <Text variant="subhead" tone="accent">
                        {t('search.clear')}
                      </Text>
                    </Pressable>
                  </View>
                  {recent.map((r, i) => (
                    <View key={r}>
                      {i > 0 ? <View style={{ height: StyleSheet.hairlineWidth, backgroundColor: colors.separator, marginLeft: 48 }} /> : null}
                      <Pressable
                        onPress={() => setText(r)}
                        accessibilityRole="button"
                        style={({ pressed }) => ({ flexDirection: 'row', alignItems: 'center', gap: 14, paddingHorizontal: 16, height: 48, backgroundColor: pressed ? colors.fill4 : 'transparent' })}>
                        <Icon name="clock" size={17} color={colors.label3} />
                        <Text variant="body" style={{ flex: 1 }} numberOfLines={1}>
                          {r}
                        </Text>
                      </Pressable>
                    </View>
                  ))}
                </View>
              ) : !dj.data && !dj.isPending ? (
                <EmptyState icon="music.note" title={t('search.startTitle')} message={t('search.startBody')} style={{ marginTop: 12 }} />
              ) : null}
            </View>
          )}
        </View>
      </ScrollView>
    </>
  );
}
