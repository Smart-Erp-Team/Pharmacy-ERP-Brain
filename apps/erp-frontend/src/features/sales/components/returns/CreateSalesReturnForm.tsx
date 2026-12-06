import { useEffect } from 'react';
import { zodResolver } from '@hookform/resolvers/zod';
import { useFieldArray, useForm } from 'react-hook-form';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { EmptyState } from '../../../../components/ui/EmptyState';
import type { NormalizedSalesInvoice } from '../../../../types/api';
import { useSalesReturnSubmission } from '../../hooks/useSalesReturnSubmission';
import {
  createDefaultSalesReturnFormValues,
  createDefaultSalesReturnLine,
  MAX_RETURN_LINES,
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
  const {
    control,
    register,
    handleSubmit,
    setError,
    setFocus,
    formState: { errors, isSubmitting },
  } = useForm<SalesReturnFormValues>({
    resolver: zodResolver(salesReturnFormSchema),
    defaultValues: createDefaultSalesReturnFormValues(invoice),
    mode: 'onTouched',
  });

  const { submit, pending, submitError, isPending } = useSalesReturnSubmission(
    invoice,
    buildReturnDetailPath,
    setError
  );
  const { fields, append, remove } = useFieldArray({ control, name: 'lines' });

  useEffect(() => {
    if (invoice.lines.length > 0) {
      setFocus('reason_code');
    }
  }, [invoice.lines.length, setFocus]);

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

  const handleAddLine = () => {
    const usedIds = new Set(fields.map((field) => field.invoice_line_id));
    const nextLine =
      invoice.lines.find((line) => !usedIds.has(line.invoice_line_id)) ??
      invoice.lines[0];
    if (nextLine && fields.length < MAX_RETURN_LINES) {
      append(createDefaultSalesReturnLine(nextLine.invoice_line_id));
    }
  };

  if (pending)
    return (
      <PendingSalesReturn
        attempt={pending}
        invoice={invoice}
        error={submitError}
        busy={isBusy}
        onRetry={submit}
      />
    );
  const onValidSubmit = handleSubmit((values) =>
    submit(toCreateSalesReturnPayload(values))
  );
  return (
    <form onSubmit={onValidSubmit} className="flex flex-col gap-4" noValidate>
      <ReturnInvoiceContextBar
        invoice={invoice}
        buildInvoiceDetailPath={buildInvoiceDetailPath}
        disabled={isBusy}
        onChangeInvoice={onChangeInvoice}
      />
      {submitError ? (
        <Alert variant="danger" title="Could not post sales return">
          {submitError}
        </Alert>
      ) : null}
      <ReturnFormMetadataFields
        control={control}
        register={register}
        errors={errors}
        disabled={isBusy}
      />
      <SalesReturnLinesFieldList
        fields={fields}
        invoiceLines={invoice.lines}
        control={control}
        errors={errors}
        disabled={isBusy}
        onAddLine={handleAddLine}
        onRemoveLine={(rowIndex) => remove(rowIndex)}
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
