import { type ErrorFeedback } from '../../../../lib/api/errorFormatting';
import { useEffect, useState } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { zodResolver } from '@hookform/resolvers/zod';
import { useFieldArray, useForm, useWatch } from 'react-hook-form';
import { ApiClientError } from '../../../../lib/api/client';
import { toast } from '../../../../lib/toast';
import { Button } from '../../../../components/ui/Button';
import { Card, CardHeader } from '../../../../components/ui/Card';
import type { SalesOrder } from '../../../../types/api';
import { salesKeys } from '../../hooks/salesKeys';
import { useReplaceSalesOrderLinesMutation } from '../../hooks/useSalesOrders';
import { ORDER_LINES_EDITOR_ANCHOR_ID } from '../checkout/OrderOutOfStockAlert';
import { sanitizeLineShortageMap } from '../../schemas/checkoutErrorMapper';
import {
  evaluateSavedDraftRepricing,
  upsertPickedOrderLine,
} from '../../schemas/checkoutSchema';
import {
  applySalesOrderLinesApiError,
  formatSalesOrderMutationErrorFeedback,
} from '../../schemas/salesOrderErrorMapper';
import {
  orderLinesToFormValues,
  salesOrderLinesFormSchema,
  toReplaceSalesOrderLinesPayload,
  type PickedCatalogLineInput,
  type RepricingSummary,
  type SalesOrderLinesFormValues,
} from '../../schemas/salesOrderSchema';
import { CatalogPickerCard } from './CatalogPickerCard';
import { OrderFormAlerts } from './OrderFormAlerts';
import { PosCartLinesTable } from './PosCartLinesTable';

export interface OrderLinesEditorProps {
  order: SalesOrder;
  externalLineErrors?: ReadonlyMap<number, string>;
  scannerEnabled?: boolean;
  onClearExternalLineErrors?: () => void;
  onDirtyChange?: (isDirty: boolean) => void;
  onRepricingDetected: (repricing: RepricingSummary | null) => void;
}

export function OrderLinesEditor({
  order,
  externalLineErrors,
  scannerEnabled = true,
  onClearExternalLineErrors,
  onDirtyChange,
  onRepricingDetected,
}: OrderLinesEditorProps) {
  const queryClient = useQueryClient();
  const [submitError, setSubmitError] = useState<ErrorFeedback | null>(null);
  const replaceMutation = useReplaceSalesOrderLinesMutation();
  const { control, register, handleSubmit, setError, reset, formState } =
    useForm<SalesOrderLinesFormValues>({
      resolver: zodResolver(salesOrderLinesFormSchema),
      defaultValues: { lines: orderLinesToFormValues(order.lines) },
      mode: 'onTouched',
    });
  const { fields, append, update, remove } = useFieldArray({
    control,
    name: 'lines',
  });
  const watchedLines = useWatch({ control, name: 'lines' }) ?? [];
  const { isSubmitting, isDirty, errors } = formState;
  useEffect(() => {
    onDirtyChange?.(isDirty);
  }, [isDirty, onDirtyChange]);
  useEffect(() => {
    if (!isDirty) {
      reset({ lines: orderLinesToFormValues(order.lines) });
    }
  }, [isDirty, order.lines, reset]);
  const handleAddLine = (picked: PickedCatalogLineInput) => {
    setSubmitError(null);
    onClearExternalLineErrors?.();
    upsertPickedOrderLine(watchedLines, picked, update, append);
  };
  const onSubmit = async (values: SalesOrderLinesFormValues) => {
    setSubmitError(null);
    onClearExternalLineErrors?.();
    try {
      const updated = await replaceMutation.mutateAsync({
        orderId: order.sales_order_id,
        branchId: order.branch_id,
        payload: toReplaceSalesOrderLinesPayload(values),
      });
      onRepricingDetected(evaluateSavedDraftRepricing(order, updated, values));
      reset({ lines: orderLinesToFormValues(updated.lines) });
      toast.success('Draft lines updated with server pricing.');
    } catch (error: unknown) {
      if (
        error instanceof ApiClientError &&
        error.code === 'INVALID_STATE_TRANSITION'
      ) {
        void Promise.all([
          queryClient.invalidateQueries({
            queryKey: salesKeys.orders.detail(order.sales_order_id),
          }),
          queryClient.invalidateQueries({
            queryKey: salesKeys.orders.lists(),
          }),
        ]);
      }
      const message = applySalesOrderLinesApiError(error, setError);
      setSubmitError(
        formatSalesOrderMutationErrorFeedback(
          error,
          message,
          'Could not update draft lines'
        )
      );
    }
  };
  const sanitizedLineErrors = externalLineErrors
    ? sanitizeLineShortageMap(externalLineErrors, order.lines)
    : undefined;
  const pending = isSubmitting || replaceMutation.isPending;
  const linesError =
    errors.lines?.root?.message ??
    (!Array.isArray(errors.lines) ? errors.lines?.message : undefined);

  return (
    <fieldset disabled={pending} className="flex min-w-0 flex-col gap-4">
      <CatalogPickerCard
        title="Add Product to Draft"
        branchId={order.branch_id}
        currencyCode={order.currency_code}
        scannerEnabled={scannerEnabled && !pending}
        description="Search active catalog items and select a sellable unit to append to this draft."
        onAddLine={handleAddLine}
      />
      <div id={ORDER_LINES_EDITOR_ANCHOR_ID} className="scroll-mt-20">
        <Card>
          <CardHeader
            title="Edit Draft Lines"
            description="Modify quantities or remove lines, then save to re-price the draft on the server."
          />
          <form onSubmit={handleSubmit(onSubmit)} noValidate>
            <OrderFormAlerts
              submitErrorTitle={
                submitError?.title ?? 'Could not update draft lines'
              }
              submitError={submitError}
              linesError={linesError}
            />
            <PosCartLinesTable
              fields={fields}
              watchedLines={watchedLines}
              errors={errors}
              externalLineErrors={sanitizedLineErrors}
              register={register}
              currencyCode={order.currency_code}
              emptyTitle="No draft lines"
              emptyDescription="Add at least one catalog line above before saving."
              minLines={1}
              onQuantityChange={() => onClearExternalLineErrors?.()}
              onRemoveLine={(index) => {
                onClearExternalLineErrors?.();
                remove(index);
              }}
            />
            <div className="border-border flex items-center justify-end gap-2 border-t px-4 py-3">
              <Button
                variant="secondary"
                disabled={!isDirty || pending}
                onClick={() => {
                  reset({ lines: orderLinesToFormValues(order.lines) });
                  setSubmitError(null);
                  onClearExternalLineErrors?.();
                }}
              >
                Reset changes
              </Button>
              <Button
                type="submit"
                isLoading={pending}
                disabled={!isDirty || fields.length === 0 || pending}
              >
                Save Line Changes
              </Button>
            </div>
          </form>
        </Card>
      </div>
    </fieldset>
  );
}
