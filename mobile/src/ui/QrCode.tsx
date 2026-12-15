import { View } from 'react-native';
import QRCode from 'react-native-qrcode-svg';

/**
 * Invite QR on a white tile (QR needs dark-on-light to scan reliably, in dark mode too).
 * Concentric: tile radius 28, padding 16 → the code's own corners stay square inside.
 */
export function QrCode({ value, size = 200, label }: { value: string; size?: number; label?: string }) {
  return (
    <View
      accessible
      accessibilityRole="image"
      accessibilityLabel={label}
      style={{
        padding: 16,
        borderRadius: 28,
        backgroundColor: '#FFFFFF',
        alignSelf: 'center',
        shadowColor: '#000',
        shadowOpacity: 0.12,
        shadowRadius: 20,
        shadowOffset: { width: 0, height: 8 },
      }}>
      <QRCode value={value || ' '} size={size} color="#000000" backgroundColor="#FFFFFF" ecl="M" quietZone={0} />
    </View>
  );
}
