import { CopyButton } from '../../../components/ui/CopyButton';
import { ArrowLeft, Package, Pencil } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { buttonVariants } from '../../../components/ui/buttonStyles';
import { PageHeading } from '../../../components/ui/PageHeading';
import type { Product, ProductCategory } from '../../../types/api';

export interface ProductDetailsHeaderProps {
  product: Product;
  category: ProductCategory | undefined;
  isCategoriesLoading?: boolean;
  inventoryPath?: string;
  canWrite: boolean;
  onBack?: () => void;
  onEditProduct?: (product: Product) => void;
}

export function ProductDetailsHeader({
  product,
  category,
  isCategoriesLoading = false,
  inventoryPath,
  canWrite,
  onBack,
  onEditProduct,
}: ProductDetailsHeaderProps) {
  const stockHref = inventoryPath
    ? `${inventoryPath}?search=${encodeURIComponent(product.sku)}`
    : null;
  const hasActions =
    Boolean(onBack) ||
    Boolean(stockHref) ||
    (canWrite && Boolean(onEditProduct));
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
        hasActions ? (
          <div className="flex flex-wrap items-center gap-2">
            {onBack ? (
              <Button
                variant="secondary"
                leadingIcon={
                  <ArrowLeft className="h-4 w-4" aria-hidden="true" />
                }
                onClick={onBack}
              >
                Back to products
              </Button>
            ) : null}
            {stockHref ? (
              <Link
                to={stockHref}
                className={buttonVariants({ variant: 'secondary' })}
              >
                <Package className="h-4 w-4" aria-hidden="true" />
                View stock
              </Link>
            ) : null}
            {canWrite && onEditProduct ? (
              <Button
                variant="secondary"
                leadingIcon={<Pencil className="h-4 w-4" aria-hidden="true" />}
                onClick={() => onEditProduct(product)}
              >
                Edit product
              </Button>
            ) : null}
          </div>
        ) : undefined
      }
    />
  );
}
