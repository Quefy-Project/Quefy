import { View } from 'react-native';

import { haptics } from '@/lib/haptics';
import { AVATAR_COLORS } from '@/theme/palette';

import { Icon } from './Icon';
import { Pressable } from './Pressable';

/** The ten avatar colours (system hues) as a radio group. */
export function ColorSwatches({ value, onChange }: { value: string; onChange: (c: string) => void }) {
  return (
    <View style={{ flexDirection: 'row', flexWrap: 'wrap', gap: 14, justifyContent: 'center' }}>
      {AVATAR_COLORS.map((c) => {
        const selected = c.toLowerCase() === value.toLowerCase();
        return (
          <Pressable
            key={c}
            onPress={() => {
              haptics.selection();
              onChange(c);
            }}
            accessibilityRole="radio"
            accessibilityState={{ selected }}
            accessibilityLabel={c}
            style={({ pressed }) => ({
              width: 44,
              height: 44,
              borderRadius: 22,
              alignItems: 'center',
              justifyContent: 'center',
              borderWidth: 3,
              borderColor: selected ? c : 'transparent',
              opacity: pressed ? 0.7 : 1,
            })}>
            <View style={{ width: 32, height: 32, borderRadius: 16, backgroundColor: c, alignItems: 'center', justifyContent: 'center' }}>
              {selected ? <Icon name="checkmark" size={15} color="#FFFFFF" weight="bold" /> : null}
            </View>
          </Pressable>
        );
      })}
    </View>
  );
}
