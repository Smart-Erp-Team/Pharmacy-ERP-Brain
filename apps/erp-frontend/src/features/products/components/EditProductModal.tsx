import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import type { Product, ProductCategory } from '../../../types/api';
import { useEditProductForm } from '../hooks/useProductsPageState';
import { EditProductFormFields } from './EditProductFormFields';

export interface EditProductModalProps {
  open: boolean;
  product: Product | null;
  categories: readonly ProductCategory[];
  isCategoriesError?: boolean;
  categoriesError?: ErrorFeedback | null;
  isRetryingCategories?: boolean;
  onRetryCategories?: () => void;
  onClose: () => void;
}

type EditProductModalContentProps = Omit<
  EditProductModalProps,
  'open' | 'product'
> & {
  product: Product;
};

function EditProductModalContent({
  product,
  categories,
  isCategoriesError = false,
  categoriesError = null,
  isRetryingCategories = false,
  onRetryCategories,
  onClose,
}: EditProductModalContentProps) {
  const {
    formId,
    isPending,
    submitError,
    register,
    control,
    errors,
    isDirty,
    handleClose,
    handleFormSubmit,
    barcodeField,
  } = useEditProductForm({ product, onClose });

  return (
    <Modal
      size="lg"
      open
      closeDisabled={isPending}
      onClose={handleClose}
      eyebrow="Product catalog"
      title={`Edit ${product.name}`}
      footer={
        <>
          <Button
            variant="secondary"
            onClick={handleClose}
            disabled={isPending}
          >
            Cancel
          </Button>
          <Button
            type="submit"
            form={formId}
            disabled={isPending || !isDirty}
            isLoading={isPending}
          >
            Save changes
          </Button>
        </>
      }
    >
      <form
        id={formId}
        onSubmit={handleFormSubmit}
        className="flex flex-col gap-4"
        noValidate
      >
        <ErrorAlert title="Could not update product" error={submitError} />

        {isCategoriesError || categoriesError ? (
          <Alert
            variant="warning"
            title={categoriesError?.title ?? 'Categories unavailable'}
            supportRef={categoriesError?.supportRef}
          >
            <div className="flex items-center justify-between gap-3">
              <span>
                {categoriesError?.message ??
                  'Category options could not be loaded.'}
              </span>
              {onRetryCategories && categoriesError?.isRetryable !== false ? (
                <Button
                  variant="secondary"
                  onClick={onRetryCategories}
                  disabled={isRetryingCategories}
                  isLoading={isRetryingCategories}
                >
                  Retry
                </Button>
              ) : null}
            </div>
          </Alert>
        ) : null}

        <EditProductFormFields
          currentCategoryId={product.category_id}
          currentBaseUomCode={product.base_uom_code}
          productUoms={product.uoms}
          categories={categories}
          disabled={isPending}
          register={register}
          control={control}
          errors={errors}
          barcodeField={barcodeField}
        />
      </form>
    </Modal>
  );
}

export function EditProductModal(props: EditProductModalProps) {
  if (!props.open || !props.product) return null;
  return (
    <EditProductModalContent
      key={props.product.product_id}
      product={props.product}
      categories={props.categories}
      isCategoriesError={props.isCategoriesError}
      categoriesError={props.categoriesError}
      isRetryingCategories={props.isRetryingCategories}
      onRetryCategories={props.onRetryCategories}
      onClose={props.onClose}
    />
  );
}
