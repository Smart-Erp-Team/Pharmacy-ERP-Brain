import { useHistoryBranchLabels } from '../hooks/useSalesBranches';
import { Alert } from '../../../components/ui/Alert';
import { Card } from '../../../components/ui/Card';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import {
  DEFAULT_PAGE_SIZE,
  hasNextNumberedPage,
} from '../../../lib/api/pagination';
import { isPaymentStatus } from '../../../lib/api/salesNormalizers';
import { InvoicesFilterBar } from '../components/invoices/InvoicesFilterBar';
import { SalesInvoicesHeader } from '../components/invoices/SalesInvoicesHeader';
import { SalesInvoicesSummaryBar } from '../components/invoices/SalesInvoicesSummaryBar';
import { SalesInvoicesTable } from '../components/invoices/SalesInvoicesTable';
import { describeInvoicesQueryError } from '../components/invoices/invoiceFormatters';
import { useSalesInvoicesQuery } from '../hooks/useSalesInvoices';
import { useSalesInvoicesFilters } from '../hooks/useSalesInvoicesFilters';

export interface SalesInvoicesPageProps {
  invoicesPath: string;
  buildInvoiceDetailPath: (id: string) => string;
  returnsPath: string;
}

export function SalesInvoicesPage({
  buildInvoiceDetailPath,
  returnsPath,
}: SalesInvoicesPageProps) {
  const {
    access: { runtime, canRead },
    directoryReady,
    filters,
    showBranchFilter,
    activeDatePreset,
    applyDatePreset,
    page,
    setPage,
    branchNameById,
    branchOptions,
    hasActiveFilters,
    queryParams,
    summaryParams,
    updateFilter,
    handleClearFilters,
  } = useSalesInvoicesFilters();

  const invoicesQuery = useSalesInvoicesQuery(queryParams, {
    enabled: canRead,
  });
  const labels = useHistoryBranchLabels(
    branchNameById,
    directoryReady,
    invoicesQuery.data?.items
  );
  const showSkeleton = useDelayedLoading(invoicesQuery.isPending);
  const isUpdating = useDelayedLoading(invoicesQuery.isPlaceholderData);

  if (!canRead) {
    return (
      <Alert variant="danger" title="Access denied">
        You do not have permission to view sales invoices.
      </Alert>
    );
  }

  const pageData = invoicesQuery.data;
  const invoicesError = describeInvoicesQueryError(
    invoicesQuery.isError,
    invoicesQuery.error
  );

  return (
    <div className="flex flex-col gap-6">
      <SalesInvoicesHeader runtime={runtime} returnsPath={returnsPath} />
      <SalesInvoicesSummaryBar params={summaryParams} enabled={canRead} />
      <Card>
        <InvoicesFilterBar
          {...filters}
          activeDatePreset={activeDatePreset}
          showBranchFilter={showBranchFilter}
          branchOptions={branchOptions}
          hasActiveFilters={hasActiveFilters}
          onInvoiceNoChange={(v) => updateFilter('invoiceNo', v)}
          onBranchChange={(v) => updateFilter('branchId', v)}
          onPaymentStatusChange={(v) =>
            updateFilter('paymentStatus', isPaymentStatus(v) ? v : '')
          }
          onFromDateChange={(v) => updateFilter('fromDate', v)}
          onToDateChange={(v) => updateFilter('toDate', v)}
          onDatePresetSelect={applyDatePreset}
          onClearFilters={handleClearFilters}
        />
        <SalesInvoicesTable
          invoices={pageData?.items ?? []}
          branchNameById={labels}
          isLoading={invoicesQuery.isPending}
          showSkeleton={showSkeleton}
          isUpdating={isUpdating}
          isPaginationDisabled={invoicesQuery.isPlaceholderData}
          supportRef={invoicesError?.supportRef}
          errorTitle={invoicesError?.title}
          isRetryable={invoicesError?.isRetryable}
          errorMessage={invoicesError?.message ?? null}
          hasActiveFilters={hasActiveFilters}
          page={page}
          pageSize={pageData?.page_size ?? DEFAULT_PAGE_SIZE}
          totalCount={pageData?.total_count ?? null}
          hasNextPage={hasNextNumberedPage(pageData)}
          buildInvoiceDetailPath={buildInvoiceDetailPath}
          onPageChange={setPage}
          onRetry={() => void invoicesQuery.refetch()}
          onClearFilters={handleClearFilters}
        />
      </Card>
    </div>
  );
}
