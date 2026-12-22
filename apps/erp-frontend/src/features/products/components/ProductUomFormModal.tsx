import type { ProductUom } from '../../../types/api';
import { ProductUomFormBody } from './ProductUomFormBody';

export interface ProductUomFormModalProps {
  open: boolean;
  productId: string;
  uom: ProductUom | null;
  existingUoms?: readonly ProductUom[];
  canWrite?: boolean;
  hasBaseUom?: boolean;
  onClose: () => void;
}

export function ProductUomFormModal({
  open,
  productId,
  uom,
  existingUoms = [],
  canWrite = true,
  hasBaseUom = true,
  onClose,
}: ProductUomFormModalProps) {
  if (!open) return null;
  return (
    <ProductUomFormBody
      key={uom?.product_uom_id ?? 'new-uom'}
      productId={productId}
      uom={uom}
      existingUoms={existingUoms}
      canWrite={canWrite}
      hasBaseUom={hasBaseUom}
      onClose={onClose}
    />
  );
}
