import { useRef, useState } from 'react';
import { Modal, StyleSheet, useWindowDimensions, type ViewInstance } from 'react-native';

import { useTheme } from '@/theme/theme';

import type { ActionMenuProps } from './ActionMenu';
import { Glass } from './Glass';
import { Icon } from './Icon';
import { Pressable } from './Pressable';
import { Text } from './Text';

export type { ActionMenuProps, MenuAction } from './ActionMenu';

const MENU_WIDTH = 250;

/** Web: a glass menu that pops open next to its trigger. */
export function ActionMenu({ actions, title, children, longPress, style }: ActionMenuProps) {
  const { colors } = useTheme();
  const { width, height } = useWindowDimensions();
  const anchor = useRef<ViewInstance>(null);
  const [pos, setPos] = useState<{ x: number; y: number } | null>(null);
  const visible = actions.filter((a) => !a.hidden);

  const open = () =>
    anchor.current?.measureInWindow((x, y, w, h) => {
      const left = Math.min(Math.max(12, x + w - MENU_WIDTH), width - MENU_WIDTH - 12);
      const top = y + h + 6 + visible.length * 48 > height ? Math.max(12, y - visible.length * 48 - 12) : y + h + 6;
      setPos({ x: left, y: top });
    });

  return (
    <>
      <Pressable
        ref={anchor}
        onPress={longPress ? undefined : open}
        onLongPress={longPress ? open : undefined}
        style={style}
        accessibilityRole="button"
        accessibilityLabel={title}>
        {children}
      </Pressable>
      <Modal transparent visible={!!pos} animationType="fade" onRequestClose={() => setPos(null)}>
        <Pressable style={StyleSheet.absoluteFill} onPress={() => setPos(null)} accessibilityLabel="Close menu" />
        {pos ? (
          <Glass style={{ position: 'absolute', left: pos.x, top: pos.y, width: MENU_WIDTH, borderRadius: 22, paddingVertical: 6 }}>
            {title ? (
              <Text variant="footnote" tone="secondary" style={{ paddingHorizontal: 16, paddingVertical: 6 }}>
                {title}
              </Text>
            ) : null}
            {visible.map((a) => (
              <Pressable
                key={a.id}
                accessibilityRole="menuitem"
                onPress={() => {
                  setPos(null);
                  a.onPress();
                }}
                style={({ pressed, hovered }: { pressed: boolean; hovered?: boolean }) => ({
                  flexDirection: 'row',
                  alignItems: 'center',
                  justifyContent: 'space-between',
                  minHeight: 44,
                  marginHorizontal: 6,
                  paddingHorizontal: 12,
                  borderRadius: 14,
                  backgroundColor: pressed || hovered ? colors.fill3 : 'transparent',
                })}>
                <Text variant="body" tone="inherit" style={{ color: a.destructive ? colors.red : colors.label }}>
                  {a.title}
                </Text>
                {a.icon ? <Icon name={a.icon} size={17} color={a.destructive ? colors.red : colors.label} /> : null}
              </Pressable>
            ))}
          </Glass>
        ) : null}
      </Modal>
    </>
  );
}
