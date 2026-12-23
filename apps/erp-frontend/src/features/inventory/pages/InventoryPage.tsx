import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { Button } from '../../../components/ui/Button';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Select } from '../../../components/ui/Select';
import { Skeleton } from '../../../components/ui/Skeleton';
import { useAuth } from '../../../hooks/useAuth';
import { isInventoryStockStatusFilter } from '../api/inventoryApi';
import {
  INVENTORY_TAB_ADJUST,
  INVENTORY_TAB_BATCH_AUDIT,
  INVENTORY_TAB_LEDGER,
  INVENTORY_TAB_LOCATIONS,
  INVENTORY_TAB_STOCK,
  InventoryBranchWorkspace,
} from '../components/InventoryBranchWorkspace';
import { useInventoryBranchState } from '../hooks/useInventoryBranchState';

/**
 * Streamlined Inventory workspace with 2 daily tabs (`Stock & Batches`,
 * `Adjust Stock`) and full deep-link support for `?tab=batches|locations|ledger`.
 */
function resolveInventoryTabParam(raw: string | null): string | null {
  const normalized = raw?.trim().toLowerCase() ?? '';
  if (!normalized) {
    return null;
  }
  switch (normalized) {
    case 'balances':
    case 'stock & batches':
    case 'stock balances & batches':
      return INVENTORY_TAB_STOCK;
    case 'batches':
    case 'batch-audit':
    case 'batch audit':
      return INVENTORY_TAB_BATCH_AUDIT;
    case 'locations':
    case 'storage locations':
      return INVENTORY_TAB_LOCATIONS;
    case 'adjust':
    case 'adjustments':
    case 'adjust stock':
    case 'stock adjustments & opening balance':
      return INVENTORY_TAB_ADJUST;
    case 'ledger':
    case 'inventory ledger history':
      return INVENTORY_TAB_LEDGER;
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
    urlTab === INVENTORY_TAB_ADJUST && !branchState.canWriteAdjustments
      ? null
      : urlTab;
  const urlKey = `${urlTab ?? ''}|${urlStockStatus}|${urlSearch}`;
  const defaultTab = safeUrlTab ?? INVENTORY_TAB_STOCK;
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
        eyebrow="Stock & Catalog"
        title="Stock"
        description="Check current quantities, expiry dates, and update stock counts for the selected branch."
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
