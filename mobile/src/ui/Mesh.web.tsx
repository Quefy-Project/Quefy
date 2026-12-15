import { View, type ViewStyle } from 'react-native';

import type { MeshProps } from './Mesh';

export type { MeshProps } from './Mesh';

const AT = ['0% 0%', '50% 0%', '100% 0%', '0% 45%', '58% 52%', '100% 40%', '0% 100%', '45% 100%', '100% 100%'];

/** Web: overlapping radial gradients approximate the 3 × 3 mesh. */
export function Mesh({ colors, style }: MeshProps) {
  const layers = colors
    .map((c, i) => `radial-gradient(at ${AT[i]}, ${c} 0px, transparent ${i === 4 ? 55 : 62}%)`)
    .join(', ');
  const css = {
    position: 'absolute',
    top: 0,
    left: 0,
    right: 0,
    bottom: 0,
    backgroundColor: colors[4],
    backgroundImage: layers,
    pointerEvents: 'none',
  } as unknown as ViewStyle;
  return <View style={[css, style]} />;
}
