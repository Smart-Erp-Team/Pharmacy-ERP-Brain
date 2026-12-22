import {
  type ErrorFeedback,
  errorFeedback,
} from '../../../../lib/api/errorFormatting';
import { useEffect, useState, type BaseSyntheticEvent } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useFieldArray, useForm } from 'react-hook-form';
import { useNavigate } from 'react-router-dom';
import { Alert } from '../../../../components/ui/Alert';
import { toast } from '../../../../lib/toast';
import {
  flushCartPersistence,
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
  const navigate = useNavigate();
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const [submitIntent, setSubmitIntent] = useState<'draft' | 'checkout'>(
    'draft'
  );
  const { addItem, updateQuantity, removeItem, hydrateFromSession, clearCart } =
    useCartStore.getState();
  const createMutation = useCreateSalesOrderMutation();
  const {
    control,
    register,
    getValues,
    handleSubmit,
    setError,
    reset,
    formState,
  } = useForm<SalesOrderLinesFormValues>({
    resolver: zodResolver(salesOrderLinesFormSchema),
    defaultValues: { lines: [] },
    mode: 'onTouched',
  });
  const { fields, append, update, remove } = useFieldArray({
    control,
    name: 'lines',
  });

  useEffect(() => {
    if (!userId || !branchId) return;
    hydrateFromSession(userId, branchId);
    reset({ lines: cartItemsToOrderLineValues(useCartStore.getState().items) });
  }, [userId, branchId, hydrateFromSession, reset]);

  useEffect(() => () => flushCartPersistence(), []);

  const handleAddLine = (picked: PickedCatalogLineInput) => {
    setSubmitError(null);
    addItem(toCartItemSnapshot(picked));
    const currentLines = getValues('lines');
    const idx = findMatchingOrderLineIndex(
      currentLines,
      picked.productId,
      picked.productUomId
    );
    if (idx >= 0) update(idx, toOrderLineFormValue(picked, currentLines[idx]));
    else append(toOrderLineFormValue(picked));
  };

  const onSubmit = async (
    values: SalesOrderLinesFormValues,
    event?: BaseSyntheticEvent
  ) => {
    setSubmitError(null);
    flushCartPersistence();
    const submittedSnapshot = values.lines.map((line) => ({
      productId: line.product_id.trim(),
      productUomId: line.product_uom_id.trim(),
      productName: line.product_name ?? line.product_id,
      uomName: line.uom_code ?? '',
      sku: line.product_sku ?? '',
      quantity: parsePositiveNumber(line.entered_qty) ?? 0,
      unitPrice: line.unit_price_preview ?? null,
      ...(typeof line.tax_rate_preview === 'number'
        ? { taxRate: line.tax_rate_preview }
        : {}),
    }));
    const shouldOpenCheckout =
      event?.nativeEvent instanceof SubmitEvent &&
      event.nativeEvent.submitter instanceof HTMLButtonElement &&
      event.nativeEvent.submitter.dataset.submitIntent === 'checkout';
    setSubmitIntent(shouldOpenCheckout ? 'checkout' : 'draft');
    try {
      const created = await createMutation.mutateAsync({
        payload: toCreateSalesOrderPayload(branchId, values),
      });
      toast.success(`Draft order ${created.order_no} saved.`);
      if (
        !useCartStore
          .getState()
          .clearSubmittedCart(userId, branchId, submittedSnapshot)
      ) {
        return;
      }
      reset({ lines: [] });
      const detailPath = buildOrderDetailPath(created.sales_order_id);
      navigate(
        shouldOpenCheckout && created.estimated_grand_total > 0
          ? `${detailPath}?checkout=1`
          : detailPath
      );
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

  const pending = formState.isSubmitting || createMutation.isPending;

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
            control={control}
            fields={fields}
            errors={formState.errors}
            register={register}
            submitError={submitError}
            currencyCode={currencyCode}
            pending={pending}
            submitIntent={submitIntent}
            canSubmit={fields.length > 0 && Boolean(branchId) && isBranchActive}
            onSubmit={handleSubmit(onSubmit)}
            onSaveDraft={() => setSubmitIntent('draft')}
            onCreateAndCheckout={() => setSubmitIntent('checkout')}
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
        </div>
      </div>
    </fieldset>
  );
}
