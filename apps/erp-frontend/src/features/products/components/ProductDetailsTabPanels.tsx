import { lazy, Suspense } from 'react';
import { Skeleton } from '../../../components/ui/Skeleton';
import type { Product, ProductCategory } from '../../../types/api';
import { BranchReorderTab } from './BranchReorderTab';
import { PRODUCT_DETAILS_TABS } from './productDetailsTabs';
import { ProductInfoTab } from './ProductInfoTab';
import { ProductUomsTab } from './ProductUomsTab';

const ProductForecastTab = lazy(() =>
  import('./ProductForecastTab').then((module) => ({
    default: module.ProductForecastTab,
  }))
);

export interface ProductDetailsTabPanelsProps {
  readonly currentTab: string;
  readonly product: Product;
  readonly categories: readonly ProductCategory[];
  readonly isCategoriesLoading: boolean;
  readonly initialBranchId?: string | null;
  readonly canWriteOverride: boolean;
}

export function ProductDetailsTabPanels({
  currentTab,
  product,
  categories,
  isCategoriesLoading,
  initialBranchId,
  canWriteOverride,
}: ProductDetailsTabPanelsProps) {
  if (currentTab === PRODUCT_DETAILS_TABS.INFO) {
    return (
      <ProductInfoTab
        product={product}
        categories={categories}
        isCategoriesLoading={isCategoriesLoading}
      />
    );
  }
  if (currentTab === PRODUCT_DETAILS_TABS.UOMS) {
    return (
      <ProductUomsTab
        key={product.product_id}
        product={product}
        canWriteOverride={canWriteOverride}
      />
    );
  }
  if (currentTab === PRODUCT_DETAILS_TABS.REORDER) {
    return (
      <BranchReorderTab
        key={product.product_id}
        product={product}
        initialBranchId={initialBranchId}
        canWriteOverride={canWriteOverride}
      />
    );
  }
  if (currentTab === PRODUCT_DETAILS_TABS.FORECAST) {
    return (
      <Suspense fallback={<Skeleton className="h-[320px] w-full" />}>
        <ProductForecastTab
          key={product.product_id}
          product={product}
          initialBranchId={initialBranchId}
        />
      </Suspense>
    );
  }
  return null;
}
