import { View, type StyleProp, type ViewStyle } from 'react-native';

import { useTheme } from '@/theme/theme';

import { Button } from './Button';
import { Icon } from './Icon';
import type { IconName } from './icons';
import { Text } from './Text';

/** What would be here, why it's empty, and what to do about it. */
export function EmptyState({
  icon,
  title,
  message,
  action,
  style,
}: {
  icon: IconName;
  title: string;
  message?: string;
  action?: { title: string; onPress: () => void; icon?: IconName };
  style?: StyleProp<ViewStyle>;
}) {
  const { colors } = useTheme();
  return (
    <View style={[{ alignItems: 'center', paddingHorizontal: 32, paddingVertical: 36, gap: 10 }, style]}>
      <Icon name={icon} size={44} color={colors.label3} weight="regular" />
      <Text variant="title3" style={{ textAlign: 'center', marginTop: 6 }}>
        {title}
      </Text>
      {message ? (
        <Text variant="subhead" tone="secondary" style={{ textAlign: 'center', maxWidth: 320 }}>
          {message}
        </Text>
      ) : null}
      {action ? (
        <Button title={action.title} icon={action.icon} variant="tinted" size="regular" onPress={action.onPress} style={{ alignSelf: 'center', marginTop: 10 }} />
      ) : null}
    </View>
  );
}
