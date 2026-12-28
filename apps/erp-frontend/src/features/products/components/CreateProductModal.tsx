import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import type { ErrorFeedback } from '../../../lib/api/errorFormatting';
import type { ProductCategory } from '../../../types/api';
import { useCreateProductForm } from '../hooks/useProductsPageState';
import { CreateProductFormFields } from './CreateProductFormFields';

export interface CreateProductModalProps {
  open: boolean;
  categories: readonly ProductCategory[];
  isCategoriesError?: boolean;
  categoriesError?: ErrorFeedback | null;
  isRetryingCategories?: boolean;
  onRetryCategories?: () => void;
  onClose: () => void;
}

function CreateProductModalContent({
  categories,
  isCategoriesError = false,
  categoriesError = null,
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
    handleNameChange,
    handleSkuManualEdit,
    handleMainUnitChange,
    handleSellableForUnit,
    handleHasStripToggle,
    handleHasTabletToggle,
    handleFormSubmit,
    barcodeField,
  } = useCreateProductForm({ onClose });

  return (
    <Modal
      size="lg"
      open
      closeDisabled={isPending}
      onClose={handleClose}
      eyebrow="Medicines"
      title="Add medicine"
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
            Add medicine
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
        <ErrorAlert title="Could not add medicine" error={submitError} />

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

        <CreateProductFormFields
          categories={categories}
          disabled={isPending}
          register={register}
          control={control}
          errors={errors}
          barcodeField={barcodeField}
          onNameChange={handleNameChange}
          onSkuManualEdit={handleSkuManualEdit}
          onMainUnitChange={handleMainUnitChange}
          onHasStripToggle={handleHasStripToggle}
          onHasTabletToggle={handleHasTabletToggle}
          onSellableForUnit={handleSellableForUnit}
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
      categoriesError={props.categoriesError}
      isRetryingCategories={props.isRetryingCategories}
      onRetryCategories={props.onRetryCategories}
      onClose={props.onClose}
    />
  );
}
