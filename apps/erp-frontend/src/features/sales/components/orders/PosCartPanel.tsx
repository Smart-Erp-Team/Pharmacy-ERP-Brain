import {
  type ErrorFeedback,
  errorFeedback,
} from '../../../../lib/api/errorFormatting';
import { useEffect, useState } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useFieldArray, useForm, useWatch } from 'react-hook-form';
import { useNavigate } from 'react-router-dom';
import { toast } from '../../../../lib/toast';
import {
  calculateCartPreview,
  useCartStore,
} from '../../../../stores/cartStore';
import { useCreateSalesOrderMutation } from '../../hooks/useSalesOrders';
import { applySalesOrderLinesApiError } from '../../schemas/salesOrderErrorMapper';
import {
  cartItemsToOrderLineValues,
  findMatchingOrderLineIndex,
  parsePositiveNumber,
  salesOrderLinesFormSchema,
  toCartItemSnapshot,
  toCreateSalesOrderPayload,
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
  buildOrderDetailPath: (id: string) => string;
}

export function PosCartPanel({
  userId,
  branchId,
  branchLabel,
  buildOrderDetailPath,
}: PosCartPanelProps) {
  const navigate = useNavigate();
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const items = useCartStore((state) => state.items);
  const { addItem, updateQuantity, removeItem, hydrateFromSession, clearCart } =
    useCartStore.getState();
  const createMutation = useCreateSalesOrderMutation();
  const { control, register, handleSubmit, setError, reset, formState } =
    useForm<SalesOrderLinesFormValues>({
      resolver: zodResolver(salesOrderLinesFormSchema),
      defaultValues: { lines: [] },
      mode: 'onTouched',
    });
  const { fields, append, update, remove } = useFieldArray({
    control,
    name: 'lines',
  });
  const watchedLines = useWatch({ control, name: 'lines' }) ?? [];

  useEffect(() => {
    if (!userId || !branchId) return;
    hydrateFromSession(userId, branchId);
    reset({ lines: cartItemsToOrderLineValues(useCartStore.getState().items) });
  }, [userId, branchId, hydrateFromSession, reset]);

  const handleAddLine = (picked: PickedCatalogLineInput) => {
    setSubmitError(null);
    addItem(toCartItemSnapshot(picked));
    const idx = findMatchingOrderLineIndex(
      watchedLines,
      picked.productId,
      picked.productUomId
    );
    if (idx >= 0) update(idx, toOrderLineFormValue(picked, watchedLines[idx]));
    else append(toOrderLineFormValue(picked));
  };

  const onSubmit = async (values: SalesOrderLinesFormValues) => {
    setSubmitError(null);
    try {
      const created = await createMutation.mutateAsync({
        payload: toCreateSalesOrderPayload(branchId, values),
      });
      toast.success(`Draft order ${created.order_no} saved.`);
      if (!useCartStore.getState().clearSubmittedCart(userId, branchId, items))
        return;
      reset({ lines: [] });
      navigate(buildOrderDetailPath(created.sales_order_id));
    } catch (error: unknown) {
      setSubmitError(
        errorFeedback(
          error,
          applySalesOrderLinesApiError(
            error,
            setError,
            'Unable to save draft sales order. Please try again.'
          )
        )
      );
    }
  };

  const preview = calculateCartPreview(items);
  const pending = formState.isSubmitting || createMutation.isPending;

  return (
    <fieldset disabled={pending} className="flex min-w-0 flex-col gap-4">
      <CatalogPickerCard
        title="Add Catalog Products"
        description={`Active branch: ${branchLabel}. Only active sellable units with configured sale prices are shown.`}
        onAddLine={handleAddLine}
      />
      <PosCartFormCard
        fields={fields}
        watchedLines={watchedLines}
        errors={formState.errors}
        register={register}
        submitError={submitError}
        lineCount={preview.lineCount}
        estimatedSubtotal={preview.estimatedSubtotal}
        pending={pending}
        canSubmit={fields.length > 0 && Boolean(branchId)}
        onSubmit={handleSubmit(onSubmit)}
        onClearCart={() => {
          clearCart();
          reset({ lines: [] });
          setSubmitError(null);
        }}
        onQuantityChange={(line, raw) => {
          const parsed = parsePositiveNumber(raw);
          if (parsed !== null) {
            updateQuantity(line.product_id, line.product_uom_id, parsed);
          }
        }}
        onRemoveLine={(index, line) => {
          removeItem(line.product_id, line.product_uom_id);
          remove(index);
        }}
      />
    </fieldset>
  );
}
