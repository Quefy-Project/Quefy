import { MenuView, type MenuAction as NativeMenuAction } from '@expo/ui/community/menu';
import type { ReactNode } from 'react';
import type { StyleProp, ViewStyle } from 'react-native';

import { useTheme } from '@/theme/theme';

import type { IconName } from './icons';

export interface MenuAction {
  id: string;
  title: string;
  icon?: IconName;
  destructive?: boolean;
  hidden?: boolean;
  onPress: () => void;
}

export interface ActionMenuProps {
  actions: MenuAction[];
  title?: string;
  /** The trigger (an icon button, a row…). Tap opens the menu; `longPress` makes it a context menu. */
  children: ReactNode;
  longPress?: boolean;
  style?: StyleProp<ViewStyle>;
}

/** Native UIMenu (SwiftUI Menu / ContextMenu) that pops from its trigger. Web: ActionMenu.web.tsx. */
export function ActionMenu({ actions, title, children, longPress, style }: ActionMenuProps) {
  const { dark } = useTheme();
  const visible = actions.filter((a) => !a.hidden);
  const native: NativeMenuAction[] = visible.map((a) => ({
    id: a.id,
    title: a.title,
    image: a.icon,
    attributes: a.destructive ? { destructive: true } : undefined,
  }));
  return (
    <MenuView
      title={title}
      actions={native}
      colorScheme={dark ? 'dark' : 'light'}
      shouldOpenOnLongPress={longPress}
      onPressAction={({ nativeEvent }) => visible.find((a) => a.id === nativeEvent.event)?.onPress()}
      style={style}>
      {children}
    </MenuView>
  );
}
