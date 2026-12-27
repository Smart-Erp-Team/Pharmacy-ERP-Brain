import { useMemo } from 'react';
import {
  generateQrCodeMatrix,
  qrMatrixToSvgPath,
} from '../../../lib/barcode/qrCode';

export interface ThermalReceiptQrCodeProps {
  value: string;
  caption?: string;
}

export function ThermalReceiptQrCode({
  value,
  caption,
}: ThermalReceiptQrCodeProps) {
  const trimmed = value.trim();
  const qrData = useMemo(() => {
    if (!trimmed) return null;
    try {
      const matrix = generateQrCodeMatrix(trimmed);
      const total = matrix.size + matrix.quietZone * 2;
      return { total, path: qrMatrixToSvgPath(matrix) };
    } catch {
      return null;
    }
  }, [trimmed]);

  if (!qrData) return null;

  return (
    <div className="thermal-qr" data-testid="thermal-receipt-qr">
      <svg
        role="img"
        aria-label={`QR code for ${trimmed}`}
        viewBox={`0 0 ${qrData.total} ${qrData.total}`}
        shapeRendering="crispEdges"
        className="thermal-qr-svg"
      >
        <rect width={qrData.total} height={qrData.total} fill="#ffffff" />
        <path d={qrData.path} fill="#000000" />
      </svg>
      {caption ? <p className="thermal-sub">{caption}</p> : null}
    </div>
  );
}
