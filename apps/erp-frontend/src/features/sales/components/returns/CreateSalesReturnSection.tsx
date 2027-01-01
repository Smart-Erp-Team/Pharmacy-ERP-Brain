import { X } from 'lucide-react';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { Card, CardHeader } from '../../../../components/ui/Card';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { useSalesInvoiceQuery } from '../../hooks/useSalesInvoices';
import { describeSalesReturnQueryError } from '../../schemas/salesReturnErrorMapper';
import { CreateSalesReturnForm } from './CreateSalesReturnForm';
import { ReturnInvoicePicker } from './ReturnInvoicePicker';

export interface CreateSalesReturnSectionProps {
  selectedInvoiceId: string;
  activeBranchId: string;
  invoicesPath: string;
  buildReturnDetailPath: (id: string) => string;
  buildInvoiceDetailPath: (id: string) => string;
  onSelectInvoice: (invoiceId: string) => void;
  onClearInvoice: () => void;
  onClose: () => void;
}

export function CreateSalesReturnSection({
  selectedInvoiceId,
  activeBranchId,
  invoicesPath,
  buildReturnDetailPath,
  buildInvoiceDetailPath,
  onSelectInvoice,
  onClearInvoice,
  onClose,
}: CreateSalesReturnSectionProps) {
  const normalizedInvoiceId = selectedInvoiceId.trim();
  const invoiceQuery = useSalesInvoiceQuery(normalizedInvoiceId || undefined, {
    enabled: Boolean(normalizedInvoiceId),
  });
  const invoiceError = invoiceQuery.isError
    ? describeSalesReturnQueryError(invoiceQuery.error, {
        fallbackTitle: 'Could not load invoice',
        fallbackMessage: 'Unable to load the selected invoice.',
        resourceLabel: 'sales invoices',
        notFoundTitle: 'Invoice not found',
      })
    : null;

  return (
    <Card>
      <CardHeader
        title="Create Sales Return"
        description={
          normalizedInvoiceId
            ? 'Review sold quantities in UOM and base units, choose each line disposition, and post the return.'
            : 'Choose an invoice from the active branch to start a sales return.'
        }
        action={
          <Button
            variant="ghost"
            aria-label="Close create return form"
            leadingIcon={<X className="h-4 w-4" aria-hidden="true" />}
            onClick={onClose}
          >
            Close
          </Button>
        }
      />
      <div className="p-4">
        {!normalizedInvoiceId ? (
          <ReturnInvoicePicker
            key={activeBranchId}
            branchId={activeBranchId}
            invoicesPath={invoicesPath}
            buildInvoiceDetailPath={buildInvoiceDetailPath}
            onSelectInvoice={onSelectInvoice}
          />
        ) : invoiceQuery.isPending ? (
          <div
            role="status"
            aria-busy="true"
            aria-label="Loading invoice details"
            className="flex flex-col gap-3"
          >
            <Skeleton className="h-14 w-full" />
            <Skeleton className="h-24 w-full" />
          </div>
        ) : invoiceError ? (
          <Alert
            supportRef={invoiceError.supportRef}
            variant="danger"
            title={invoiceError.title}
          >
            <div className="flex flex-wrap items-center justify-between gap-3">
              <span>{invoiceError.message}</span>
              <div className="flex items-center gap-2">
                {invoiceError.isRetryable ? (
                  <Button
                    variant="secondary"
                    onClick={() => {
                      void invoiceQuery.refetch();
                    }}
                  >
                    Retry
                  </Button>
                ) : null}
                <Button variant="ghost" onClick={onClearInvoice}>
                  Choose another invoice
                </Button>
              </div>
            </div>
          </Alert>
        ) : !invoiceQuery.data ? null : invoiceQuery.data.branch_id !==
          activeBranchId ? (
          <Alert
            variant="warning"
            title="Invoice belongs to a different branch"
          >
            <Button variant="secondary" onClick={onClearInvoice}>
              Choose another invoice
            </Button>
          </Alert>
        ) : (
          <CreateSalesReturnForm
            key={invoiceQuery.data.invoice_id}
            invoice={invoiceQuery.data}
            buildReturnDetailPath={buildReturnDetailPath}
            buildInvoiceDetailPath={buildInvoiceDetailPath}
            onChangeInvoice={onClearInvoice}
            onCancel={onClose}
          />
        )}
      </div>
    </Card>
  );
}
