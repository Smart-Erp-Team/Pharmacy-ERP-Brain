import { CopyButton } from '../../../components/ui/CopyButton';
import { Pencil } from 'lucide-react';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { PageHeading } from '../../../components/ui/PageHeading';
import type { Product, ProductCategory } from '../../../types/api';

export interface ProductDetailsHeaderProps {
  product: Product;
  category: ProductCategory | undefined;
  isCategoriesLoading?: boolean;
  canWrite: boolean;
  onEditProduct?: (product: Product) => void;
}

export function ProductDetailsHeader({
  product,
  category,
  isCategoriesLoading = false,
  canWrite,
  onEditProduct,
}: ProductDetailsHeaderProps) {
  return (
    <PageHeading
      eyebrow="Catalog & Inventory · Product Details"
      title={product.name}
      status={
        <div className="flex flex-wrap items-center gap-2">
          <Badge className="font-mono select-text">{product.sku}</Badge>
          <CopyButton label="SKU" value={product.sku} />
          <Badge variant={product.is_active ? 'success' : 'neutral'} dot>
            {product.is_active ? 'Active' : 'Inactive'}
          </Badge>
          <Badge
            variant={
              category ? 'info' : isCategoriesLoading ? 'neutral' : 'warning'
            }
          >
            {category
              ? category.name
              : isCategoriesLoading
                ? 'Loading category...'
                : 'Category unavailable'}
          </Badge>
        </div>
      }
      actions={
        canWrite && onEditProduct ? (
          <Button
            variant="primary"
            leadingIcon={<Pencil className="h-4 w-4" aria-hidden="true" />}
            onClick={() => onEditProduct(product)}
          >
            Edit product
          </Button>
        ) : undefined
      }
    />
  );
}
