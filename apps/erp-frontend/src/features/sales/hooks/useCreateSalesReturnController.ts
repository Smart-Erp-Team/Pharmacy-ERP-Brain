import { useEffect, useMemo } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useFieldArray, useForm } from 'react-hook-form';
import type { NormalizedSalesInvoice } from '../../../types/api';
import { useReturnWindowStart } from './useSalesBusinessDate';
import {
  useInvoiceReturnedQuantities,
  useSalesReturnSubmission,
} from './useSalesReturnSubmission';
import {
  collectSelectedLineIndices,
  describeSalesReturnQueryError,
} from '../schemas/salesReturnErrorMapper';
import {
  createDefaultSalesReturnFormValues,
  salesReturnFormSchema,
  toCreateSalesReturnPayload,
  type SalesReturnFormValues,
} from '../schemas/salesReturnSchema';
import { computeLineReturnability } from '../components/returns/returnDisplay';

export function useCreateSalesReturnController(
  invoice: NormalizedSalesInvoice,
  buildReturnDetailPath: (id: string) => string
) {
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

  const isBusy = isSubmitting || isPending;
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

  return {
    form,
    fields,
    errors,
    dirtyFields,
    returned,
    returnedBaseByLineId,
    submit,
    discardPending,
    pending,
    submitError,
    isBusy,
    isOutsideReturnWindow,
    canIssueCashRefund,
    isReturnBlocked,
    submitBlocked,
    returnedError,
    handleToggleAll,
    onValidSubmit,
  };
}
