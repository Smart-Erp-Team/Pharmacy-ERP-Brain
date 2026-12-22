import { ErrorAlert } from '../../../../components/ui/ErrorAlert';
import { getServerSupportTraceId } from '../../../../lib/api/errorFormatting';
import { Input } from '../../../../components/ui/Input';
import { Toggle } from '../../../../components/ui/Toggle';
import { Link } from 'react-router-dom';
import { EmptyState } from '../../../../components/ui/EmptyState';
import { Pagination } from '../../../../components/ui/Pagination';
import { Skeleton } from '../../../../components/ui/Skeleton';
import { hasNextNumberedPage } from '../../../../lib/api/pagination';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import { useReturnInvoicePicker } from '../../hooks/useSalesInvoicesFilters';
import { formatSalesReturnQueryError } from '../../schemas/salesReturnErrorMapper';
import { ReturnInvoicePickerTable } from './ReturnInvoicePickerTable';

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
  const {
    search,
    setSearch,
    recent,
    setRecent,
    fromDate,
    page,
    setPage,
    invoicesQuery,
    busy,
  } = useReturnInvoicePicker(normalizedBranchId);
  const showSkeleton = useDelayedLoading(invoicesQuery.isPending);
  const isUpdating = useDelayedLoading(invoicesQuery.isPlaceholderData);
  if (!normalizedBranchId) {
    return (
      <EmptyState
        title="No active branch selected"
        description="Select your BranchLocal terminal branch to pick an invoice for return."
      />
    );
  }
  const pageData = invoicesQuery.data;
  const invoices = pageData?.items ?? [];
  const hasNextPage = hasNextNumberedPage(pageData);
  return (
    <section aria-label="Branch invoices" className="flex flex-col gap-3">
      <div className="flex flex-wrap items-end gap-4">
        <Input
          clearable
          data-primary-search="true"
          onClear={() => setSearch('')}
          label="Invoice number"
          type="search"
          maxLength={40}
          value={search}
          onChange={(event) => setSearch(event.target.value)}
          placeholder="Search by invoice number..."
        />
        <Toggle
          label="Last 14 days (returnable window)"
          checked={recent}
          onChange={setRecent}
          description="Estimated using Cairo time. Turn off to see older invoices."
        />
      </div>
      {invoicesQuery.isPending ? (
        showSkeleton ? (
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
        ) : (
          <div aria-busy="true" className="min-h-28" />
        )
      ) : invoicesQuery.isError ? (
        <ErrorAlert
          title="Could not load branch invoices"
          error={{
            message: formatSalesReturnQueryError(
              invoicesQuery.error,
              'Unable to load invoices for the active branch.'
            ),
            supportRef: getServerSupportTraceId(invoicesQuery.error),
          }}
          onRetry={() => void invoicesQuery.refetch()}
        />
      ) : invoices.length === 0 && page === 1 ? (
        <EmptyState
          title="No invoices found for this branch"
          description="Try another invoice number, turn off the date filter or browse all sales invoices."
          action={
            <Link
              to={invoicesPath}
              className="text-primary text-body font-semibold hover:underline"
            >
              View sales invoices
            </Link>
          }
        />
      ) : (
        <>
          <ReturnInvoicePickerTable
            disabled={busy}
            fromDate={fromDate}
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
          {pageData && (page > 1 || hasNextPage) && (
            <Pagination
              page={page}
              pageSize={pageData.page_size}
              itemCount={pageData.total_count}
              hasNextPage={hasNextPage}
              isDisabled={busy}
              onPageChange={setPage}
            />
          )}
        </>
      )}
    </section>
  );
}
