import { useState } from 'react';
import { Plus } from 'lucide-react';
import { useSearchParams } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { Card } from '../../../components/ui/Card';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Tabs } from '../../../components/ui/Tabs';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import {
  DEFAULT_PAGE_SIZE,
  hasNextNumberedPage,
} from '../../../lib/api/pagination';
import { isPaymentStatus } from '../../../lib/api/salesNormalizers';
import {
  canCreateSalesReturn,
  canWriteSalesOrders,
} from '../../../lib/auth/permissions';
import { InvoicesFilterBar } from '../components/invoices/InvoicesFilterBar';
import { SalesInvoicePrintPortal } from '../components/invoices/SalesInvoicePrintPortal';
import { SalesInvoicesSummaryBar } from '../components/invoices/SalesInvoicesSummaryBar';
import { SalesInvoicesTable } from '../components/invoices/SalesInvoicesTable';
import {
  describeInvoicesQueryError,
  resolveBranchLabel,
} from '../components/invoices/invoiceFormatters';
import { SalesHubHeldTab } from '../components/orders/SalesHubHeldTab';
import { CreateSalesReturnSection } from '../components/returns/CreateSalesReturnSection';
import { SalesReturnsHistoryCard } from '../components/returns/SalesReturnsHistoryCard';
import { useHistoryBranchLabels } from '../hooks/useSalesBranches';
import { useReturnWindowStart } from '../hooks/useSalesBusinessDate';
import { useSalesInvoicesQuery } from '../hooks/useSalesInvoices';
import { useSalesInvoicesFilters } from '../hooks/useSalesInvoicesFilters';

export type SalesHubTabKey = 'completed' | 'held' | 'returns';

const TAB_LABELS: Record<SalesHubTabKey, string> = {
  completed: 'Completed Sales',
  held: 'Held & Cancelled',
  returns: 'Returns & Refunds',
};

const TAB_LIST = [
  TAB_LABELS.completed,
  TAB_LABELS.held,
  TAB_LABELS.returns,
] as const;

function parseTabParam(
  raw: string | null,
  fallback: SalesHubTabKey
): SalesHubTabKey {
  if (raw === 'completed' || raw === 'held' || raw === 'returns') {
    return raw;
  }
  return fallback;
}

export interface SalesHubPageProps {
  defaultTab?: SalesHubTabKey;
  ordersPath: string;
  invoicesPath: string;
  returnsPath: string;
  buildOrderDetailPath: (id: string) => string;
  buildInvoiceDetailPath: (id: string) => string;
  buildReturnDetailPath: (id: string) => string;
}

export function SalesHubPage({
  defaultTab = 'completed',
  ordersPath,
  invoicesPath,
  buildOrderDetailPath,
  buildInvoiceDetailPath,
  buildReturnDetailPath,
}: SalesHubPageProps) {
  const [searchParams, setSearchParams] = useSearchParams();
  const [manualCreateOpen, setManualCreateOpen] = useState(false);
  const [printTarget, setPrintTarget] = useState<{
    id: string;
    branchLabel: string;
  } | null>(null);

  const invoiceFilters = useSalesInvoicesFilters();
  const {
    access: { runtime, scopes, canRead, writeBranchId },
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

  const urlInvoiceId = searchParams.get('invoiceId')?.trim() ?? '';
  const activeTab = urlInvoiceId
    ? 'returns'
    : parseTabParam(searchParams.get('tab'), defaultTab);
  const canCreateReturn = canCreateSalesReturn(runtime, scopes);
  const canResumeInPos = canWriteSalesOrders(runtime, scopes);
  const isCreateOpen =
    canCreateReturn && (Boolean(urlInvoiceId) || manualCreateOpen);

  const invoicesQuery = useSalesInvoicesQuery(queryParams, {
    enabled: canRead && activeTab === 'completed',
  });
  const returnWindowStart = useReturnWindowStart(
    writeBranchId,
    canCreateReturn && Boolean(writeBranchId) && activeTab === 'completed'
  );
  const labels = useHistoryBranchLabels(
    branchNameById,
    directoryReady,
    invoicesQuery.data?.items
  );
  const showSkeleton = useDelayedLoading(invoicesQuery.isPending);
  const isUpdating = useDelayedLoading(invoicesQuery.isPlaceholderData);

  const switchTab = (tab: SalesHubTabKey) => {
    setSearchParams(
      (prev) => {
        const next = new URLSearchParams(prev);
        next.set('tab', tab);
        if (tab !== 'returns') next.delete('invoiceId');
        return next;
      },
      { replace: true }
    );
  };

  const openReturnForInvoice = (invoiceId: string) => {
    setSearchParams(
      (prev) => {
        const next = new URLSearchParams(prev);
        next.set('tab', 'returns');
        next.set('invoiceId', invoiceId);
        return next;
      },
      { replace: true }
    );
    setManualCreateOpen(true);
  };

  const clearInvoiceIdPreservingTab = () => {
    setSearchParams(
      (prev) => {
        const next = new URLSearchParams(prev);
        next.delete('invoiceId');
        next.set('tab', 'returns');
        return next;
      },
      { replace: true }
    );
  };

  if (!canRead) {
    return (
      <div className="flex flex-col gap-6">
        <PageHeading
          eyebrow="Sales"
          title="Sales & Returns"
          description="Review completed sales, held orders, and customer returns."
        />
        <Alert variant="danger" title="Access restricted">
          You do not have permission to view sales records.
        </Alert>
      </div>
    );
  }

  const pageData = invoicesQuery.data;
  const invoicesError = describeInvoicesQueryError(
    invoicesQuery.isError,
    invoicesQuery.error
  );

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Sales"
        title="Sales & Returns"
        description="Review completed sales, resume held orders, and process customer returns."
        actions={
          activeTab === 'returns' && canCreateReturn && !isCreateOpen ? (
            <Button
              variant="primary"
              leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
              onClick={() => setManualCreateOpen(true)}
            >
              New return
            </Button>
          ) : undefined
        }
      />

      {runtime === 'Cloud' ? (
        <Alert variant="info" title="View-only mode">
          View-only in Central Office. Create sales and returns from a Branch
          Terminal.
        </Alert>
      ) : null}

      <div>
        <Tabs
          labels={TAB_LIST}
          activeLabel={TAB_LABELS[activeTab]}
          onChange={(label) => {
            if (label === TAB_LABELS.held) switchTab('held');
            else if (label === TAB_LABELS.returns) switchTab('returns');
            else switchTab('completed');
          }}
        />
      </div>

      {activeTab === 'completed' ? (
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
              getReturnDisabledReason={(invoice) => {
                if (invoice.payment_status === 'REFUNDED') {
                  return 'Already fully refunded';
                }
                if (runtime === 'Cloud') {
                  return 'View-only in Central Office';
                }
                if (!canCreateReturn) {
                  return 'Requires return permission';
                }
                if (!writeBranchId || invoice.branch_id !== writeBranchId) {
                  return 'Only available on this branch terminal';
                }
                if (
                  Date.parse(invoice.issued_at) < Date.parse(returnWindowStart)
                ) {
                  return 'Outside 14-day return window';
                }
                return null;
              }}
              onPrintInvoice={(invoice) =>
                setPrintTarget({
                  id: invoice.invoice_id,
                  branchLabel: resolveBranchLabel(invoice.branch_id, labels),
                })
              }
              onReturnInvoice={(invoice) =>
                openReturnForInvoice(invoice.invoice_id)
              }
              onPageChange={setPage}
              onRetry={() => void invoicesQuery.refetch()}
              onClearFilters={handleClearFilters}
            />
          </Card>
          <SalesInvoicePrintPortal
            invoiceId={printTarget?.id ?? null}
            branchLabel={printTarget?.branchLabel ?? ''}
            onDone={() => setPrintTarget(null)}
          />
        </>
      ) : activeTab === 'held' ? (
        <SalesHubHeldTab
          branchId={filters.branchId || writeBranchId}
          branchNameById={labels}
          canResumeInPos={canResumeInPos}
          isCloudViewOnly={runtime === 'Cloud'}
          ordersPath={ordersPath}
          invoicesPath={invoicesPath}
          buildOrderDetailPath={buildOrderDetailPath}
        />
      ) : (
        <>
          {isCreateOpen ? (
            <CreateSalesReturnSection
              selectedInvoiceId={urlInvoiceId}
              activeBranchId={writeBranchId}
              invoicesPath={invoicesPath}
              buildReturnDetailPath={buildReturnDetailPath}
              buildInvoiceDetailPath={buildInvoiceDetailPath}
              onSelectInvoice={openReturnForInvoice}
              onClearInvoice={() => {
                if (urlInvoiceId) clearInvoiceIdPreservingTab();
                setManualCreateOpen(true);
              }}
              onClose={() => {
                setManualCreateOpen(false);
                if (urlInvoiceId) clearInvoiceIdPreservingTab();
              }}
            />
          ) : null}
          <SalesReturnsHistoryCard
            key={writeBranchId}
            buildReturnDetailPath={buildReturnDetailPath}
            buildInvoiceDetailPath={buildInvoiceDetailPath}
          />
        </>
      )}
    </div>
  );
}
