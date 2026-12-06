import { useMemo, useState } from 'react';
import { Alert } from '../../../components/ui/Alert';
import { Card } from '../../../components/ui/Card';
import { useAuth } from '../../../hooks/useAuth';
import { canReadSales } from '../../../lib/auth/permissions';
import {
  DEFAULT_PAGE,
  DEFAULT_PAGE_SIZE,
  hasNextNumberedPage,
} from '../../../lib/api/pagination';
import { isPaymentStatus } from '../../../lib/api/salesNormalizers';
import { useAllBranchesQuery } from '../../branches';
import { InvoicesFilterBar } from '../components/invoices/InvoicesFilterBar';
import { SalesInvoicesHeader } from '../components/invoices/SalesInvoicesHeader';
import { SalesInvoicesTable } from '../components/invoices/SalesInvoicesTable';
import {
  EMPTY_INVOICE_FILTERS,
  buildInvoicesQueryParams,
  hasActiveInvoiceFilters,
  type InvoiceFilterState,
} from '../components/invoices/invoiceFilters';
import {
  buildBranchLabelMap,
  buildBranchOptions,
  formatInvoicesError,
} from '../components/invoices/invoiceFormatters';
import { useSalesInvoicesQuery } from '../hooks/useSalesInvoices';

export interface SalesInvoicesPageProps {
  invoicesPath: string;
  buildInvoiceDetailPath: (id: string) => string;
  returnsPath: string;
}

export function SalesInvoicesPage({
  buildInvoiceDetailPath,
  returnsPath,
}: SalesInvoicesPageProps) {
  const { runtime, scopes, branchScope, activeBranchId } = useAuth();
  const canRead = canReadSales(scopes);
  const showBranchFilter = branchScope === 'ALL';

  const [lastBranchId, setLastBranchId] = useState(activeBranchId);
  const [filters, setFilters] = useState<InvoiceFilterState>(() => ({
    ...EMPTY_INVOICE_FILTERS,
    branchId: showBranchFilter ? (activeBranchId ?? '') : '',
  }));
  const [page, setPage] = useState(DEFAULT_PAGE);

  if (activeBranchId !== lastBranchId) {
    setLastBranchId(activeBranchId);
    if (showBranchFilter) {
      setFilters((prev) => ({ ...prev, branchId: activeBranchId ?? '' }));
    }
    setPage(DEFAULT_PAGE);
  }

  const branchesQuery = useAllBranchesQuery(
    { include_inactive: false },
    { enabled: canRead && showBranchFilter }
  );
  const branchNameById = useMemo(
    () => buildBranchLabelMap(branchesQuery.data ?? []),
    [branchesQuery.data]
  );
  const branchOptions = useMemo(
    () => buildBranchOptions(branchesQuery.data ?? [], branchNameById),
    [branchesQuery.data, branchNameById]
  );

  const effectiveBranchId = showBranchFilter
    ? filters.branchId || undefined
    : activeBranchId || undefined;

  const invoicesQuery = useSalesInvoicesQuery(
    buildInvoicesQueryParams(page, filters, effectiveBranchId),
    { enabled: canRead }
  );

  if (!canRead) {
    return (
      <Alert variant="danger" title="Access denied">
        You do not have permission to view sales invoices.
      </Alert>
    );
  }

  const updateFilter = <K extends keyof InvoiceFilterState>(
    key: K,
    value: InvoiceFilterState[K]
  ) => {
    setFilters((prev) => ({ ...prev, [key]: value }));
    setPage(DEFAULT_PAGE);
  };

  const handleClearFilters = () => {
    setFilters(EMPTY_INVOICE_FILTERS);
    setPage(DEFAULT_PAGE);
  };

  const pageData = invoicesQuery.data;
  const hasActiveFilters = hasActiveInvoiceFilters(filters, showBranchFilter);

  return (
    <div className="flex flex-col gap-6">
      <SalesInvoicesHeader runtime={runtime} returnsPath={returnsPath} />
      <Card>
        <InvoicesFilterBar
          invoiceNo={filters.invoiceNo}
          branchId={filters.branchId}
          paymentStatus={filters.paymentStatus}
          fromDate={filters.fromDate}
          toDate={filters.toDate}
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
          onClearFilters={handleClearFilters}
        />
        <SalesInvoicesTable
          invoices={pageData?.items ?? []}
          branchNameById={branchNameById}
          isLoading={invoicesQuery.isPending}
          errorMessage={formatInvoicesError(
            invoicesQuery.isError,
            invoicesQuery.error
          )}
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
