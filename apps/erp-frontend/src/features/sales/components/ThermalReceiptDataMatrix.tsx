import { useMemo } from 'react';
import {
  dataMatrixToSvgPath,
  generateDataMatrix,
} from '../../../lib/barcode/dataMatrix';

export interface ThermalReceiptDataMatrixProps {
  value: string;
  caption?: string;
}

export function ThermalReceiptDataMatrix({
  value,
  caption,
}: ThermalReceiptDataMatrixProps) {
  const trimmed = value.trim();
  const matrixData = useMemo(() => {
    if (!trimmed) return null;
    try {
      const matrix = generateDataMatrix(trimmed);
      const total = matrix.size + matrix.quietZone * 2;
      return { total, path: dataMatrixToSvgPath(matrix) };
    } catch {
      return null;
    }
  }, [trimmed]);

  if (!matrixData) return null;

  return (
    <div className="thermal-qr" data-testid="thermal-receipt-datamatrix">
      <svg
        role="img"
        aria-label={`DataMatrix barcode for ${trimmed}`}
        viewBox={`0 0 ${matrixData.total} ${matrixData.total}`}
        shapeRendering="crispEdges"
        className="thermal-qr-svg"
      >
        <rect
          width={matrixData.total}
          height={matrixData.total}
          fill="#ffffff"
        />
        <path d={matrixData.path} fill="#000000" />
      </svg>
      {caption ? <p className="thermal-sub">{caption}</p> : null}
    </div>
  );
}
