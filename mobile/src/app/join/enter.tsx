import { useRouter } from 'expo-router';
import { useState } from 'react';
import { View } from 'react-native';

import { t } from '@/i18n';
import { CODE_LENGTH } from '@/lib/format';
import { haptics } from '@/lib/haptics';
import { Button } from '@/ui/Button';
import { CodeInput } from '@/ui/CodeInput';
import { SheetScreen } from '@/ui/SheetHeader';
import { Text } from '@/ui/Text';

export default function EnterCodeSheet() {
  const router = useRouter();
  const [code, setCode] = useState('');

  const go = (c = code) => {
    if (c.length !== CODE_LENGTH) return;
    haptics.success();
    router.replace(`/join/${c}`);
  };

  return (
    <SheetScreen header={{ onClose: () => router.back(), title: t('code.title'), large: true }} keyboardAvoiding>
      <Text variant="body" tone="secondary" style={{ marginHorizontal: 20, marginBottom: 28 }}>
        {t('code.subtitle')}
      </Text>
      <CodeInput value={code} onChange={setCode} onComplete={go} />
      <View style={{ paddingHorizontal: 24, marginTop: 32 }}>
        <Button
          title={t('code.continue')}
          variant="prominent"
          size="large"
          disabled={code.length !== CODE_LENGTH}
          onPress={() => go()}
          style={{ maxWidth: 480, alignSelf: 'center', width: '100%' }}
        />
      </View>
    </SheetScreen>
  );
}
