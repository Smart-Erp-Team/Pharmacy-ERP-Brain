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
export function InventoryPage() {
  const branchState = useInventoryBranchState();
  const [searchParams] = useSearchParams();
  const rawStockStatus = searchParams.get('stock_status');
  const urlStockStatus = isInventoryStockStatusFilter(rawStockStatus)
    ? rawStockStatus
    : '';
  const [prevUrlStockStatus, setPrevUrlStockStatus] = useState(urlStockStatus);
  const [activeTab, setActiveTab] = useState<string>(
    'Stock Balances & Batches'
  );

  if (urlStockStatus !== prevUrlStockStatus) {
    setPrevUrlStockStatus(urlStockStatus);
    if (urlStockStatus) {
      setActiveTab('Stock Balances & Batches');
    }
  }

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
