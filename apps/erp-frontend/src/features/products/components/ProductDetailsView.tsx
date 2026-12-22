import { ApiClientError } from '../../../lib/api/client';
import {
  formatApiErrorMessage,
  getServerSupportTraceId,
} from '../../../lib/api/errorFormatting';
import { Suspense, lazy, useState } from 'react';
import { ArrowLeft } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { Card } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Skeleton } from '../../../components/ui/Skeleton';
import { Tabs } from '../../../components/ui/Tabs';
import { useDocumentTitle } from '../../../hooks/useDocumentTitle';
import { useAuth } from '../../../hooks/useAuth';
import type { Product, ProductCategory } from '../../../types/api';
import { useProductQuery } from '../hooks/useCatalogQueries';
import { BranchReorderTab } from './BranchReorderTab';
import { ProductDetailsHeader } from './ProductDetailsHeader';
import { ProductInfoTab } from './ProductInfoTab';
import { ProductUomsTab } from './ProductUomsTab';

const ProductForecastTab = lazy(() =>
  import('./ProductForecastTab').then((mod) => ({
    default: mod.ProductForecastTab,
  }))
);
export interface ProductDetailsViewProps {
  productId: string;
  initialProduct?: Product | null;
  categories: readonly ProductCategory[];
  isCategoriesLoading?: boolean;
  inventoryPath?: string;
  onBack: () => void;
  onEditProduct?: (product: Product) => void;
}
export function ProductDetailsView({
  productId,
  initialProduct,
  categories,
  isCategoriesLoading = false,
  inventoryPath,
  onBack,
  onEditProduct,
}: ProductDetailsViewProps) {
  const { hasAnyRole, can, runtime } = useAuth();
  const canReadReorder =
    hasAnyRole(['Admin', 'Pharmacist', 'Cashier']) && can('inventory:read');
  const canWrite =
    hasAnyRole(['Admin', 'Pharmacist']) &&
    can('inventory:write') &&
    runtime === 'Cloud';
  const query = useProductQuery(productId);
  const [activeTab, setActiveTab] = useState('Product Information');
  const status =
    query.error instanceof ApiClientError ? query.error.status : undefined;
  const unavailable = status === 401 || status === 403 || status === 404;
  const fallback =
    initialProduct?.product_id === productId ? initialProduct : null;
  const product = unavailable ? null : (query.data ?? fallback);
  useDocumentTitle(product ? `${product.name} · Products` : 'Product Details');
  const tabs = [
    'Product Information',
    'UOMs & Pricing',
    ...(canReadReorder ? ['Branch Reorder Settings'] : []),
    'AI Demand Forecast',
  ];
  const currentTab = tabs.includes(activeTab) ? activeTab : tabs[0];
  const category = product
    ? categories.find((c) => c.category_id === product.category_id)
    : undefined;
  const errorAlert = (title: string) => (
    <ErrorAlert
      title={title}
      error={{
        message: formatApiErrorMessage(
          query.error,
          'Unable to load product details.'
        ),
        supportRef: getServerSupportTraceId(query.error),
      }}
      isRetrying={query.isFetching}
      onRetry={() => void query.refetch()}
    />
  );
  return (
    <div className="flex flex-col gap-6">
      {!product ? (
        <div>
          <Button
            variant="secondary"
            leadingIcon={<ArrowLeft className="h-4 w-4" aria-hidden="true" />}
            onClick={onBack}
          >
            Back to products
          </Button>
        </div>
      ) : null}
      {!product && query.isLoading ? (
        <Card>
          <div
            role="status"
            aria-busy="true"
            aria-label="Loading product details"
            className="flex flex-col gap-4 p-6"
          >
            <Skeleton className="h-7 w-64" />
            <Skeleton className="h-32 w-full" />
          </div>
        </Card>
      ) : !product && query.isError ? (
        errorAlert('Could not load product')
      ) : !product ? (
        <Card>
          <EmptyState
            title="Product unavailable"
            description="Select a product from the catalog list to view its details."
          />
        </Card>
      ) : (
        <>
          <ProductDetailsHeader
            product={product}
            category={category}
            isCategoriesLoading={isCategoriesLoading}
            inventoryPath={inventoryPath}
            canWrite={canWrite && !!query.data && !query.isError}
            onBack={onBack}
            onEditProduct={onEditProduct}
          />
          {query.isError && errorAlert('Could not refresh product')}
          <Tabs
            labels={tabs}
            activeLabel={currentTab}
            onChange={setActiveTab}
          />
          {currentTab === 'Product Information' && (
            <ProductInfoTab
              product={product}
              categories={categories}
              isCategoriesLoading={isCategoriesLoading}
            />
          )}
          {currentTab === 'UOMs & Pricing' && (
            <ProductUomsTab
              key={product.product_id}
              product={product}
              canWriteOverride={!query.isError}
            />
          )}
          {currentTab === 'Branch Reorder Settings' && (
            <BranchReorderTab
              key={product.product_id}
              product={product}
              canWriteOverride={!query.isError}
            />
          )}
          {currentTab === 'AI Demand Forecast' && (
            <Suspense
              fallback={
                <Card>
                  <div
                    role="status"
                    aria-busy="true"
                    aria-label="Loading demand forecast"
                    className="p-6"
                  >
                    <Skeleton className="h-64 w-full" />
                  </div>
                </Card>
              }
            >
              <ProductForecastTab product={product} />
            </Suspense>
          )}
        </>
      )}
    </div>
  );
}
