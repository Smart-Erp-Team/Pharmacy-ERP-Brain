import { useState } from 'react';
import { ArrowLeft } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { Card } from '../../../components/ui/Card';
import { EmptyState } from '../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Skeleton } from '../../../components/ui/Skeleton';
import { Tabs } from '../../../components/ui/Tabs';
import { useAuth } from '../../../hooks/useAuth';
import { useDocumentTitle } from '../../../hooks/useDocumentTitle';
import { ApiClientError } from '../../../lib/api/client';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { canReadBrainInsights } from '../../../lib/auth/permissions';
import type { Product, ProductCategory } from '../../../types/api';
import { useProductQuery } from '../hooks/useCatalogQueries';
import { ProductDetailsHeader } from './ProductDetailsHeader';
import { ProductDetailsTabPanels } from './ProductDetailsTabPanels';
import {
  buildProductDetailsTabs,
  resolveProductDetailsTabLabel,
  type ProductDetailsTabSlug,
} from './productDetailsTabs';

export interface ProductDetailsViewProps {
  productId: string;
  initialProduct?: Product | null;
  initialTab?: ProductDetailsTabSlug | null;
  initialBranchId?: string | null;
  categories: readonly ProductCategory[];
  isCategoriesLoading?: boolean;
  inventoryPath?: string;
  onBack: () => void;
  onEditProduct?: (product: Product) => void;
}

export function ProductDetailsView(props: ProductDetailsViewProps) {
  const { productId, initialProduct, initialTab, initialBranchId } = props;
  const { categories, isCategoriesLoading = false, inventoryPath } = props;
  const { onBack, onEditProduct } = props;
  const { hasAnyRole, can, runtime, currentUser } = useAuth();
  const canReadReorder =
    hasAnyRole(['Admin', 'Pharmacist', 'Cashier']) && can('inventory:read');
  const canWrite =
    hasAnyRole(['Admin', 'Pharmacist']) &&
    can('inventory:write') &&
    runtime === 'Cloud';
  const query = useProductQuery(productId);
  const seededTab = resolveProductDetailsTabLabel(initialTab);
  const [tabSelection, setTabSelection] = useState({
    seed: seededTab,
    label: seededTab,
  });
  const activeTab =
    tabSelection.seed === seededTab ? tabSelection.label : seededTab;
  const status =
    query.error instanceof ApiClientError ? query.error.status : undefined;
  const unavailable = status === 401 || status === 403 || status === 404;
  const fallback =
    initialProduct?.product_id === productId ? initialProduct : null;
  const product = unavailable ? null : (query.data ?? fallback);
  useDocumentTitle(product ? `${product.name} · Products` : 'Product Details');
  const tabs = buildProductDetailsTabs({
    canReadReorder,
    canReadForecast: canReadBrainInsights(runtime, currentUser),
  });
  const currentTab = tabs.includes(activeTab) ? activeTab : tabs[0];
  const category = product
    ? categories.find((c) => c.category_id === product.category_id)
    : undefined;
  const errorAlert = (title: string) => (
    <ErrorAlert
      title={title}
      error={queryErrorFeedback(query.error, {
        fallbackTitle: title,
        fallbackMessage: 'Unable to load product details.',
        notFoundTitle: 'Product not found',
      })}
      isRetrying={query.isFetching}
      onRetry={() => void query.refetch()}
    />
  );

  if (!product) {
    return (
      <div className="flex flex-col gap-6">
        <div>
          <Button
            variant="secondary"
            leadingIcon={<ArrowLeft className="h-4 w-4" aria-hidden="true" />}
            onClick={onBack}
          >
            Back to products
          </Button>
        </div>
        {query.isLoading ? (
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
        ) : query.isError ? (
          errorAlert('Could not load product')
        ) : (
          <Card>
            <EmptyState
              title="Product unavailable"
              description="Select a product from the catalog list to view its details."
            />
          </Card>
        )}
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-6">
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
        variant="underline"
        labels={tabs}
        activeLabel={currentTab}
        onChange={(label) => setTabSelection({ seed: seededTab, label })}
      />
      <ProductDetailsTabPanels
        currentTab={currentTab}
        product={product}
        categories={categories}
        isCategoriesLoading={isCategoriesLoading}
        initialBranchId={initialBranchId}
        canWriteOverride={!query.isError}
      />
    </div>
  );
}
