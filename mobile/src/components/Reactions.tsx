import { useEffect, useRef, useState } from 'react';
import { View } from 'react-native';
import Animated, { Easing, useAnimatedStyle, useSharedValue, withTiming } from 'react-native-reanimated';

import { t } from '@/i18n';
import { useRoomActions } from '@/realtime/actions';
import { REACTION_KINDS, reactions, type ReactionDto, type ReactionKind } from '@/realtime/reactions';
import { Icon } from '@/ui/Icon';
import type { IconName } from '@/ui/icons';
import { Pressable } from '@/ui/Pressable';

const LOOK: Record<ReactionKind, { icon: IconName; color: string }> = {
  heart: { icon: 'heart.fill', color: '#FF4D6D' },
  fire: { icon: 'flame.fill', color: '#FF9F0A' },
  clap: { icon: 'hands.clap.fill', color: '#FFD60A' },
  party: { icon: 'party.popper.fill', color: '#BF5AF2' },
  wow: { icon: 'bolt.fill', color: '#64D2FF' },
};

/** One reaction drifting up and fading out. */
function Floater({ kind, left, onDone }: { kind: ReactionKind; left: number; onDone: () => void }) {
  const p = useSharedValue(0);
  useEffect(() => {
    p.value = withTiming(1, { duration: 1800, easing: Easing.out(Easing.quad) }, (finished) => {
      if (finished) onDone();
    });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const style = useAnimatedStyle(() => ({
    opacity: p.value < 0.7 ? 1 : 1 - (p.value - 0.7) / 0.3,
    transform: [{ translateY: -p.value * 220 }, { scale: 0.8 + Math.min(p.value * 3, 1) * 0.5 }],
  }));
  return (
    <Animated.View pointerEvents="none" style={[{ position: 'absolute', bottom: 0, left: `${left}%` }, style]}>
      <Icon name={LOOK[kind].icon} size={32} color={LOOK[kind].color} />
    </Animated.View>
  );
}

/** Reactions from everyone in the room float up over whatever this is placed on (pointer-events none). */
export function ReactionField() {
  const [items, setItems] = useState<{ id: number; kind: ReactionKind; left: number }[]>([]);
  const next = useRef(0);
  useEffect(
    () =>
      reactions.subscribe((r: ReactionDto) => {
        if (!LOOK[r.kind]) return;
        const id = next.current++;
        // Cap what's on screen: a burst of reactions must not pile up animations.
        setItems((cur) => [...cur.slice(-14), { id, kind: r.kind, left: 6 + Math.random() * 80 }]);
      }),
    [],
  );
  return (
    <View pointerEvents="none" style={{ position: 'absolute', left: 0, right: 0, bottom: 0, height: 260 }}>
      {items.map((i) => (
        <Floater key={i.id} kind={i.kind} left={i.left} onDone={() => setItems((cur) => cur.filter((x) => x.id !== i.id))} />
      ))}
    </View>
  );
}

/** A row of reaction buttons. */
export function ReactionBar() {
  const actions = useRoomActions();
  return (
    <View accessibilityRole="toolbar" style={{ flexDirection: 'row', justifyContent: 'space-between', gap: 8 }}>
      {REACTION_KINDS.map((kind) => (
        <Pressable
          key={kind}
          onPress={() => void actions.react(kind)}
          accessibilityRole="button"
          accessibilityLabel={t(`reaction.${kind}`)}
          style={({ pressed }) => ({
            flex: 1,
            maxWidth: 72,
            height: 52,
            borderRadius: 26,
            alignItems: 'center',
            justifyContent: 'center',
            backgroundColor: pressed ? 'rgba(255,255,255,0.26)' : 'rgba(255,255,255,0.12)',
            transform: [{ scale: pressed ? 0.94 : 1 }],
          })}>
          <Icon name={LOOK[kind].icon} size={24} color={LOOK[kind].color} />
        </Pressable>
      ))}
    </View>
  );
}
