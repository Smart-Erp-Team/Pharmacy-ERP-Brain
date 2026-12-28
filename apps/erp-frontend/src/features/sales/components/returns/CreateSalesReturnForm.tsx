import { useEffect, useMemo } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useFieldArray, useForm } from 'react-hook-form';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { EmptyState } from '../../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import type { NormalizedSalesInvoice } from '../../../../types/api';
import { useReturnWindowStart } from '../../hooks/useSalesBusinessDate';
import {
  useInvoiceReturnedQuantities,
  useSalesReturnSubmission,
} from '../../hooks/useSalesReturnSubmission';
import {
  collectSelectedLineIndices,
  describeSalesReturnQueryError,
} from '../../schemas/salesReturnErrorMapper';
import {
  createDefaultSalesReturnFormValues,
  salesReturnFormSchema,
  toCreateSalesReturnPayload,
  type SalesReturnFormValues,
} from '../../schemas/salesReturnSchema';
import { PendingSalesReturn } from './PendingSalesReturn';
import { computeLineReturnability } from './returnDisplay';
import { ReturnEstimatedRefundBar } from './ReturnEstimatedRefundBar';
import { ReturnFormMetadataFields } from './ReturnFormMetadataFields';
import { ReturnInvoiceContextBar } from './ReturnInvoiceContextBar';
import { SalesReturnLinesFieldList } from './SalesReturnLinesFieldList';

export interface CreateSalesReturnFormProps {
  invoice: NormalizedSalesInvoice;
  buildReturnDetailPath: (id: string) => string;
  buildInvoiceDetailPath: (id: string) => string;
  onChangeInvoice: () => void;
  onCancel: () => void;
}

export function CreateSalesReturnForm({
  invoice,
  buildReturnDetailPath,
  buildInvoiceDetailPath,
  onChangeInvoice,
  onCancel,
}: CreateSalesReturnFormProps) {
  const form = useForm<SalesReturnFormValues>({
    resolver: zodResolver(salesReturnFormSchema),
    defaultValues: createDefaultSalesReturnFormValues(invoice),
    mode: 'onTouched',
  });
  const { errors, dirtyFields, isSubmitting } = form.formState;

  const returnWindowStart = useReturnWindowStart(invoice.branch_id);
  const returned = useInvoiceReturnedQuantities(invoice.invoice_id);
  const { returnedBaseByLineId } = returned;
  const { submit, discardPending, pending, submitError, isPending } =
    useSalesReturnSubmission(
      invoice,
      buildReturnDetailPath,
      form.setError,
      form.getValues
    );
  const { fields } = useFieldArray({ control: form.control, name: 'lines' });

  const totalRemainingReturnableQtyBase = useMemo(() => {
    const { remainingByIndex } = computeLineReturnability(
      fields,
      invoice.lines,
      returnedBaseByLineId
    );
    return remainingByIndex.reduce((sum, qty) => sum + qty, 0);
  }, [fields, invoice.lines, returnedBaseByLineId]);

  const isOutsideReturnWindow =
    Date.parse(invoice.issued_at) < Date.parse(returnWindowStart);
  const canIssueCashRefund =
    Math.round((invoice.paid_amount - invoice.refunded_amount) * 100) / 100 > 0;
  const isReturnBlocked =
    isOutsideReturnWindow ||
    (!returned.isLoadingReturned &&
      !returned.isError &&
      totalRemainingReturnableQtyBase <= 0);

  useEffect(() => {
    if (!pending && invoice.lines.length > 0) form.setFocus('reason_code');
  }, [form, invoice.lines.length, pending]);

  useEffect(() => {
    if (!canIssueCashRefund) form.setValue('issue_cash_refund', false);
  }, [canIssueCashRefund, form]);

  if (invoice.lines.length === 0) {
    return (
      <EmptyState
        title="No returnable lines on this invoice"
        description="This invoice does not contain any line items."
        action={
          <Button variant="secondary" onClick={onChangeInvoice}>
            Choose another invoice
          </Button>
        }
      />
    );
  }

  const isBusy = isSubmitting || isPending;
  if (pending) {
    return (
      <PendingSalesReturn
        attempt={pending}
        invoice={invoice}
        error={submitError}
        busy={isBusy}
        onRetry={submit}
        onDiscard={discardPending}
        onChangeInvoice={onChangeInvoice}
      />
    );
  }

  const handleToggleAll = (selected: boolean, indices: readonly number[]) =>
    indices.forEach((rowIndex) =>
      form.setValue(`lines.${rowIndex}.selected`, selected, {
        shouldDirty: true,
        shouldValidate: true,
      })
    );

  const onValidSubmit = form.handleSubmit((values) =>
    submit(toCreateSalesReturnPayload(values), undefined, {
      selectedLineIndices: collectSelectedLineIndices(values.lines),
      reasonChoice: values.reason_code,
    })
  );

  const submitBlocked =
    isBusy || isReturnBlocked || returned.isLoadingReturned || returned.isError;
  const returnedError = returned.isError
    ? describeSalesReturnQueryError(returned.error, {
        fallbackTitle: 'Could not verify previously returned quantities',
        fallbackMessage: 'Unable to load prior returns for this invoice.',
        resourceLabel: 'sales return records',
      })
    : null;
  return (
    <form onSubmit={onValidSubmit} className="flex flex-col gap-4" noValidate>
      <ReturnInvoiceContextBar
        invoice={invoice}
        buildInvoiceDetailPath={buildInvoiceDetailPath}
        disabled={isBusy}
        onChangeInvoice={onChangeInvoice}
      />
      {isOutsideReturnWindow && (
        <Alert variant="warning" title="Outside 14-day return window">
          This invoice is older than the 14-day return window and cannot be
          returned.
        </Alert>
      )}
      {!isOutsideReturnWindow && isReturnBlocked && (
        <Alert variant="info" title="Invoice fully returned">
          All sold quantities on this invoice have already been returned.
        </Alert>
      )}
      {returnedError && (
        <ErrorAlert
          title={returnedError.title}
          error={returnedError}
          onRetry={returnedError.isRetryable ? returned.refetch : undefined}
        />
      )}
      {submitError && (
        <Alert
          supportRef={submitError.supportRef}
          variant="danger"
          title={submitError.title ?? 'Could not post sales return'}
        >
          {submitError.message}
        </Alert>
      )}
      <ReturnFormMetadataFields
        branchId={invoice.branch_id}
        control={form.control}
        register={form.register}
        errors={errors}
        disabled={isBusy || isReturnBlocked}
        canIssueCashRefund={canIssueCashRefund}
      />
      <SalesReturnLinesFieldList
        fields={fields}
        invoiceLines={invoice.lines}
        returnedBaseByLineId={returnedBaseByLineId}
        isLoadingReturned={returned.isLoadingReturned}
        control={form.control}
        setValue={form.setValue}
        dirtyLines={dirtyFields.lines}
        errors={errors}
        disabled={isBusy || isReturnBlocked}
        onToggleAll={handleToggleAll}
      />
      <ReturnEstimatedRefundBar
        control={form.control}
        invoiceLines={invoice.lines}
        currencyCode={invoice.currency_code}
      />
      <div className="border-border flex flex-wrap items-center justify-end gap-2 border-t pt-4">
        <Button variant="secondary" disabled={isBusy} onClick={onCancel}>
          Cancel
        </Button>
        <Button
          type="submit"
          disabled={submitBlocked}
          isLoading={isBusy}
          title={
            isOutsideReturnWindow
              ? 'Outside the 14-day return window'
              : returned.isLoadingReturned
                ? 'Checking previously returned quantities...'
                : isReturnBlocked
                  ? 'No remaining returnable quantity'
                  : undefined
          }
        >
          Post sales return
        </Button>
      </div>
    </form>
  );
}
