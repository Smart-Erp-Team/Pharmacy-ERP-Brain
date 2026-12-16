import { useEffect } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useFieldArray, useForm } from 'react-hook-form';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { EmptyState } from '../../../../components/ui/EmptyState';
import type { NormalizedSalesInvoice } from '../../../../types/api';
import {
  useInvoiceReturnedQuantities,
  useSalesReturnSubmission,
} from '../../hooks/useSalesReturnSubmission';
import { collectSelectedLineIndices } from '../../schemas/salesReturnErrorMapper';
import {
  createDefaultSalesReturnFormValues,
  salesReturnFormSchema,
  toCreateSalesReturnPayload,
  type SalesReturnFormValues,
} from '../../schemas/salesReturnSchema';
import { PendingSalesReturn } from './PendingSalesReturn';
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

  const returnedBaseByLineId = useInvoiceReturnedQuantities(invoice.invoice_id);
  const { submit, pending, submitError, isPending } = useSalesReturnSubmission(
    invoice,
    buildReturnDetailPath,
    form.setError,
    form.getValues
  );
  const { fields } = useFieldArray({ control: form.control, name: 'lines' });

  useEffect(() => {
    if (invoice.lines.length > 0) form.setFocus('reason_code');
  }, [form, invoice.lines.length]);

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

  return (
    <form onSubmit={onValidSubmit} className="flex flex-col gap-4" noValidate>
      <ReturnInvoiceContextBar
        invoice={invoice}
        buildInvoiceDetailPath={buildInvoiceDetailPath}
        disabled={isBusy}
        onChangeInvoice={onChangeInvoice}
      />
      {submitError && (
        <Alert
          supportRef={submitError.supportRef}
          variant="danger"
          title="Could not post sales return"
        >
          {submitError.message}
        </Alert>
      )}
      <ReturnFormMetadataFields
        branchId={invoice.branch_id}
        control={form.control}
        register={form.register}
        errors={errors}
        disabled={isBusy}
      />
      <SalesReturnLinesFieldList
        fields={fields}
        invoiceLines={invoice.lines}
        returnedBaseByLineId={returnedBaseByLineId}
        control={form.control}
        setValue={form.setValue}
        dirtyLines={dirtyFields.lines}
        errors={errors}
        disabled={isBusy}
        onToggleAll={handleToggleAll}
      />
      <div className="border-border flex flex-wrap items-center justify-end gap-2 border-t pt-4">
        <Button variant="secondary" disabled={isBusy} onClick={onCancel}>
          Cancel
        </Button>
        <Button type="submit" disabled={isBusy} isLoading={isBusy}>
          Post sales return
        </Button>
      </div>
    </form>
  );
}
