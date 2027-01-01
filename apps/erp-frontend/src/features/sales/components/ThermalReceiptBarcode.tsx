import { useMemo } from 'react';
import { code128ToSvgPath, encodeCode128 } from '../../../lib/barcode/code128';

const BARCODE_VIEWBOX_HEIGHT = 46;

export interface ThermalReceiptBarcodeProps {
  value: string;
  caption?: string;
}

export function ThermalReceiptBarcode({
  value,
  caption,
}: ThermalReceiptBarcodeProps) {
  const trimmed = value.trim();
  const barcodeData = useMemo(() => {
    if (!trimmed) return null;
    try {
      const encoding = encodeCode128(trimmed);
      return {
        totalModules: encoding.totalModules,
        path: code128ToSvgPath(encoding, BARCODE_VIEWBOX_HEIGHT),
      };
    } catch {
      return null;
    }
  }, [trimmed]);

  if (!barcodeData) return null;

  return (
    <div
      className="thermal-barcode flex flex-col items-center gap-1"
      data-testid="thermal-receipt-barcode"
    >
      <svg
        role="img"
        aria-label={`Code 128 barcode for ${trimmed}`}
        width="100%"
        height={BARCODE_VIEWBOX_HEIGHT}
        viewBox={`0 0 ${barcodeData.totalModules} ${BARCODE_VIEWBOX_HEIGHT}`}
        preserveAspectRatio="none"
        shapeRendering="crispEdges"
        className="thermal-barcode-svg block h-[46px] w-full bg-white"
      >
        <rect
          width={barcodeData.totalModules}
          height={BARCODE_VIEWBOX_HEIGHT}
          fill="#ffffff"
        />
        <path d={barcodeData.path} fill="#000000" />
      </svg>
      <p className="thermal-barcode-value text-center font-mono text-[11px] leading-tight whitespace-nowrap">
        {trimmed}
      </p>
      {caption ? <p className="thermal-sub">{caption}</p> : null}
    </div>
  );
}
