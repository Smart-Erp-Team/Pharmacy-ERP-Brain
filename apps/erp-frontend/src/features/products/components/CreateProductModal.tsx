import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import type { ProductCategory } from '../../../types/api';
import { useCreateProductForm } from '../hooks/useProductsPageState';
import { CreateProductFormFields } from './CreateProductFormFields';

export interface CreateProductModalProps {
  open: boolean;
  categories: readonly ProductCategory[];
  isCategoriesError?: boolean;
  isRetryingCategories?: boolean;
  onRetryCategories?: () => void;
  onClose: () => void;
}

function CreateProductModalContent({
  categories,
  isCategoriesError = false,
  isRetryingCategories = false,
  onRetryCategories,
  onClose,
}: Omit<CreateProductModalProps, 'open'>) {
  const {
    formId,
    isPending,
    submitError,
    register,
    control,
    errors,
    handleClose,
    handleSellableChange,
    handleSubUnitSellableChange,
    handleSubUnitsToggle,
    handleIncludeStripToggle,
    handleFormSubmit,
    barcodeField,
  } = useCreateProductForm({ onClose });

  return (
    <Modal
      size="lg"
      open
      onClose={handleClose}
      eyebrow="Product catalog"
      title="Add product"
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
            disabled={isPending}
            isLoading={isPending}
          >
            Create product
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
        <ErrorAlert title="Could not create product" error={submitError} />

        {isCategoriesError ? (
          <Alert variant="warning" title="Categories unavailable">
            <div className="flex items-center justify-between gap-3">
              <span>Category options could not be loaded.</span>
              {onRetryCategories ? (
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

        <CreateProductFormFields
          categories={categories}
          disabled={isPending}
          register={register}
          control={control}
          errors={errors}
          barcodeField={barcodeField}
          onSellableChange={handleSellableChange}
          onSubUnitsToggle={handleSubUnitsToggle}
          onIncludeStripToggle={handleIncludeStripToggle}
          onSubUnitSellableChange={handleSubUnitSellableChange}
        />
      </form>
    </Modal>
  );
}

export function CreateProductModal(props: CreateProductModalProps) {
  if (!props.open) return null;
  return (
    <CreateProductModalContent
      categories={props.categories}
      isCategoriesError={props.isCategoriesError}
      isRetryingCategories={props.isRetryingCategories}
      onRetryCategories={props.onRetryCategories}
      onClose={props.onClose}
    />
  );
}
