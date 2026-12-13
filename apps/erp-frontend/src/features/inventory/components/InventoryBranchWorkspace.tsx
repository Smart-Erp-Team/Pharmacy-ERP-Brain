import { useState } from 'react';
import { EmptyState } from '../../../components/ui/EmptyState';
import { Tabs } from '../../../components/ui/Tabs';
import type { InventoryTxn } from '../../../types/api';
import type { UseInventoryBranchStateResult } from '../hooks/useInventoryBranchState';
import { LedgerHistoryTab } from './LedgerHistoryTab';
import { StockAdjustmentsTab } from './StockAdjustmentsTab';
import { StockBalancesTab } from './StockBalancesTab';
import { StockOverviewTab } from './StockOverviewTab';
import { StorageLocationsTab } from './StorageLocationsTab';

export interface InventoryBranchWorkspaceProps {
  branchState: UseInventoryBranchStateResult;
  activeTab: string;
  onTabChange: (tab: string) => void;
}

export function InventoryBranchWorkspace({
  branchState,
  activeTab,
  onTabChange,
}: InventoryBranchWorkspaceProps) {
  const [pendingReversalTxn, setPendingReversalTxn] =
    useState<InventoryTxn | null>(null);

  const visibleTabs: string[] = [
    'Stock Overview',
    'Stock Balances & Batches',
    'Storage Locations',
    ...(branchState.canReadLedger
      ? ['Stock Adjustments & Opening Balance', 'Inventory Ledger History']
      : []),
  ];

  const currentTab = visibleTabs.includes(activeTab)
    ? activeTab
    : 'Stock Balances & Batches';

  return (
    <>
      <Tabs
        labels={visibleTabs}
        activeLabel={currentTab}
        onChange={onTabChange}
      />

      {currentTab === 'Stock Overview' && !branchState.branchId ? (
        <EmptyState
          title="Choose a branch"
          description="Select an accessible branch to view its stock."
        />
      ) : currentTab === 'Stock Overview' ? (
        <StockOverviewTab
          branchId={branchState.branchId}
          branchName={branchState.branchName}
          onViewBalances={() => onTabChange('Stock Balances & Batches')}
        />
      ) : currentTab === 'Stock Balances & Batches' ? (
        <StockBalancesTab branchId={branchState.branchId} />
      ) : currentTab === 'Storage Locations' ? (
        <StorageLocationsTab branchId={branchState.branchId} />
      ) : currentTab === 'Stock Adjustments & Opening Balance' &&
        branchState.canReadLedger ? (
        <StockAdjustmentsTab
          branchId={branchState.branchId}
          initialReversalTxn={pendingReversalTxn}
          onClearReversal={() => setPendingReversalTxn(null)}
        />
      ) : currentTab === 'Inventory Ledger History' &&
        branchState.canReadLedger ? (
        <LedgerHistoryTab
          branchId={branchState.branchId}
          onRequestReversal={(txn) => {
            setPendingReversalTxn(txn);
            onTabChange('Stock Adjustments & Opening Balance');
          }}
        />
      ) : null}
    </>
  );
}
