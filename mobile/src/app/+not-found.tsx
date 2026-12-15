import { router } from 'expo-router';
import { View } from 'react-native';

import { t } from '@/i18n';
import { EmptyState } from '@/ui/EmptyState';

export default function NotFound() {
  return (
    <View style={{ flex: 1, justifyContent: 'center' }}>
      <EmptyState
        icon="magnifyingglass"
        title={t('join.notFoundTitle')}
        action={{ title: t('join.home'), onPress: () => router.replace('/') }}
      />
    </View>
  );
}
