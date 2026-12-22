import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Select } from '../../../components/ui/Select';
import { Skeleton } from '../../../components/ui/Skeleton';
import { useAuth } from '../../../hooks/useAuth';
import { isInventoryStockStatusFilter } from '../api/inventoryApi';
import { InventoryBranchWorkspace } from '../components/InventoryBranchWorkspace';
import { useInventoryBranchState } from '../hooks/useInventoryBranchState';

/**
 * Inventory (Stage 1, Contract-First): balances & FEFO batches,
 * storage locations, BranchLocal atomic adjustments & opening balances, and
 * append-only ledger history.
 */
function resolveInventoryTabParam(raw: string | null): string | null {
  const normalized = raw?.trim().toLowerCase() ?? '';
  if (!normalized) {
    return null;
  }
  switch (normalized) {
    case 'overview':
    case 'stock overview':
      return 'Stock Overview';
    case 'balances':
    case 'stock balances & batches':
      return 'Stock Balances & Batches';
    case 'batches':
    case 'batch-audit':
    case 'batch audit':
      return 'Batch Audit';
    case 'locations':
    case 'storage locations':
      return 'Storage Locations';
    case 'adjustments':
    case 'stock adjustments & opening balance':
      return 'Stock Adjustments & Opening Balance';
    case 'ledger':
    case 'inventory ledger history':
      return 'Inventory Ledger History';
    default:
      return null;
  }
}

export function InventoryPage() {
  const { runtime } = useAuth();
  const branchState = useInventoryBranchState();
  const [searchParams] = useSearchParams();
  const rawStockStatus = searchParams.get('stock_status');
  const urlStockStatus = isInventoryStockStatusFilter(rawStockStatus)
    ? rawStockStatus
    : '';
  const urlTab = resolveInventoryTabParam(searchParams.get('tab'));
  const urlSearch = searchParams.get('search')?.trim() ?? '';
  const safeUrlTab =
    urlTab === 'Stock Adjustments & Opening Balance' &&
    !branchState.canWriteAdjustments
      ? null
      : urlTab;
  const urlKey = `${urlTab ?? ''}|${urlStockStatus}|${urlSearch}`;
  const defaultTab = safeUrlTab ?? 'Stock Balances & Batches';
  const [tabSelection, setTabSelection] = useState<{
    urlKey: string;
    tab: string;
  }>({ urlKey, tab: defaultTab });
  const activeTab =
    tabSelection.urlKey === urlKey ? tabSelection.tab : defaultTab;
  const setActiveTab = (tab: string) => setTabSelection({ urlKey, tab });
  const hideRedundantBranchSelect =
    runtime === 'BranchLocal' && branchState.branchOptions.length <= 1;

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Catalog & Inventory"
        title="Inventory"
        description="Stock balances, FEFO batches, storage locations, adjustments, and ledger history for the selected branch."
        actions={
          hideRedundantBranchSelect ? undefined : branchState.isBranchesLoading ? (
            <div className="w-64">
              <Skeleton className="h-9 w-full" />
            </div>
          ) : branchState.branchOptions.length > 0 ? (
            <div className="w-64">
              <Select
                label="Branch"
                aria-label="Branch"
                value={branchState.branchId}
                options={branchState.branchOptions}
                onChange={(event) =>
                  branchState.onSelectBranch(event.target.value)
                }
              />
            </div>
          ) : undefined
        }
      />

      {branchState.branchesError ? (
        <div className="flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between">
          <Alert
            variant="danger"
            title="Could not load branches"
            supportRef={branchState.branchesSupportRef}
            className="flex-1"
          >
            {branchState.branchesError}
          </Alert>
          <Button variant="secondary" onClick={branchState.onRetryBranches}>
            Retry
          </Button>
        </div>
      ) : null}

      {!branchState.isBranchesLoading &&
      !branchState.branchesError &&
      branchState.branchOptions.length === 0 ? (
        <Alert variant="warning" title="No branches available">
          No active branches are assigned to your account. Contact an
          administrator to configure branch access.
        </Alert>
      ) : null}

      <InventoryBranchWorkspace
        key={branchState.branchId}
        branchState={branchState}
        activeTab={activeTab}
        onTabChange={setActiveTab}
      />
    </div>
  );
}
