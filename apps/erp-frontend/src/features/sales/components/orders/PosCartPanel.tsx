import { useEffect } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useFieldArray, useForm } from 'react-hook-form';
import { Alert } from '../../../../components/ui/Alert';
import {
  flushCartPersistence,
  useCartStore,
} from '../../../../stores/cartStore';
import { usePosCartSubmit } from '../../hooks/usePosCartSubmit';
import {
  cartItemsToOrderLineValues,
  findMatchingOrderLineIndex,
  parsePositiveNumber,
  salesOrderLinesFormSchema,
  toCartItemSnapshot,
  toOrderLineFormValue,
  type PickedCatalogLineInput,
  type SalesOrderLinesFormValues,
} from '../../schemas/salesOrderSchema';
import { CatalogPickerCard } from './CatalogPickerCard';
import { PosCartFormCard } from './PosCartFormCard';

export interface PosCartPanelProps {
  userId: string;
  branchId: string;
  branchLabel: string;
  isBranchActive?: boolean;
  currencyCode?: string;
  buildOrderDetailPath: (id: string) => string;
}

export function PosCartPanel({
  userId,
  branchId,
  branchLabel,
  isBranchActive = true,
  currencyCode,
  buildOrderDetailPath,
}: PosCartPanelProps) {
  const store = useCartStore.getState();
  const { hydrateFromSession } = store;
  const form = useForm<SalesOrderLinesFormValues>({
    resolver: zodResolver(salesOrderLinesFormSchema),
    defaultValues: { lines: [] },
    mode: 'onTouched',
  });
  const { reset } = form;
  const { fields, append, update, remove } = useFieldArray({
    control: form.control,
    name: 'lines',
  });
  const submitState = usePosCartSubmit({
    userId,
    branchId,
    setError: form.setError,
    reset,
    buildOrderDetailPath,
  });

  useEffect(() => {
    if (!userId || !branchId) return;
    hydrateFromSession(userId, branchId);
    reset({
      lines: cartItemsToOrderLineValues(useCartStore.getState().items),
    });
  }, [userId, branchId, hydrateFromSession, reset]);

  useEffect(() => () => flushCartPersistence(), []);

  const handleAddLine = (picked: PickedCatalogLineInput) => {
    submitState.setSubmitError(null);
    store.addItem(toCartItemSnapshot(picked));
    const currentLines = form.getValues('lines');
    const idx = findMatchingOrderLineIndex(
      currentLines,
      picked.productId,
      picked.productUomId
    );
    if (idx >= 0) update(idx, toOrderLineFormValue(picked, currentLines[idx]));
    else append(toOrderLineFormValue(picked));
  };

  const pending =
    form.formState.isSubmitting || submitState.createMutation.isPending;

  return (
    <fieldset
      disabled={pending || !isBranchActive}
      className="flex min-w-0 flex-col gap-4"
    >
      {!isBranchActive && (
        <Alert variant="warning" title="Branch is inactive">
          This branch is inactive. Reactivate it before creating new POS draft
          orders.
        </Alert>
      )}
      <div className="grid grid-cols-1 items-start gap-6 xl:grid-cols-[minmax(0,1.25fr)_minmax(380px,0.95fr)]">
        <div className="min-w-0">
          <CatalogPickerCard
            title="Add Catalog Products"
            branchId={branchId}
            currencyCode={currencyCode}
            scannerEnabled={!pending && isBranchActive}
            description={`Active branch: ${branchLabel}. Only active sellable units with configured sale prices are shown.`}
            onAddLine={handleAddLine}
          />
        </div>
        <div className="min-w-0 xl:sticky xl:top-[84px]">
          <PosCartFormCard
            control={form.control}
            fields={fields}
            errors={form.formState.errors}
            register={form.register}
            submitError={submitState.submitError}
            currencyCode={currencyCode}
            pending={pending}
            submitIntent={submitState.submitIntent}
            canSubmit={fields.length > 0 && Boolean(branchId) && isBranchActive}
            onSubmit={form.handleSubmit(submitState.onSubmit)}
            onSaveDraft={() => submitState.setSubmitIntent('draft')}
            onCreateAndCheckout={() => submitState.setSubmitIntent('checkout')}
            onClearCart={() => {
              store.clearCart();
              form.reset({ lines: [] });
              submitState.setSubmitError(null);
            }}
            onQuantityChange={(line, raw) => {
              const parsed = parsePositiveNumber(raw);
              if (parsed !== null) {
                store.updateQuantity(
                  line.product_id,
                  line.product_uom_id,
                  parsed
                );
              }
            }}
            onRemoveLine={(index, line) => {
              store.removeItem(line.product_id, line.product_uom_id);
              remove(index);
            }}
          />
        </div>
      </div>
    </fieldset>
  );
}
