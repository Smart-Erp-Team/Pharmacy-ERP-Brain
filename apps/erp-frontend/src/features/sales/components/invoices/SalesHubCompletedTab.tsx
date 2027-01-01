import { Card } from '../../../../components/ui/Card';
import { useDelayedLoading } from '../../../../hooks/useDelayedLoading';
import {
  DEFAULT_PAGE_SIZE,
  hasNextNumberedPage,
} from '../../../../lib/api/pagination';
import { isPaymentStatus } from '../../../../lib/api/salesNormalizers';
import type { NormalizedSalesInvoiceSummary } from '../../../../types/api';
import { useHistoryBranchLabels } from '../../hooks/useSalesBranches';
import { useReturnWindowStart } from '../../hooks/useSalesBusinessDate';
import { useSalesInvoicesQuery } from '../../hooks/useSalesInvoices';
import type { useSalesInvoicesFilters } from '../../hooks/useSalesInvoicesFilters';
import { InvoicesFilterBar } from './InvoicesFilterBar';
import { SalesInvoicesSummaryBar } from './SalesInvoicesSummaryBar';
import { SalesInvoicesTable } from './SalesInvoicesTable';
import { describeInvoicesQueryError } from './invoiceFormatters';

export interface SalesHubCompletedTabProps {
  invoiceFilters: ReturnType<typeof useSalesInvoicesFilters>;
  canCreateReturn: boolean;
  invoicesPath: string;
  buildInvoiceDetailPath: (id: string) => string;
  onReturnInvoice: (invoiceId: string) => void;
}

export function SalesHubCompletedTab({
  invoiceFilters,
  canCreateReturn,
  invoicesPath,
  buildInvoiceDetailPath,
  onReturnInvoice,
}: SalesHubCompletedTabProps) {
  const {
    access: { runtime, canRead, writeBranchId },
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
  } = invoiceFilters;

  const invoicesQuery = useSalesInvoicesQuery(queryParams, {
    enabled: canRead,
  });
  const returnWindowStart = useReturnWindowStart(
    writeBranchId,
    canCreateReturn && Boolean(writeBranchId)
  );
  const labels = useHistoryBranchLabels(
    branchNameById,
    directoryReady,
    invoicesQuery.data?.items
  );
  const showSkeleton = useDelayedLoading(invoicesQuery.isPending);
  const isUpdating = useDelayedLoading(invoicesQuery.isPlaceholderData);

  const pageData = invoicesQuery.data;
  const invoicesError = describeInvoicesQueryError(
    invoicesQuery.isError,
    invoicesQuery.error
  );

  const getReturnDisabledReason = (
    invoice: NormalizedSalesInvoiceSummary
  ): string | null => {
    if (invoice.payment_status === 'REFUNDED') return 'Already fully refunded';
    if (runtime === 'Cloud') return 'View-only in Central Office';
    if (!canCreateReturn) return 'Requires return permission';
    if (!writeBranchId || invoice.branch_id !== writeBranchId) {
      return 'Only available on this branch terminal';
    }
    if (Date.parse(invoice.issued_at) < Date.parse(returnWindowStart)) {
      return 'Outside 14-day return window';
    }
    return null;
  };

  return (
    <>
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
          returnToPath={`${invoicesPath}?tab=completed`}
          getReturnDisabledReason={getReturnDisabledReason}
          onReturnInvoice={
            canCreateReturn
              ? (invoice) => onReturnInvoice(invoice.invoice_id)
              : undefined
          }
          onPageChange={setPage}
          onRetry={() => void invoicesQuery.refetch()}
          onClearFilters={handleClearFilters}
        />
      </Card>
    </>
  );
}
