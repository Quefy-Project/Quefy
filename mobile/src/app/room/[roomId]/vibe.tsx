import { useQuery } from '@tanstack/react-query';
import { router } from 'expo-router';
import { useState } from 'react';
import { View } from 'react-native';
import Animated, { FadeIn } from 'react-native-reanimated';

import { api } from '@/api/endpoints';
import { errorMessage } from '@/api/errors';
import type { ValueRange, VibePolicy, VibeProfile } from '@/api/types';
import { t } from '@/i18n';
import { withAlpha } from '@/lib/color';
import { haptics } from '@/lib/haptics';
import { isPresetKey, presetLook } from '@/lib/vibes';
import { useIsModerator, useRoomId } from '@/realtime/hooks';
import { useRoomStore } from '@/realtime/roomStore';
import { useTheme } from '@/theme/theme';
import { Button } from '@/ui/Button';
import { Field, Segmented } from '@/ui/Controls';
import { Icon } from '@/ui/Icon';
import { PresetGrid } from '@/ui/PresetGrid';
import { SheetScreen } from '@/ui/SheetHeader';
import { Text } from '@/ui/Text';
import { toast } from '@/ui/Toast';

const POLICIES: VibePolicy[] = ['off', 'warn', 'approve'];

function RangeChip({ label, range, unit = '%', scale = 100 }: { label: string; range: ValueRange | null; unit?: string; scale?: number }) {
  const { colors } = useTheme();
  if (!range) return null;
  const fmt = (v: number) => Math.round(v * scale);
  return (
    <View style={{ paddingHorizontal: 10, height: 28, borderRadius: 14, backgroundColor: colors.fill3, flexDirection: 'row', alignItems: 'center', gap: 5 }}>
      <Text variant="caption1" tone="secondary" style={{ fontWeight: '600' }}>
        {label}
      </Text>
      <Text variant="caption1" style={{ fontWeight: '700', fontVariant: ['tabular-nums'] }}>
        {fmt(range.min)}–{fmt(range.max)}
        {unit}
      </Text>
    </View>
  );
}

function ProfileCard({ name, profile, compiledBy, presetKey }: { name: string; profile: VibeProfile; compiledBy: string; presetKey: string | null }) {
  const { colors } = useTheme();
  const look = presetLook(presetKey, colors);
  return (
    <View style={{ marginHorizontal: 16, marginBottom: 24, padding: 18, borderRadius: 26, backgroundColor: withAlpha(look.color, 0.12), gap: 10 }}>
      <View style={{ flexDirection: 'row', alignItems: 'center', gap: 12 }}>
        <View style={{ width: 44, height: 44, borderRadius: 13, backgroundColor: look.color, alignItems: 'center', justifyContent: 'center' }}>
          <Icon name={look.icon} size={22} color="#FFFFFF" />
        </View>
        <View style={{ flex: 1 }}>
          <Text variant="footnote" tone="secondary" style={{ fontWeight: '600' }}>
            {t('vibe.current')}
          </Text>
          <Text variant="title3" style={{ fontWeight: '700' }} numberOfLines={1}>
            {name}
          </Text>
        </View>
        <View style={{ flexDirection: 'row', alignItems: 'center', gap: 4, paddingHorizontal: 8, height: 24, borderRadius: 12, backgroundColor: colors.fill3 }}>
          <Icon name={compiledBy === 'llm' ? 'sparkles' : compiledBy === 'preset' ? 'checkmark' : 'text.bubble'} size={11} color={colors.label2} />
          <Text variant="caption2" tone="secondary" style={{ fontWeight: '600' }}>
            {t(`vibe.compiledBy.${compiledBy}`)}
          </Text>
        </View>
      </View>
      {profile.summary ? (
        <Text variant="subhead" tone="secondary">
          {profile.summary}
        </Text>
      ) : null}
      <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 6 }}>
        <RangeChip label={t('vibe.energy')} range={profile.energy} />
        <RangeChip label={t('vibe.mood')} range={profile.valence} />
        <RangeChip label={t('vibe.dance')} range={profile.danceability} />
        <RangeChip label={t('vibe.tempo')} range={profile.tempo} unit=" BPM" scale={1} />
        {profile.yearFrom || profile.yearTo ? (
          <RangeChip label={t('vibe.years')} range={{ min: profile.yearFrom ?? 1950, max: profile.yearTo ?? new Date().getFullYear() }} unit="" scale={1} />
        ) : null}
      </View>
    </View>
  );
}

export default function VibeSheet() {
  const roomId = useRoomId();
  const mod = useIsModerator();
  const state = useRoomStore((s) => s.vibe);
  const meta = useQuery({ queryKey: ['meta'], queryFn: api.meta, staleTime: 5 * 60_000 });

  const current = state?.vibe ?? null;
  const [choice, setChoice] = useState<string | null>(current ? (current.presetKey ?? 'custom') : null);
  const [prompt, setPrompt] = useState(current?.prompt ?? '');
  const [policy, setPolicy] = useState<VibePolicy>(state?.policy ?? 'warn');
  const [saving, setSaving] = useState(false);

  const currentName = current ? (isPresetKey(current.presetKey) ? t(`preset.${current.presetKey}`) : current.profile.name) : null;
  const changed =
    policy !== (state?.policy ?? 'warn') ||
    (choice === 'custom' ? prompt.trim() !== (current?.prompt ?? '') : choice !== (current?.presetKey ?? null) || (choice === null && !!current));
  const valid = choice !== 'custom' || prompt.trim().length >= 3;

  const save = async () => {
    if (!valid || saving) return;
    setSaving(true);
    try {
      const next = await api.setVibe(roomId, {
        presetKey: choice && choice !== 'custom' ? choice : null,
        prompt: choice === 'custom' ? prompt.trim() : null,
        policy,
      });
      useRoomStore.getState().applyVibe(next);
      haptics.success();
      router.back();
    } catch (e) {
      haptics.error();
      toast.error(errorMessage(e));
    } finally {
      setSaving(false);
    }
  };

  return (
    <SheetScreen
      header={{ title: t('vibe.title'), onClose: () => router.back(), large: true }}
      keyboardAvoiding
      footer={
        mod ? (
          <Button
            title={t('common.save')}
            icon="checkmark"
            variant="prominent"
            size="large"
            loading={saving}
            disabled={!changed || !valid}
            onPress={save}
            style={{ maxWidth: 480, alignSelf: 'center', width: '100%' }}
          />
        ) : undefined
      }>
      {current && currentName ? (
        <ProfileCard name={currentName} profile={current.profile} compiledBy={current.compiledBy} presetKey={current.presetKey} />
      ) : null}

      {!mod ? (
        <Text variant="subhead" tone="secondary" style={{ marginHorizontal: 20 }}>
          {t('vibe.readOnly')}
        </Text>
      ) : (
        <>
          <View style={{ marginHorizontal: 16, marginBottom: 28 }}>
            <Text variant="headline" style={{ marginBottom: 8, marginLeft: 4 }} accessibilityRole="header">
              {t('vibe.presets')}
            </Text>
            <PresetGrid value={choice} onChange={setChoice} />
            {choice === 'custom' ? (
              <Animated.View entering={FadeIn} style={{ marginTop: 12, gap: 8 }}>
                <View style={{ flexDirection: 'row', alignItems: 'center', gap: 8, marginLeft: 4 }}>
                  <Text variant="headline">{t('vibe.custom')}</Text>
                  {meta.data?.aiEnabled ? (
                    <View
                      style={{
                        flexDirection: 'row',
                        alignItems: 'center',
                        gap: 3,
                        paddingHorizontal: 7,
                        height: 20,
                        borderRadius: 10,
                        backgroundColor: '#AF52DE',
                      }}>
                      <Icon name="sparkles" size={10} color="#FFFFFF" />
                      <Text variant="caption2" tone="white" style={{ fontWeight: '700' }}>
                        {t('vibe.aiBadge')}
                      </Text>
                    </View>
                  ) : null}
                </View>
                <Field
                  value={prompt}
                  onChangeText={setPrompt}
                  placeholder={t('host.promptPlaceholder')}
                  multiline
                  maxLength={280}
                  accessibilityLabel={t('vibe.custom')}
                />
                <Text variant="footnote" tone="secondary" style={{ marginHorizontal: 4 }}>
                  {t('vibe.customFooter')}
                </Text>
              </Animated.View>
            ) : null}
          </View>

          <View style={{ marginHorizontal: 16, gap: 10 }}>
            <Text variant="headline" style={{ marginLeft: 4 }} accessibilityRole="header">
              {t('vibe.policy')}
            </Text>
            <Segmented values={POLICIES.map((p) => t(`vibe.policy.${p}`))} selectedIndex={POLICIES.indexOf(policy)} onChange={(i) => setPolicy(POLICIES[i])} />
            <Text variant="footnote" tone="secondary" style={{ marginHorizontal: 4 }}>
              {t(`vibe.policy.${policy}.d`)}
            </Text>
          </View>
        </>
      )}
    </SheetScreen>
  );
}
