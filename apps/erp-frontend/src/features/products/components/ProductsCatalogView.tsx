import { useCallback } from 'react';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { Plus } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card, CardHeader } from '../../../components/ui/Card';
import { PageHeading } from '../../../components/ui/PageHeading';
import { useBarcodeScanner } from '../../../hooks/useBarcodeScanner';
import { extractBarcodeSearchTerm } from '../../../lib/barcode/gs1Parser';
import type { useProductsPageState } from '../hooks/useProductsPageState';
import { CategoryTreePanel } from './CategoryTreePanel';
import { ProductsFilterBar } from './ProductsFilterBar';
import { ProductsTable } from './ProductsTable';

export interface ProductsCatalogViewProps {
  state: ReturnType<typeof useProductsPageState>;
}

export function ProductsCatalogView({ state }: ProductsCatalogViewProps) {
  const handleBarcodeScan = useCallback(
    (code: string) => {
      state.handleSearchChange(extractBarcodeSearchTerm(code) || code.trim());
    },
    [state]
  );

  useBarcodeScanner({
    enabled:
      !state.categoryModalState.open && state.productModalState.mode === null,
    onScan: handleBarcodeScan,
  });

  const productsError = state.productsQuery.isError
    ? queryErrorFeedback(state.productsQuery.error, {
        fallbackTitle: 'Could not load products',
        fallbackMessage: 'Unable to load products.',
      })
    : null;

  const categoriesError = state.categoriesQuery.isError
    ? queryErrorFeedback(state.categoriesQuery.error, {
        fallbackTitle: 'Could not load categories',
        fallbackMessage: 'Unable to load categories.',
      })
    : null;

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Catalog & Inventory"
        title="Products"
        description="Product catalog, units of measure, prices and the category tree."
        actions={
          state.canWriteCatalog ? (
            <Button
              variant="primary"
              size="md"
              leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
              onClick={state.openCreateProductModal}
            >
              Add product
            </Button>
          ) : undefined
        }
      />

      {!state.canWriteCatalog ? (
        <Alert variant="info" title="Read-only catalog">
          {state.isBranchLocal
            ? 'Catalog changes require the Cloud deployment.'
            : 'Your account has read-only access to the product catalog.'}
        </Alert>
      ) : null}

      <div className="grid grid-cols-1 gap-4 lg:grid-cols-[minmax(0,1fr)_minmax(350px,30%)] lg:items-start">
        <Card>
          <CardHeader title="Product list" />
          <ProductsFilterBar
            searchTerm={state.searchTerm}
            selectedCategoryId={state.selectedCategoryId}
            includeInactive={state.includeInactive}
            categories={state.categories}
            hasActiveFilters={state.hasActiveFilters}
            isBranchLocal={state.isBranchLocal}
            onSearchChange={state.handleSearchChange}
            onCategoryChange={state.handleCategoryChange}
            onIncludeInactiveChange={state.handleIncludeInactiveChange}
            onResetFilters={state.resetFilters}
          />
          <ProductsTable
            products={state.products}
            categoryNameById={state.categoryNameById}
            getCategoryName={state.getCategoryName}
            canWriteCatalog={state.canWriteCatalog}
            isLoading={state.productsQuery.isLoading}
            isUpdating={state.isProductsUpdating}
            isPaginationDisabled={state.productsQuery.isPlaceholderData}
            errorMessage={productsError?.message ?? null}
            errorFeedback={productsError}
            isRetrying={state.productsQuery.isFetching}
            supportRef={productsError?.supportRef}
            togglingProductIds={state.togglingProductIds}
            hasActiveFilters={state.hasActiveFilters}
            page={state.page}
            pageSize={state.pageSize}
            totalCount={state.totalCount}
            hasNextPage={state.hasNextPage}
            onPageChange={state.handlePageChange}
            onRetry={() => {
              void state.productsQuery.refetch();
            }}
            onResetFilters={state.resetFilters}
            onAddProduct={state.openCreateProductModal}
            onViewProduct={(product) =>
              state.setSelectedProductId(product.product_id)
            }
            onEditProduct={state.openEditProductModal}
            onToggleActive={(product, nextActive) => {
              void state.handleToggleActive(product, nextActive);
            }}
          />
        </Card>

        <CategoryTreePanel
          nodes={state.categoryTree}
          selectedCategoryId={state.selectedCategoryId}
          includeInactive={state.includeInactive}
          canWriteCatalog={state.canWriteCatalog}
          isLoading={state.categoriesQuery.isLoading}
          errorMessage={categoriesError?.message ?? null}
          errorFeedback={categoriesError}
          isRetrying={state.categoriesQuery.isFetching}
          supportRef={categoriesError?.supportRef}
          onRetry={() => {
            void state.categoriesQuery.refetch();
          }}
          onSelectCategory={state.handleCategorySelect}
          onAddCategory={state.openCreateCategoryModal}
          onEditCategory={state.openEditCategoryModal}
        />
      </div>
    </div>
  );
}
