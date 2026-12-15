import { useRouter } from 'expo-router';
import { useState } from 'react';
import { View } from 'react-native';

import { errorMessage } from '@/api/errors';
import { t } from '@/i18n';
import { haptics } from '@/lib/haptics';
import { useSession } from '@/session/session';
import { AVATAR_COLORS } from '@/theme/palette';
import { Avatar } from '@/ui/Avatar';
import { ColorSwatches } from '@/ui/ColorSwatches';
import { Field } from '@/ui/Controls';
import { SheetScreen } from '@/ui/SheetHeader';
import { Text } from '@/ui/Text';
import { toast } from '@/ui/Toast';

export default function ProfileSheet() {
  const router = useRouter();
  const { user, updateProfile } = useSession();
  const [name, setName] = useState(user?.displayName ?? '');
  const [color, setColor] = useState(user?.avatarColor ?? AVATAR_COLORS[7]);
  const [saving, setSaving] = useState(false);
  const valid = name.trim().length >= 1 && name.trim().length <= 32;

  const save = async () => {
    if (!valid || saving) return;
    setSaving(true);
    try {
      await updateProfile({ displayName: name, avatarColor: color });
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
    <SheetScreen header={{ title: t('profile.title'), onClose: () => router.back(), onConfirm: save, confirmDisabled: !valid || saving }} keyboardAvoiding>
      <View style={{ alignItems: 'center', marginTop: 12, marginBottom: 24 }}>
        <Avatar name={name || '?'} color={color} size={96} />
      </View>
      <View style={{ paddingHorizontal: 16, gap: 8 }}>
        <Text variant="headline" style={{ marginLeft: 4 }}>
          {t('profile.name')}
        </Text>
        <Field
          value={name}
          onChangeText={setName}
          placeholder={t('profile.namePlaceholder')}
          maxLength={32}
          autoFocus={!user?.displayName}
          autoCorrect={false}
          textContentType="nickname"
          returnKeyType="done"
          onSubmitEditing={save}
          accessibilityLabel={t('profile.name')}
        />
        <Text variant="headline" style={{ marginLeft: 4, marginTop: 20, marginBottom: 6 }}>
          {t('profile.color')}
        </Text>
        <ColorSwatches value={color} onChange={setColor} />
        <Text variant="footnote" tone="secondary" style={{ marginTop: 18, textAlign: 'center' }}>
          {t('profile.footer')}
        </Text>
      </View>
    </SheetScreen>
  );
}
