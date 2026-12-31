import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { EmptyState } from '../../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import type { NormalizedSalesInvoice } from '../../../../types/api';
import { useCreateSalesReturnController } from '../../hooks/useCreateSalesReturnController';
import { PendingSalesReturn } from './PendingSalesReturn';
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
  const vm = useCreateSalesReturnController(invoice, buildReturnDetailPath);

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

  if (vm.pending) {
    return (
      <PendingSalesReturn
        attempt={vm.pending}
        invoice={invoice}
        error={vm.submitError}
        busy={vm.isBusy}
        onRetry={vm.submit}
        onDiscard={vm.discardPending}
        onChangeInvoice={onChangeInvoice}
      />
    );
  }

  return (
    <form
      onSubmit={vm.onValidSubmit}
      className="flex flex-col gap-5"
      noValidate
    >
      <ReturnInvoiceContextBar
        invoice={invoice}
        buildInvoiceDetailPath={buildInvoiceDetailPath}
        disabled={vm.isBusy}
        onChangeInvoice={onChangeInvoice}
      />
      {vm.isOutsideReturnWindow && (
        <Alert variant="warning" title="Outside 14-day return window">
          This invoice is older than the 14-day return window and cannot be
          returned.
        </Alert>
      )}
      {!vm.isOutsideReturnWindow && vm.isReturnBlocked && (
        <Alert variant="info" title="Invoice fully returned">
          All sold quantities on this invoice have already been returned.
        </Alert>
      )}
      {vm.returnedError && (
        <ErrorAlert
          title={vm.returnedError.title}
          error={vm.returnedError}
          onRetry={
            vm.returnedError.isRetryable ? vm.returned.refetch : undefined
          }
        />
      )}
      {vm.submitError && (
        <Alert
          supportRef={vm.submitError.supportRef}
          variant="danger"
          title={vm.submitError.title ?? 'Could not post sales return'}
        >
          {vm.submitError.message}
        </Alert>
      )}
      <ReturnFormMetadataFields
        branchId={invoice.branch_id}
        control={vm.form.control}
        register={vm.form.register}
        errors={vm.errors}
        disabled={vm.isBusy || vm.isReturnBlocked}
        canIssueCashRefund={vm.canIssueCashRefund}
      />
      <SalesReturnLinesFieldList
        fields={vm.fields}
        invoiceLines={invoice.lines}
        returnedBaseByLineId={vm.returnedBaseByLineId}
        isLoadingReturned={vm.returned.isLoadingReturned}
        control={vm.form.control}
        setValue={vm.form.setValue}
        dirtyLines={vm.dirtyFields.lines}
        errors={vm.errors}
        disabled={vm.isBusy || vm.isReturnBlocked}
        onToggleAll={vm.handleToggleAll}
      />
      <ReturnEstimatedRefundBar
        control={vm.form.control}
        invoiceLines={invoice.lines}
        currencyCode={invoice.currency_code}
      />
      <div className="border-border flex flex-wrap items-center justify-end gap-2 border-t pt-4">
        <Button variant="secondary" disabled={vm.isBusy} onClick={onCancel}>
          Cancel
        </Button>
        <Button
          type="submit"
          disabled={vm.submitBlocked}
          isLoading={vm.isBusy}
          title={
            vm.isOutsideReturnWindow
              ? 'Outside the 14-day return window'
              : vm.returned.isLoadingReturned
                ? 'Checking previously returned quantities...'
                : vm.isReturnBlocked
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
