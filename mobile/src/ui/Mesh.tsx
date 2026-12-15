import { requireOptionalNativeModule } from 'expo';
import { useId } from 'react';
import type { ComponentType } from 'react';
import type { StyleProp, ViewStyle } from 'react-native';
import Svg, { Defs, RadialGradient, Rect, Stop } from 'react-native-svg';

export interface MeshProps {
  /** 9 colours, row by row, for a 3 × 3 mesh. */
  colors: string[];
  style?: StyleProp<ViewStyle>;
}

// Slightly bent inner points read as organic rather than a grid.
const POINTS = [
  [0, 0],
  [0.5, 0],
  [1, 0],
  [0, 0.45],
  [0.58, 0.52],
  [1, 0.4],
  [0, 1],
  [0.45, 1],
  [1, 1],
];

const FILL = { position: 'absolute', top: 0, left: 0, right: 0, bottom: 0 } as const;

type NativeMeshView = ComponentType<Record<string, unknown>>;

/**
 * SwiftUI's MeshGradient ships with development builds, not with App Store Expo Go. Requiring
 * `expo-mesh-gradient` registers its view lazily and logs a warning (plus an "Unimplemented component"
 * box) when the native side is missing, so only load it once the native module and its view config exist.
 */
function loadNativeMesh(): NativeMeshView | null {
  try {
    const expo = (globalThis as { expo?: { getViewConfig?: (name: string) => unknown } }).expo;
    if (requireOptionalNativeModule('ExpoMeshGradient') && expo?.getViewConfig?.('ExpoMeshGradient')) {
      // eslint-disable-next-line @typescript-eslint/no-require-imports
      return (require('expo-mesh-gradient') as { MeshGradientView: NativeMeshView }).MeshGradientView;
    }
  } catch {
    /* fall through to the SVG field */
  }
  return null;
}

const NativeMesh = loadNativeMesh();

/** Expo Go fallback: soft radial gradients on the same 3 × 3 anchors, over the centre colour. */
function SvgMesh({ colors, style }: MeshProps) {
  const uid = useId().replace(/[^a-zA-Z0-9]/g, '');
  // Corners and edges first, the centre point last so it stays on top.
  const order = [0, 2, 6, 8, 1, 3, 5, 7, 4];
  return (
    <Svg style={[FILL, style]} width="100%" height="100%" preserveAspectRatio="none" pointerEvents="none">
      <Defs>
        {order.map((i) => {
          const [cx, cy] = POINTS[i];
          const r = i === 4 ? 0.62 : i % 2 === 0 ? 0.78 : 0.7;
          return (
            <RadialGradient key={i} id={`${uid}m${i}`} cx={cx} cy={cy} r={r} fx={cx} fy={cy} gradientUnits="objectBoundingBox">
              <Stop offset="0" stopColor={colors[i]} stopOpacity={1} />
              <Stop offset="0.45" stopColor={colors[i]} stopOpacity={0.62} />
              <Stop offset="1" stopColor={colors[i]} stopOpacity={0} />
            </RadialGradient>
          );
        })}
      </Defs>
      <Rect x="0" y="0" width="100%" height="100%" fill={colors[4]} />
      {order.map((i) => (
        <Rect key={i} x="0" y="0" width="100%" height="100%" fill={`url(#${uid}m${i})`} />
      ))}
    </Svg>
  );
}

/** Content-layer colour field (brand / artwork colour): SwiftUI MeshGradient where available, SVG otherwise. */
export function Mesh({ colors, style }: MeshProps) {
  if (NativeMesh) {
    return <NativeMesh columns={3} rows={3} points={POINTS} colors={colors} smoothsColors ignoresSafeArea style={[FILL, style]} pointerEvents="none" />;
  }
  return <SvgMesh colors={colors} style={style} />;
}
