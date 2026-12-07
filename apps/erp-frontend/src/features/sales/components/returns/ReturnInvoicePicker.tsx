import { useState } from 'react';
import { Link } from 'react-router-dom';
import { Alert } from '../../../../components/ui/Alert';
import { Button } from '../../../../components/ui/Button';
import { EmptyState } from '../../../../components/ui/EmptyState';
import { Pagination } from '../../../../components/ui/Pagination';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { UpdatingSurface } from '../../../../components/ui/UpdatingSurface';
import {
  Table,
  TableBody,
  TableHead,
  TableHeader,
  TableRow,
} from '../../../../components/ui/Table';
import {
  DEFAULT_PAGE_SIZE,
  hasNextNumberedPage,
} from '../../../../lib/api/pagination';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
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
  const [page, setPage] = useState(1);
  const invoicesQuery = useSalesInvoicesQuery(
    {
      branch_id: normalizedBranchId || undefined,
      page,
      page_size: DEFAULT_PAGE_SIZE,
    },
    { enabled: Boolean(normalizedBranchId) }
  );
  const isUpdating = useDelayedLoading(invoicesQuery.isPlaceholderData);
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
    const message = formatSalesReturnQueryError(
      invoicesQuery.error,
      'Unable to load invoices for the active branch.'
    );
    return (
      <Alert variant="danger" title="Could not load branch invoices">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <span>{message}</span>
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
  const pageData = invoicesQuery.data;
  const invoices = pageData.items;
  const hasNextPage = hasNextNumberedPage(pageData);
  if (invoices.length === 0 && page === 1) {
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
    <section aria-label="Branch invoices" className="flex flex-col gap-3">
      <UpdatingSurface isUpdating={isUpdating}>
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
      </UpdatingSurface>
      {invoices.length === 0 && <p>No invoices on this page.</p>}
      {(page > 1 || hasNextPage) && (
        <Pagination
          page={page}
          pageSize={pageData.page_size}
          itemCount={pageData.total_count}
          hasNextPage={hasNextPage}
          isDisabled={invoicesQuery.isPlaceholderData}
          onPageChange={setPage}
        />
      )}
    </section>
  );
}
