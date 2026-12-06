import { useMemo, useState } from 'react';
import { Plus } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Tabs } from '../../../components/ui/Tabs';
import { useAuth } from '../../../hooks/useAuth';
import {
  canReadSales,
  canWriteSalesOrders,
} from '../../../lib/auth/permissions';
import { useAllBranchesQuery } from '../../branches';
import { OrdersHistoryPanel } from '../components/orders/OrdersHistoryPanel';
import { PosCartPanel } from '../components/orders/PosCartPanel';
import { buildBranchLookup } from '../schemas/salesOrderSchema';

export interface SalesOrdersPageProps {
  ordersPath: string;
  buildOrderDetailPath: (id: string) => string;
  buildInvoiceDetailPath: (id: string) => string;
}

const HISTORY_TAB = 'Orders History';
const NEW_DRAFT_TAB = 'New Draft / POS Cart';

export function SalesOrdersPage({
  buildOrderDetailPath,
}: SalesOrdersPageProps) {
  const {
    currentUser,
    activeBranchId,
    runtime,
    scopes,
    branchScope,
    branchIds,
  } = useAuth();
  const [selectedTab, setSelectedTab] = useState<string>(HISTORY_TAB);

  const canRead = canReadSales(scopes);
  const canWrite = canWriteSalesOrders(runtime, scopes);
  const branchesQuery = useAllBranchesQuery(
    { include_inactive: false },
    { enabled: canRead }
  );

  const branchLookup = useMemo(
    () => buildBranchLookup(branchesQuery.data ?? []),
    [branchesQuery.data]
  );

  const showBranchFilter = branchScope === 'ALL';
  const historyInitialBranchId = showBranchFilter
    ? (activeBranchId ?? '')
    : (activeBranchId ?? branchIds[0] ?? '');
  const posBranchId =
    activeBranchId ?? branchIds[0] ?? branchLookup.active[0]?.branch_id ?? '';
  const posBranchLabel = posBranchId
    ? (branchLookup.nameById.get(posBranchId) ??
      `Branch ${posBranchId.slice(0, 8)}`)
    : 'Unavailable';
  const activeTab = canWrite ? selectedTab : HISTORY_TAB;

  if (!canRead) {
    return (
      <div className="flex flex-col gap-6">
        <PageHeading
          eyebrow="Operations"
          title="Sales Orders"
          description="Manage POS draft orders and review order history."
        />
        <Alert variant="danger" title="Access denied">
          Your account does not have the required sales:read permission.
        </Alert>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Operations"
        title="Sales Orders"
        description="Browse branch sales order history and compose POS draft orders on BranchLocal terminals."
        actions={
          canWrite && activeTab === HISTORY_TAB ? (
            <Button
              leadingIcon={<Plus className="h-4 w-4" aria-hidden="true" />}
              onClick={() => setSelectedTab(NEW_DRAFT_TAB)}
            >
              New Draft
            </Button>
          ) : undefined
        }
      />

      {!canWrite ? (
        <Alert variant="info" title="Read-only sales orders">
          {runtime === 'Cloud'
            ? 'POS draft creation and order editing are only available on BranchLocal terminals. Cloud mode provides read-only history.'
            : 'Your role has read-only access to sales orders (sales:write is required to create or edit drafts).'}
        </Alert>
      ) : (
        <div>
          <Tabs
            labels={[HISTORY_TAB, NEW_DRAFT_TAB]}
            activeLabel={activeTab}
            onChange={setSelectedTab}
          />
        </div>
      )}

      {activeTab === NEW_DRAFT_TAB && canWrite && currentUser ? (
        <PosCartPanel
          key={`${currentUser.user_id}:${posBranchId}`}
          userId={currentUser.user_id}
          branchId={posBranchId}
          branchLabel={posBranchLabel}
          buildOrderDetailPath={buildOrderDetailPath}
        />
      ) : (
        <OrdersHistoryPanel
          key={historyInitialBranchId || 'all-branches'}
          initialBranchId={historyInitialBranchId}
          showBranchFilter={showBranchFilter}
          branchOptions={branchLookup.filterOptions}
          branchNameById={branchLookup.nameById}
          buildOrderDetailPath={buildOrderDetailPath}
          onStartNewDraft={
            canWrite ? () => setSelectedTab(NEW_DRAFT_TAB) : undefined
          }
        />
      )}
    </div>
  );
}
