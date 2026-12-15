import { CameraView, useCameraPermissions, type BarcodeScanningResult } from 'expo-camera';
import { Redirect, useRouter } from 'expo-router';
import { useRef, useState } from 'react';
import { Linking, Platform, View, useWindowDimensions } from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import Svg, { Path } from 'react-native-svg';

import { t } from '@/i18n';
import { parseInviteCode } from '@/lib/format';
import { haptics } from '@/lib/haptics';
import { Button, IconButton } from '@/ui/Button';
import { Glass } from '@/ui/Glass';
import { Icon } from '@/ui/Icon';
import { Text } from '@/ui/Text';
import { toast } from '@/ui/Toast';
import { SystemBars } from '@/ui/SystemBars';

const HOLE = 264;
const R = 38;

/** Dim layer with a rounded cut-out, and rounded corner brackets around it. */
function ScanOverlay({ width, height, top }: { width: number; height: number; top: number }) {
  const x = (width - HOLE) / 2;
  const y = top;
  const hole = `M${x + R},${y} H${x + HOLE - R} A${R},${R} 0 0 1 ${x + HOLE},${y + R} V${y + HOLE - R} A${R},${R} 0 0 1 ${x + HOLE - R},${y + HOLE} H${x + R} A${R},${R} 0 0 1 ${x},${y + HOLE - R} V${y + R} A${R},${R} 0 0 1 ${x + R},${y} Z`;
  const L = 46;
  const corners = [
    `M${x},${y + L} V${y + R} A${R},${R} 0 0 1 ${x + R},${y} H${x + L}`,
    `M${x + HOLE - L},${y} H${x + HOLE - R} A${R},${R} 0 0 1 ${x + HOLE},${y + R} V${y + L}`,
    `M${x + HOLE},${y + HOLE - L} V${y + HOLE - R} A${R},${R} 0 0 1 ${x + HOLE - R},${y + HOLE} H${x + HOLE - L}`,
    `M${x + L},${y + HOLE} H${x + R} A${R},${R} 0 0 1 ${x},${y + HOLE - R} V${y + HOLE - L}`,
  ];
  return (
    <Svg width={width} height={height} style={{ position: 'absolute', top: 0, left: 0 }} pointerEvents="none">
      <Path d={`M0,0 H${width} V${height} H0 Z ${hole}`} fill="rgba(0,0,0,0.55)" fillRule="evenodd" />
      {corners.map((d, i) => (
        <Path key={i} d={d} stroke="#FFFFFF" strokeWidth={5} strokeLinecap="round" fill="none" />
      ))}
    </Svg>
  );
}

export default function ScanScreen() {
  const router = useRouter();
  const insets = useSafeAreaInsets();
  const { width, height } = useWindowDimensions();
  const [permission, requestPermission] = useCameraPermissions();
  const [torch, setTorch] = useState(false);
  const handled = useRef(false);
  const lastInvalid = useRef(0);

  if (Platform.OS === 'web') return <Redirect href="/join/enter" />;

  const holeTop = Math.max(insets.top + 140, height * 0.5 - HOLE / 2 - 40);

  const onScanned = ({ data }: BarcodeScanningResult) => {
    if (handled.current) return;
    const code = parseInviteCode(data);
    if (!code) {
      if (Date.now() - lastInvalid.current > 3000) {
        lastInvalid.current = Date.now();
        haptics.warning();
        toast.show({ message: t('scan.invalid'), icon: 'qrcode', tone: 'warning' });
      }
      return;
    }
    handled.current = true;
    haptics.success();
    router.replace(`/join/${code}`);
  };

  const closeButton = (
    <IconButton icon="xmark" label={t('common.close')} onPress={() => router.back()} scheme="dark" color="#FFFFFF" />
  );

  // Ask at the moment it's needed, with the purpose stated first.
  if (!permission?.granted) {
    const denied = permission && !permission.canAskAgain;
    return (
      <View style={{ flex: 1, backgroundColor: '#000', paddingTop: insets.top + 8, paddingHorizontal: 24 }}>
        <SystemBars style="light" background="#000000" />
        <View style={{ height: 52, justifyContent: 'center' }}>{closeButton}</View>
        <View style={{ flex: 1, justifyContent: 'center', gap: 14 }}>
          <View style={{ width: 72, height: 72, borderRadius: 20, backgroundColor: 'rgba(255,255,255,0.12)', alignItems: 'center', justifyContent: 'center' }}>
            <Icon name="qrcode.viewfinder" size={38} color="#FFFFFF" />
          </View>
          <Text variant="title1" tone="white" accessibilityRole="header">
            {t('scan.permissionTitle')}
          </Text>
          <Text variant="body" tone="inherit" style={{ color: 'rgba(255,255,255,0.72)' }}>
            {denied ? t('scan.denied') : t('scan.permissionBody')}
          </Text>
        </View>
        <View style={{ gap: 12, paddingBottom: insets.bottom + 12 }}>
          {permission ? (
            <Button
              title={denied ? t('scan.openSettings') : t('scan.allow')}
              icon={denied ? 'slider.horizontal.3' : 'camera.fill'}
              variant="prominent"
              size="large"
              onPress={() => (denied ? Linking.openSettings() : requestPermission())}
            />
          ) : null}
          <Button
            title={t('scan.enterCode')}
            icon="keyboard"
            variant="glass"
            glassScheme="dark"
            labelColor="#FFFFFF"
            size="large"
            onPress={() => router.replace('/join/enter')}
          />
        </View>
      </View>
    );
  }

  return (
    <View style={{ flex: 1, backgroundColor: '#000' }}>
      <SystemBars style="light" background="#000000" />
      <CameraView
        style={{ position: 'absolute', top: 0, left: 0, right: 0, bottom: 0 }}
        facing="back"
        enableTorch={torch}
        barcodeScannerSettings={{ barcodeTypes: ['qr'] }}
        onBarcodeScanned={onScanned}
      />
      <ScanOverlay width={width} height={height} top={holeTop} />

      {/* control layer: clear glass over the dimmed camera */}
      <View style={{ position: 'absolute', top: insets.top + 8, left: 16, right: 16, flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' }}>
        {closeButton}
        <Text variant="headline" tone="white" accessibilityRole="header">
          {t('scan.title')}
        </Text>
        <IconButton
          icon={torch ? 'flashlight.on.fill' : 'flashlight.off.fill'}
          label={t('scan.torch')}
          onPress={() => {
            haptics.light();
            setTorch((v) => !v);
          }}
          scheme="dark"
          color={torch ? '#FFD60A' : '#FFFFFF'}
        />
      </View>

      <Text
        variant="callout"
        tone="white"
        style={{ position: 'absolute', top: holeTop + HOLE + 28, left: 40, right: 40, textAlign: 'center', fontWeight: '600' }}>
        {t('scan.hint')}
      </Text>

      <View style={{ position: 'absolute', bottom: insets.bottom + 24, left: 0, right: 0, alignItems: 'center' }}>
        <Glass interactive scheme="dark" style={{ borderRadius: 26 }}>
          <Button
            title={t('scan.enterCode')}
            icon="keyboard"
            variant="plain"
            labelColor="#FFFFFF"
            onPress={() => router.replace('/join/enter')}
            style={{ paddingHorizontal: 12 }}
          />
        </Glass>
      </View>
    </View>
  );
}
