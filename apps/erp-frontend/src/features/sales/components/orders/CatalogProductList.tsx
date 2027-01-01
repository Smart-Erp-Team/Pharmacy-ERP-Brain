import { Button } from '../../../../components/ui/Button';
import { EmptyState } from '../../../../components/ui/EmptyState';
import type { Product } from '../../../products';

export interface CatalogProductListProps {
  products: readonly Product[];
  selectedProductId: string | null;
  onSelectProduct: (product: Product) => void;
  actionLabel?: string;
}

export function CatalogProductList({
  products,
  selectedProductId,
  onSelectProduct,
  actionLabel = 'Select',
}: CatalogProductListProps) {
  if (products.length === 0) {
    return (
      <EmptyState
        title="No active products found"
        description="Try a different product name, SKU, or barcode."
      />
    );
  }

  return (
    <ul
      aria-label="Catalog products"
      className="border-border divide-border max-h-[340px] divide-y overflow-y-auto rounded-md border"
    >
      {products.map((product) => {
        const isSelected = selectedProductId === product.product_id;
        return (
          <li
            key={product.product_id}
            className={`flex items-center justify-between gap-3 px-3.5 py-2.5 transition-colors duration-150 ${
              isSelected
                ? 'bg-primary-soft'
                : 'bg-surface hover:bg-background/60'
            }`}
          >
            <div className="flex min-w-0 flex-col gap-0.5">
              <span className="text-body text-text truncate font-semibold">
                {product.name}
              </span>
              <span className="text-caption text-text-muted tabular-nums">
                SKU: {product.sku}
                {product.barcode ? ` · Barcode: ${product.barcode}` : ''}
              </span>
            </div>
            <Button
              size="sm"
              variant={isSelected ? 'primary' : 'secondary'}
              onClick={() => onSelectProduct(product)}
            >
              {isSelected ? 'Selected' : actionLabel}
            </Button>
          </li>
        );
      })}
    </ul>
  );
}
