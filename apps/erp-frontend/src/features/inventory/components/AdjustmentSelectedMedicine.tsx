import { X } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import type { Product } from '../../products';

export interface AdjustmentSelectedMedicineProps {
  readonly product: Product;
  readonly disabled: boolean;
  readonly error?: string;
  readonly onClear: () => void;
}

export function AdjustmentSelectedMedicine({
  product,
  disabled,
  error,
  onClear,
}: AdjustmentSelectedMedicineProps) {
  return (
    <div className="flex flex-col gap-1.5">
      <span className="text-body text-text font-semibold">
        Medicine
        <span className="text-danger ml-0.5" aria-hidden="true">
          *
        </span>
      </span>
      <div
        className={`bg-surface flex h-9 items-center justify-between gap-2 rounded-sm border px-3 py-0 ${error ? 'border-danger' : 'border-border-strong'}`}
      >
        <div className="min-w-0 truncate" title={product.name}>
          <span className="text-body text-text font-medium">
            {product.name}
          </span>{' '}
          <span className="text-caption text-text-muted font-mono">
            ({product.sku})
          </span>
        </div>
        {!disabled ? (
          <Button
            type="button"
            variant="ghost"
            size="icon"
            aria-label="Clear medicine"
            title="Clear medicine"
            onClick={onClear}
          >
            <X className="h-3.5 w-3.5" aria-hidden="true" />
          </Button>
        ) : null}
      </div>
      {error ? (
        <p role="alert" className="text-body-sm text-danger font-medium">
          {error}
        </p>
      ) : null}
    </div>
  );
}
