import { useRef, useState } from 'react';
import { Platform, TextInput, View, type TextInputInstance } from 'react-native';

import { t } from '@/i18n';
import { CODE_LENGTH, normalizeCode, parseInviteCode } from '@/lib/format';
import { useTheme } from '@/theme/theme';

import { Pressable } from './Pressable';
import { Text } from './Text';

/** Six character boxes over one hidden field (paste, autofill and VoiceOver keep working). */
export function CodeInput({ value, onChange, onComplete, autoFocus = true }: { value: string; onChange: (v: string) => void; onComplete?: (v: string) => void; autoFocus?: boolean }) {
  const { colors } = useTheme();
  const ref = useRef<TextInputInstance>(null);
  const [focused, setFocused] = useState(false);
  const chars = Array.from({ length: CODE_LENGTH }, (_, i) => value[i] ?? '');

  return (
    <Pressable onPress={() => ref.current?.focus()} accessible={false} style={{ alignSelf: 'center' }}>
      <View style={{ flexDirection: 'row', gap: 8 }}>
        {chars.map((c, i) => {
          const active = focused && (i === value.length || (i === CODE_LENGTH - 1 && value.length === CODE_LENGTH));
          return (
            <View
              key={i}
              style={{
                width: 48,
                height: 62,
                borderRadius: 16,
                backgroundColor: colors.grouped2,
                borderWidth: 2,
                borderColor: active ? colors.accent : c ? colors.fill : 'transparent',
                alignItems: 'center',
                justifyContent: 'center',
                marginRight: i === 2 ? 8 : 0,
              }}>
              <Text variant="title1" style={{ fontWeight: '700' }} allowFontScaling={false}>
                {c}
              </Text>
            </View>
          );
        })}
      </View>
      <TextInput
        ref={ref}
        value={value}
        onChangeText={(raw) => {
          // A pasted invite link or sentence is reduced to its code before anything is truncated.
          const code = parseInviteCode(raw) ?? normalizeCode(raw);
          onChange(code);
          if (code.length === CODE_LENGTH) onComplete?.(code);
        }}
        onFocus={() => setFocused(true)}
        onBlur={() => setFocused(false)}
        autoFocus={autoFocus}
        autoCapitalize="characters"
        autoCorrect={false}
        autoComplete="one-time-code"
        textContentType="oneTimeCode"
        keyboardType={Platform.OS === 'ios' ? 'ascii-capable' : 'default'}
        maxLength={200}
        caretHidden
        accessibilityLabel={t('party.code')}
        style={{ position: 'absolute', top: 0, left: 0, right: 0, bottom: 0, opacity: 0.011, color: 'transparent', fontSize: 1 }}
      />
    </Pressable>
  );
}
