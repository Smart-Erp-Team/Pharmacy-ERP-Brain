import { ErrorAlert } from '../../../components/ui/ErrorAlert';
import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import type { ProductUom } from '../../../types/api';
import { useProductUomForm } from '../hooks/useProductUomForm';
import { ProductUomFormFields } from './ProductUomFormFields';

export interface ProductUomFormBodyProps {
  productId: string;
  uom: ProductUom | null;
  existingUoms?: readonly ProductUom[];
  canWrite?: boolean;
  hasBaseUom: boolean;
  onClose: () => void;
}

export function ProductUomFormBody({
  productId,
  uom,
  existingUoms = [],
  canWrite = true,
  hasBaseUom,
  onClose,
}: ProductUomFormBodyProps) {
  const {
    isEdit,
    formId,
    isPending,
    isDirty,
    submitError,
    errors,
    isSellable,
    isPurchasable,
    isBase,
    isActive,
    register,
    setBool,
    onSubmit,
    closeIfIdle,
  } = useProductUomForm(productId, uom, onClose, { existingUoms, canWrite });

  return (
    <Modal
      size="lg"
      open
      closeDisabled={isPending}
      onClose={closeIfIdle}
      eyebrow="Units & Pricing"
      title={uom ? `Edit ${uom.uom_code}` : 'Add unit'}
      footer={
        <>
          <Button
            variant="secondary"
            onClick={closeIfIdle}
            disabled={isPending}
          >
            Cancel
          </Button>
          <Button
            type="submit"
            form={formId}
            disabled={isPending || (isEdit && !isDirty)}
            isLoading={isPending}
          >
            {isEdit ? 'Save changes' : 'Add unit'}
          </Button>
        </>
      }
    >
      <form
        id={formId}
        onSubmit={onSubmit}
        className="flex flex-col gap-4"
        noValidate
      >
        <ErrorAlert
          title={isEdit ? 'Could not update unit' : 'Could not add unit'}
          error={submitError}
        />
        <ProductUomFormFields
          uom={uom}
          hasBaseUom={hasBaseUom}
          isPending={isPending}
          isBase={isBase}
          isSellable={isSellable}
          isPurchasable={isPurchasable}
          isActive={isActive}
          errors={errors}
          register={register}
          onToggleBool={setBool}
        />
      </form>
    </Modal>
  );
}
