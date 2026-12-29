import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { queryErrorFeedback } from '../../../lib/api/errorFormatting';
import { CategoryFormModal } from '../components/CategoryFormModal';
import { CreateProductModal } from '../components/CreateProductModal';
import { EditProductModal } from '../components/EditProductModal';
import { ProductDetailsView } from '../components/ProductDetailsView';
import { ProductsCatalogView } from '../components/ProductsCatalogView';
import { useProductsPageState } from '../hooks/useProductsPageState';

/**
 * Product catalog screen: master-detail catalog list + category tree,
 * switching into the 4-tab Product Details view while keeping catalog modals available.
 */
export interface ProductsPageProps {
  inventoryPath?: string;
}

export function ProductsPage({ inventoryPath }: ProductsPageProps = {}) {
  const state = useProductsPageState();
  if (state.selectedProductId === '') {
    return (
      <Alert variant="warning" title="Invalid medicine link.">
        Open a medicine from the list to view its details.{' '}
        <Button
          variant="secondary"
          onClick={() => state.setSelectedProductId(null)}
        >
          Back to products
        </Button>
      </Alert>
    );
  }
  const selectedProduct = state.selectedProductId
    ? (state.products.find(
        (item) => item.product_id === state.selectedProductId
      ) ?? null)
    : null;
  const categoriesError = state.categoriesQuery.isError
    ? queryErrorFeedback(state.categoriesQuery.error, {
        fallbackTitle: 'Categories unavailable',
        fallbackMessage: 'Category options could not be loaded.',
      })
    : null;

  return (
    <>
      {state.selectedProductId ? (
        <ProductDetailsView
          key={state.selectedProductId}
          productId={state.selectedProductId}
          initialProduct={selectedProduct}
          initialTab={state.initialDetailsTab}
          initialBranchId={state.initialDetailsBranchId}
          categories={state.categories}
          isCategoriesLoading={state.categoriesQuery.isPending}
          onBack={() => state.setSelectedProductId(null)}
          inventoryPath={inventoryPath}
          onEditProduct={state.openEditProductModal}
        />
      ) : (
        <ProductsCatalogView state={state} />
      )}

      <CategoryFormModal
        open={state.categoryModalState.open}
        category={state.categoryModalState.category}
        categories={state.categories}
        onClose={state.closeCategoryModal}
      />

      <CreateProductModal
        open={state.productModalState.mode === 'create'}
        categories={state.categories}
        isCategoriesError={state.categoriesQuery.isError}
        categoriesError={categoriesError}
        isRetryingCategories={state.categoriesQuery.isFetching}
        onRetryCategories={() => {
          void state.categoriesQuery.refetch();
        }}
        onClose={state.closeProductModal}
      />

      <EditProductModal
        open={state.productModalState.mode === 'edit'}
        product={state.productModalState.product}
        categories={state.categories}
        isCategoriesError={state.categoriesQuery.isError}
        categoriesError={categoriesError}
        isRetryingCategories={state.categoriesQuery.isFetching}
        onRetryCategories={() => {
          void state.categoriesQuery.refetch();
        }}
        onClose={state.closeProductModal}
      />
    </>
  );
}
