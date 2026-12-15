import { router } from 'expo-router';
import { useState } from 'react';

import { isApiError } from '@/api/client';
import { api } from '@/api/endpoints';
import { errorMessage } from '@/api/errors';
import type { RoomSettings } from '@/api/types';
import { t } from '@/i18n';
import { haptics } from '@/lib/haptics';
import { DEFAULT_SETTINGS } from '@/lib/vibes';
import { useIsModerator, useRoomId } from '@/realtime/hooks';
import { useRoomStore } from '@/realtime/roomStore';
import { useTheme } from '@/theme/theme';
import { Stepper, Toggle } from '@/ui/Controls';
import { Row, Section } from '@/ui/List';
import { SheetScreen } from '@/ui/SheetHeader';
import { Text } from '@/ui/Text';
import { toast } from '@/ui/Toast';

export default function RulesSheet() {
  const roomId = useRoomId();
  const { colors } = useTheme();
  const mod = useIsModerator();
  const room = useRoomStore((s) => s.room);
  const [form, setForm] = useState<RoomSettings>(room?.settings ?? DEFAULT_SETTINGS);
  const [revision, setRevision] = useState(room?.settingsRevision ?? 0);
  const [saving, setSaving] = useState(false);

  const set = <K extends keyof RoomSettings>(key: K, value: RoomSettings[K]) => setForm((f) => ({ ...f, [key]: value }));
  const changed = !!room && JSON.stringify(form) !== JSON.stringify(room.settings);
  const min = (n: number) => t('common.min', { count: n });

  const save = async () => {
    if (!changed || saving) return;
    setSaving(true);
    try {
      const next = await api.updateRoom(roomId, { settings: form, expectedRevision: revision });
      useRoomStore.getState().applyRoom(next);
      haptics.success();
      router.back();
    } catch (e) {
      haptics.error();
      if (isApiError(e, 'concurrency_conflict')) {
        // Someone else saved first: show their version, keep the sheet open.
        const snap = await api.snapshot(roomId).catch(() => null);
        if (snap) {
          useRoomStore.getState().applySnapshot(snap);
          setForm(snap.room.settings);
          setRevision(snap.room.settingsRevision);
        }
        toast.show({ message: t('rules.conflict'), icon: 'arrow.clockwise', tone: 'warning' });
      } else {
        toast.error(errorMessage(e));
      }
    } finally {
      setSaving(false);
    }
  };

  const disabled = !mod;

  return (
    <SheetScreen
      header={{
        title: t('rules.title'),
        onClose: () => router.back(),
        onConfirm: mod ? save : undefined,
        confirmDisabled: !changed || saving,
        confirmLabel: t('common.save'),
      }}>
      {!mod ? (
        <Text variant="subhead" tone="secondary" style={{ marginHorizontal: 20, marginBottom: 16 }}>
          {t('rules.readOnly')}
        </Text>
      ) : null}

      <Section header={t('rules.adding')}>
        <Row
          title={t('rules.guestsCanAdd')}
          icon="plus"
          iconColor={colors.green}
          separatorInset={60}
          trailing={<Toggle value={form.guestsCanAdd} onChange={(v) => set('guestsCanAdd', v)} disabled={disabled} label={t('rules.guestsCanAdd')} />}
        />
        <Row
          title={t('rules.maxPending')}
          icon="list.number"
          iconColor={colors.blue}
          separatorInset={60}
          subtitle={t('rules.maxPendingValue', { value: form.maxPendingPerGuest })}
          trailing={
            <Stepper
              value={form.maxPendingPerGuest}
              min={1}
              max={20}
              onChange={(v) => set('maxPendingPerGuest', v)}
              disabled={disabled}
              label={t('rules.maxPending')}
            />
          }
        />
        <Row
          title={t('rules.cooldown')}
          icon="clock"
          iconColor={colors.teal}
          separatorInset={60}
          subtitle={form.addCooldownSeconds ? t('common.sec', { count: form.addCooldownSeconds }) : t('common.off')}
          trailing={
            <Stepper
              value={form.addCooldownSeconds}
              min={0}
              max={600}
              step={10}
              onChange={(v) => set('addCooldownSeconds', v)}
              disabled={disabled}
              label={t('rules.cooldown')}
            />
          }
        />
        <Row
          title={t('rules.explicit')}
          icon="exclamationmark.triangle.fill"
          iconColor={colors.orange}
          separatorInset={60}
          trailing={<Toggle value={form.allowExplicit} onChange={(v) => set('allowExplicit', v)} disabled={disabled} label={t('rules.explicit')} />}
        />
        <Row
          title={t('rules.maxLength')}
          icon="timer"
          iconColor={colors.indigo}
          separatorInset={60}
          subtitle={min(form.maxTrackMinutes)}
          trailing={
            <Stepper
              value={form.maxTrackMinutes}
              min={3}
              max={30}
              onChange={(v) => set('maxTrackMinutes', v)}
              disabled={disabled}
              label={t('rules.maxLength')}
            />
          }
        />
        <Row
          title={t('rules.repeat')}
          icon="arrow.clockwise"
          iconColor={colors.purple}
          subtitle={form.recentRepeatMinutes ? min(form.recentRepeatMinutes) : t('common.off')}
          trailing={
            <Stepper
              value={form.recentRepeatMinutes}
              min={0}
              max={720}
              step={15}
              onChange={(v) => set('recentRepeatMinutes', v)}
              disabled={disabled}
              label={t('rules.repeat')}
            />
          }
        />
      </Section>

      <Section header={t('rules.playback')}>
        <Row
          title={t('rules.skipRatio')}
          icon="forward.fill"
          iconColor={colors.pink}
          separatorInset={60}
          subtitle={t('rules.skipRatioValue', { value: Math.round(form.skipRatio * 100) })}
          trailing={
            <Stepper
              value={Math.round(form.skipRatio * 100)}
              min={30}
              max={90}
              step={10}
              onChange={(v) => set('skipRatio', v / 100)}
              disabled={disabled}
              label={t('rules.skipRatio')}
            />
          }
        />
        <Row
          title={t('rules.autoFill')}
          icon="wand.and.sparkles"
          iconColor={colors.purple}
          trailing={<Toggle value={form.autoFill} onChange={(v) => set('autoFill', v)} disabled={disabled} label={t('rules.autoFill')} />}
        />
      </Section>

      <Section header={t('rules.party')}>
        <Row
          title={t('rules.maxMembers')}
          icon="person.2.fill"
          iconColor={colors.cyan}
          separatorInset={60}
          subtitle={String(form.maxMembers)}
          trailing={
            <Stepper
              value={form.maxMembers}
              min={2}
              max={500}
              step={form.maxMembers >= 50 ? 25 : 5}
              onChange={(v) => set('maxMembers', v)}
              disabled={disabled}
              label={t('rules.maxMembers')}
            />
          }
        />
        <Row
          title={t('rules.aiBudget')}
          icon="sparkles"
          iconColor={colors.indigo}
          subtitle={t('rules.aiBudgetValue', { value: form.aiBudget })}
          trailing={
            <Stepper
              value={form.aiBudget}
              min={0}
              max={5000}
              step={100}
              onChange={(v) => set('aiBudget', v)}
              disabled={disabled}
              label={t('rules.aiBudget')}
            />
          }
        />
      </Section>
    </SheetScreen>
  );
}
