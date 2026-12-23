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
      className="border-border divide-border max-h-52 divide-y overflow-y-auto rounded-md border"
    >
      {products.map((product) => {
        const isSelected = selectedProductId === product.product_id;
        return (
          <li
            key={product.product_id}
            className={`flex items-center justify-between gap-3 px-3 py-2 ${isSelected ? 'bg-primary-soft' : 'bg-surface'}`}
          >
            <div className="flex flex-col">
              <span className="text-body text-text font-semibold">
                {product.name}
              </span>
              <span className="text-caption text-text-muted">
                SKU: {product.sku}
                {product.barcode ? ` · Barcode: ${product.barcode}` : ''}
              </span>
            </div>
            <Button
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
