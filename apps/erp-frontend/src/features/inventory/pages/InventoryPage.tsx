import { useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { PageHeading } from '../../../components/ui/PageHeading';
import { isInventoryStockStatusFilter } from '../api/inventoryApi';
import { InventoryBranchBar } from '../components/InventoryBranchBar';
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
  const branchState = useInventoryBranchState();
  const [searchParams] = useSearchParams();
  const rawStockStatus = searchParams.get('stock_status');
  const urlStockStatus = isInventoryStockStatusFilter(rawStockStatus)
    ? rawStockStatus
    : '';
  const urlTab = resolveInventoryTabParam(searchParams.get('tab'));
  const urlSearch = searchParams.get('search')?.trim() ?? '';
  const urlKey = `${urlTab ?? ''}|${urlStockStatus}|${urlSearch}`;
  const defaultTab =
    urlTab ??
    (urlStockStatus || urlSearch
      ? 'Stock Balances & Batches'
      : 'Stock Balances & Batches');
  const [tabSelection, setTabSelection] = useState<{
    urlKey: string;
    tab: string;
  }>({ urlKey, tab: defaultTab });
  const activeTab =
    tabSelection.urlKey === urlKey ? tabSelection.tab : defaultTab;
  const setActiveTab = (tab: string) => setTabSelection({ urlKey, tab });

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Catalog & Inventory"
        title="Inventory"
        description="Stock balances, FEFO batches, storage locations, adjustments, and ledger history for the selected branch."
      />

      <InventoryBranchBar
        branchId={branchState.branchId}
        branchOptions={branchState.branchOptions}
        isLoading={branchState.isBranchesLoading}
        error={branchState.branchesError}
        supportRef={branchState.branchesSupportRef}
        onSelectBranch={branchState.onSelectBranch}
        onRetry={branchState.onRetryBranches}
      />

      <InventoryBranchWorkspace
        key={branchState.branchId}
        branchState={branchState}
        activeTab={activeTab}
        onTabChange={setActiveTab}
      />
    </div>
  );
}
