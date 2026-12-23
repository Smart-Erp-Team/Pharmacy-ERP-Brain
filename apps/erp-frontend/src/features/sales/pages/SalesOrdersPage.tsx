import { useMemo, useState } from 'react';
import { Alert } from '../../../components/ui/Alert';
import { PageHeading } from '../../../components/ui/PageHeading';
import { canWriteSalesOrders } from '../../../lib/auth/permissions';
import { formatFallbackEntityLabel } from '../../../lib/formatters/copyHelpers';
import {
  useHistoryBranchLabels,
  useSalesBranches,
} from '../hooks/useSalesBranches';
import { OrdersHistoryPanel } from '../components/orders/OrdersHistoryPanel';
import { QuickPosWorkspace } from '../components/orders/QuickPosWorkspace';
import { buildBranchLookup } from '../schemas/salesOrderSchema';

export interface SalesOrdersPageProps {
  ordersPath: string;
  buildOrderDetailPath: (id: string) => string;
  buildInvoiceDetailPath: (id: string) => string;
}

export function SalesOrdersPage({
  buildOrderDetailPath,
  buildInvoiceDetailPath,
}: SalesOrdersPageProps) {
  const [historyBranchIds, setHistoryBranchIds] = useState<
    readonly { branch_id: string }[]
  >([]);

  const {
    access: { currentUser, runtime, scopes, canRead, writeBranchId },
    branches,
    directoryReady,
    showBranchFilter,
    initialBranch: historyInitialBranchId,
    all,
  } = useSalesBranches();
  const canWrite = canWriteSalesOrders(runtime, scopes);
  const branchLookup = useMemo(() => buildBranchLookup(branches), [branches]);
  const branchNameById = useHistoryBranchLabels(
    branchLookup.nameById,
    directoryReady,
    historyBranchIds
  );
  const posBranchId = writeBranchId;
  const isPosBranchActive =
    !directoryReady ||
    branchLookup.active.some((branch) => branch.branch_id === posBranchId);
  const posBranchLabel = posBranchId
    ? (branchLookup.nameById.get(posBranchId) ??
      formatFallbackEntityLabel('branch', posBranchId).label)
    : 'Selected branch';

  if (!canRead) {
    return (
      <div className="flex flex-col gap-6">
        <PageHeading
          eyebrow="Sales"
          title="POS"
          description="Ring up customer sales and manage held orders."
        />
        <Alert variant="danger" title="Access restricted">
          You do not have permission to view sales orders.
        </Alert>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Sales"
        title={canWrite ? 'POS' : 'Sales Orders'}
        description={
          canWrite
            ? `${posBranchLabel} — scan or search medicines to ring up a sale.`
            : 'Review order history across authorized branches.'
        }
      />

      {canWrite && currentUser ? (
        <QuickPosWorkspace
          key={`${currentUser.user_id}:${posBranchId}`}
          userId={currentUser.user_id}
          organizationId={currentUser.organization_id}
          branchId={posBranchId}
          isBranchActive={isPosBranchActive}
          buildInvoiceDetailPath={buildInvoiceDetailPath}
        />
      ) : (
        <>
          <Alert variant="info" title="View-only mode">
            {runtime === 'Cloud'
              ? 'View-only in Central Office. Create sales and returns from a Branch Terminal.'
              : 'Your role has view-only access to sales orders.'}
          </Alert>
          <OrdersHistoryPanel
            key={JSON.stringify([
              historyInitialBranchId,
              all,
              currentUser?.branch_ids,
            ])}
            initialBranchId={historyInitialBranchId}
            showBranchFilter={showBranchFilter}
            branchOptions={branchLookup.filterOptions.filter(
              (option) => all || option.value
            )}
            branchNameById={branchNameById}
            buildOrderDetailPath={buildOrderDetailPath}
            onVisibleRowsChange={setHistoryBranchIds}
          />
        </>
      )}
    </div>
  );
}
