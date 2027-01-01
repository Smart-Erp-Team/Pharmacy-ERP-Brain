import { Search } from 'lucide-react';
import { EmptyState } from '../../../../components/ui/EmptyState';
import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import { Input } from '../../../../components/ui/Input';
import { Pagination } from '../../../../components/ui/Pagination';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { TableCardFooter } from '../../../../components/ui/TableCardFooter';
import { TableToolbar } from '../../../../components/ui/TableToolbar';
import { Toggle } from '../../../../components/ui/Toggle';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import { hasNextNumberedPage } from '../../../../lib/api/pagination';
import { useReturnInvoicePicker } from '../../hooks/useSalesInvoicesFilters';
import { describeSalesReturnQueryError } from '../../schemas/salesReturnErrorMapper';
import { ReturnInvoicePickerEmpty } from './ReturnInvoicePickerEmpty';
import { ReturnInvoicePickerTable } from './ReturnInvoicePickerTable';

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
  const picker = useReturnInvoicePicker(normalizedBranchId);
  const { invoicesQuery, busy } = picker;
  const showSkeleton = useDelayedLoading(invoicesQuery.isPending);
  const isUpdating = useDelayedLoading(invoicesQuery.isPlaceholderData);

  if (!normalizedBranchId) {
    return (
      <EmptyState
        title="No active branch selected"
        description="Select your active Branch Terminal to pick an invoice for return."
      />
    );
  }
  const pageData = invoicesQuery.data;
  const invoices = pageData?.items ?? [];
  const hasNextPage = hasNextNumberedPage(pageData);
  const invoicesError = invoicesQuery.isError
    ? describeSalesReturnQueryError(invoicesQuery.error, {
        fallbackTitle: 'Could not load branch invoices',
        fallbackMessage: 'Unable to load invoices for the active branch.',
        resourceLabel: 'sales invoices',
      })
    : null;
  const onRetry = invoicesError?.isRetryable
    ? () => void invoicesQuery.refetch()
    : undefined;

  return (
    <section
      aria-label="Branch invoices"
      className="border-border bg-surface overflow-hidden rounded-lg border"
    >
      <TableToolbar
        search={
          <Input
            clearable
            data-primary-search="true"
            onClear={() => picker.setSearch('')}
            aria-label="Invoice number"
            type="search"
            maxLength={40}
            leadingIcon={<Search className="h-4 w-4" aria-hidden="true" />}
            value={picker.search}
            onChange={(event) => picker.setSearch(event.target.value)}
            placeholder="Search by invoice number..."
          />
        }
        filters={
          <Toggle
            label="Last 14 days (returnable window)"
            checked={picker.recent}
            onChange={picker.setRecent}
            description="Estimated using Cairo time. Turn off to see older invoices."
          />
        }
      />
      {invoicesQuery.isPending ? (
        showSkeleton ? (
          <div
            role="status"
            aria-busy="true"
            aria-label="Loading branch invoices"
            className="flex flex-col gap-2 p-4"
          >
            <Skeleton className="h-9 w-full" />
            <Skeleton className="h-9 w-full" />
          </div>
        ) : (
          <div aria-busy="true" className="min-h-28" />
        )
      ) : invoicesError ? (
        <div className="p-4">
          <ErrorAlert
            title={invoicesError.title}
            error={invoicesError}
            onRetry={onRetry}
          />
        </div>
      ) : invoices.length === 0 && picker.page === 1 ? (
        <ReturnInvoicePickerEmpty
          hasSearch={picker.search.trim().length > 0}
          recent={picker.recent}
          invoicesPath={invoicesPath}
          onClearSearch={() => picker.setSearch('')}
          onShowOlder={() => picker.setRecent(false)}
        />
      ) : (
        <>
          <ReturnInvoicePickerTable
            disabled={busy}
            fromDate={picker.fromDate}
            invoices={invoices}
            isUpdating={isUpdating}
            buildInvoiceDetailPath={buildInvoiceDetailPath}
            onSelectInvoice={onSelectInvoice}
          />
          {invoices.length === 0 && (
            <EmptyState
              title="No invoices on this page"
              description="Use the pagination controls to return to an earlier page."
            />
          )}
          {pageData && (picker.page > 1 || hasNextPage) && (
            <TableCardFooter>
              <Pagination
                page={picker.page}
                pageSize={pageData.page_size}
                itemCount={pageData.total_count}
                hasNextPage={hasNextPage}
                isDisabled={busy}
                onPageChange={picker.setPage}
              />
            </TableCardFooter>
          )}
        </>
      )}
    </section>
  );
}
