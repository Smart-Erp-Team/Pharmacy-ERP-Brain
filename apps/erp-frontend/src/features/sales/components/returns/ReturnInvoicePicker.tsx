import { Link } from 'react-router-dom';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { EmptyState } from '../../../../components/ui/EmptyState';
import { Skeleton } from '../../../../components/ui/Skeleton';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import { useSalesInvoicesQuery } from '../../hooks/useSalesInvoices';
import { formatSalesReturnQueryError } from '../../schemas/salesReturnErrorMapper';
import { ReturnInvoicePickerRow } from './ReturnInvoicePickerRow';

const PICKER_SKELETON_ROWS = [0, 1, 2] as const;

export interface ReturnInvoicePickerProps {
  branchId: string;
  invoicesPath: string;
  buildInvoiceDetailPath: (id: string) => string;
  onSelectInvoice: (invoiceId: string) => void;
}

export function ReturnInvoicePicker({
  branchId,
  invoicesPath,
  buildInvoiceDetailPath,
  onSelectInvoice,
}: ReturnInvoicePickerProps) {
  const normalizedBranchId = branchId.trim();
  const invoicesQuery = useSalesInvoicesQuery(
    { branch_id: normalizedBranchId || undefined, page: 1, page_size: 25 },
    { enabled: Boolean(normalizedBranchId) }
  );

  if (!normalizedBranchId) {
    return (
      <EmptyState
        title="No active branch selected"
        description="Select your BranchLocal terminal branch to pick an invoice for return."
      />
    );
  }

  if (invoicesQuery.isPending) {
    return (
      <div
        role="status"
        aria-busy="true"
        aria-label="Loading branch invoices"
        className="flex flex-col gap-2"
      >
        {PICKER_SKELETON_ROWS.map((row) => (
          <Skeleton key={row} className="h-9 w-full" />
        ))}
      </div>
    );
  }

  if (invoicesQuery.isError) {
    return (
      <Alert variant="danger" title="Could not load branch invoices">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <span>
            {formatSalesReturnQueryError(
              invoicesQuery.error,
              'Unable to load invoices for the active branch.'
            )}
          </span>
          <Button
            variant="secondary"
            onClick={() => void invoicesQuery.refetch()}
          >
            Retry
          </Button>
        </div>
      </Alert>
    );
  }

  const invoices = invoicesQuery.data?.items ?? [];
  if (invoices.length === 0) {
    return (
      <EmptyState
        title="No invoices found for this branch"
        description="Complete a sale at this branch first or browse all sales invoices."
        action={
          <Link
            to={invoicesPath}
            className="text-primary text-body font-semibold hover:underline"
          >
            View sales invoices
          </Link>
        }
      />
    );
  }

  return (
    <div className="flex flex-col gap-3">
      <p className="text-body-sm text-text-secondary">
        Select an issued invoice from the active branch to start a return.
      </p>
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>Invoice No</TableHead>
            <TableHead>Issued At</TableHead>
            <TableHead>Payment Status</TableHead>
            <TableHead numeric>Grand Total</TableHead>
            <TableHead numeric>Refunded</TableHead>
            <TableHead numeric>Action</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {invoices.map((invoice) => (
            <ReturnInvoicePickerRow
              key={invoice.invoice_id}
              invoice={invoice}
              buildInvoiceDetailPath={buildInvoiceDetailPath}
              onSelectInvoice={onSelectInvoice}
            />
          ))}
        </TableBody>
      </Table>
    </div>
  );
}
