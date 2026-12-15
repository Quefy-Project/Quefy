import { useRouter } from 'expo-router';
import { useRef, useState } from 'react';
import { View } from 'react-native';
import Animated, { FadeIn, FadeOut } from 'react-native-reanimated';

import { api } from '@/api/endpoints';
import { errorMessage } from '@/api/errors';
import { t } from '@/i18n';
import { haptics } from '@/lib/haptics';
import { DEFAULT_SETTINGS } from '@/lib/vibes';
import { useSession } from '@/session/session';
import { useTheme } from '@/theme/theme';
import { Button } from '@/ui/Button';
import { Field, Toggle } from '@/ui/Controls';
import { Row, Section } from '@/ui/List';
import { PresetGrid } from '@/ui/PresetGrid';
import { SheetScreen } from '@/ui/SheetHeader';
import { Text } from '@/ui/Text';
import { toast } from '@/ui/Toast';

export default function HostSheet() {
  const router = useRouter();
  const { colors } = useTheme();
  const { user, nameConfirmed, updateProfile } = useSession();

  const [myName, setMyName] = useState(nameConfirmed ? (user?.displayName ?? '') : '');
  const [name, setName] = useState('');
  const [vibe, setVibe] = useState<string | null>('party');
  const [prompt, setPrompt] = useState('');
  const [guestsCanAdd, setGuestsCanAdd] = useState(true);
  const [allowExplicit, setAllowExplicit] = useState(true);
  const [autoFill, setAutoFill] = useState(true);
  const [busy, setBusy] = useState(false);
  const starting = useRef(false);

  // Until the name is confirmed the generated "Guest 4821" must not leak into the party-name suggestion.
  const hostName = nameConfirmed ? (user?.displayName ?? '') : myName.trim();
  const defaultName = hostName ? t('host.defaultName', { name: hostName }) : t('host.defaultNameAnon');
  const canStart = !busy && (nameConfirmed || myName.trim().length > 0) && (vibe !== 'custom' || prompt.trim().length >= 3);

  const start = async () => {
    if (!canStart || !user || starting.current) return;
    starting.current = true;
    setBusy(true);
    try {
      if (!nameConfirmed) await updateProfile({ displayName: myName.trim(), avatarColor: user.avatarColor });
      const room = await api.createRoom({
        name: name.replace(/\p{Cc}+/gu, ' ').trim().slice(0, 48) || defaultName.slice(0, 48),
        vibePreset: vibe && vibe !== 'custom' ? vibe : null,
        vibePrompt: vibe === 'custom' ? prompt.trim() : null,
        settings: { ...DEFAULT_SETTINGS, guestsCanAdd, allowExplicit, autoFill },
      });
      haptics.success();
      if (router.canDismiss()) router.dismissAll();
      router.push(`/room/${room.id}/queue`);
    } catch (e) {
      haptics.error();
      toast.error(errorMessage(e));
      starting.current = false;
      setBusy(false);
    }
  };

  return (
    <SheetScreen
      header={{ title: t('host.title'), onClose: () => router.back(), large: true }}
      keyboardAvoiding
      footer={
        <Button
          title={t('host.start')}
          loadingTitle={t('host.starting')}
          icon="party.popper.fill"
          variant="prominent"
          size="large"
          loading={busy}
          disabled={!canStart}
          onPress={start}
          style={{ maxWidth: 480, alignSelf: 'center', width: '100%' }}
        />
      }>
      {!nameConfirmed ? (
        <Section header={t('profile.name')}>
          <View>
            <Field
              value={myName}
              onChangeText={setMyName}
              placeholder={t('profile.namePlaceholder')}
              maxLength={32}
              autoFocus
              textContentType="nickname"
              accessibilityLabel={t('profile.name')}
            />
          </View>
        </Section>
      ) : null}

      <Section header={t('host.name')}>
        <View>
          <Field value={name} onChangeText={setName} placeholder={defaultName} maxLength={48} returnKeyType="done" accessibilityLabel={t('host.name')} />
        </View>
      </Section>

      <View style={{ marginHorizontal: 16, marginBottom: 28 }}>
        <Text variant="headline" style={{ marginBottom: 8, marginLeft: 4 }} accessibilityRole="header">
          {t('host.vibe')}
        </Text>
        <PresetGrid value={vibe} onChange={setVibe} />
        {vibe === 'custom' ? (
          <Animated.View entering={FadeIn} exiting={FadeOut} style={{ marginTop: 10 }}>
            <Field
              value={prompt}
              onChangeText={setPrompt}
              placeholder={t('host.promptPlaceholder')}
              multiline
              maxLength={280}
              autoFocus
              accessibilityLabel={t('vibe.custom')}
            />
          </Animated.View>
        ) : null}
        <Text variant="footnote" tone="secondary" style={{ marginTop: 10, marginHorizontal: 4 }}>
          {t('host.vibeFooter')}
        </Text>
      </View>

      <Section header={t('host.rules')}>
        <Row
          title={t('host.guestsCanAdd')}
          icon="plus"
          iconColor={colors.green}
          separatorInset={60}
          trailing={<Toggle value={guestsCanAdd} onChange={setGuestsCanAdd} label={t('host.guestsCanAdd')} />}
        />
        <Row
          title={t('host.allowExplicit')}
          icon="exclamationmark.triangle.fill"
          iconColor={colors.orange}
          separatorInset={60}
          trailing={<Toggle value={allowExplicit} onChange={setAllowExplicit} label={t('host.allowExplicit')} />}
        />
        <Row
          title={t('host.autoFill')}
          icon="wand.and.sparkles"
          iconColor={colors.purple}
          trailing={<Toggle value={autoFill} onChange={setAutoFill} label={t('host.autoFill')} />}
        />
      </Section>
    </SheetScreen>
  );
}
