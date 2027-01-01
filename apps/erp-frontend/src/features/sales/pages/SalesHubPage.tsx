import { Plus } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Tabs } from '../../../components/ui/Tabs';
import {
  canCreateSalesReturn,
  canWriteSalesOrders,
} from '../../../lib/auth/permissions';
import { SalesHubCompletedTab } from '../components/invoices/SalesHubCompletedTab';
import { SalesHubHeldTab } from '../components/orders/SalesHubHeldTab';
import { CreateSalesReturnSection } from '../components/returns/CreateSalesReturnSection';
import { SalesReturnsHistoryCard } from '../components/returns/SalesReturnsHistoryCard';
import {
  SALES_HUB_TAB_LABELS,
  SALES_HUB_TAB_LIST,
  useSalesHubNavigation,
  type SalesHubTabKey,
} from '../hooks/useSalesHubNavigation';
import { useSalesInvoicesFilters } from '../hooks/useSalesInvoicesFilters';

export type { SalesHubTabKey };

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
  const invoiceFilters = useSalesInvoicesFilters();
  const {
    access: { runtime, scopes, canRead, writeBranchId },
    filters,
    branchNameById,
  } = invoiceFilters;

  const canCreateReturn = canCreateSalesReturn(runtime, scopes);
  const canResumeInPos = canWriteSalesOrders(runtime, scopes);
  const nav = useSalesHubNavigation(defaultTab, canCreateReturn);

  if (!canRead) {
    return (
      <div className="flex flex-col gap-6">
        <PageHeading
          title="Sales & Returns"
          description="Review completed sales, held orders, and customer returns."
        />
        <Alert variant="danger" title="Access restricted">
          You do not have permission to view sales records.
        </Alert>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        title="Sales & Returns"
        description="Review completed sales, resume held orders, and process customer returns."
        actions={
          nav.activeTab === 'returns' &&
          canCreateReturn &&
          !nav.isCreateOpen ? (
            <Button
              variant="primary"
              leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
              onClick={nav.openManualCreate}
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

      <Tabs
        variant="underline"
        labels={SALES_HUB_TAB_LIST}
        activeLabel={SALES_HUB_TAB_LABELS[nav.activeTab]}
        onChange={(label) => {
          if (label === SALES_HUB_TAB_LABELS.held) nav.switchTab('held');
          else if (label === SALES_HUB_TAB_LABELS.returns) {
            nav.switchTab('returns');
          } else nav.switchTab('completed');
        }}
      />

      {nav.activeTab === 'completed' ? (
        <SalesHubCompletedTab
          invoiceFilters={invoiceFilters}
          canCreateReturn={canCreateReturn}
          invoicesPath={invoicesPath}
          buildInvoiceDetailPath={buildInvoiceDetailPath}
          onReturnInvoice={nav.openReturnForInvoice}
        />
      ) : nav.activeTab === 'held' ? (
        <SalesHubHeldTab
          branchId={filters.branchId || writeBranchId}
          branchNameById={branchNameById}
          canResumeInPos={canResumeInPos}
          ordersPath={ordersPath}
          invoicesPath={invoicesPath}
          buildOrderDetailPath={buildOrderDetailPath}
        />
      ) : (
        <>
          {nav.isCreateOpen ? (
            <CreateSalesReturnSection
              selectedInvoiceId={nav.urlInvoiceId}
              activeBranchId={writeBranchId}
              invoicesPath={invoicesPath}
              buildReturnDetailPath={buildReturnDetailPath}
              buildInvoiceDetailPath={buildInvoiceDetailPath}
              onSelectInvoice={nav.openReturnForInvoice}
              onClearInvoice={nav.handleClearInvoice}
              onClose={nav.handleCloseCreate}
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
