import { useEffect, useState } from 'react';
import { EmptyState } from '../../../components/ui/EmptyState';
import { Tabs } from '../../../components/ui/Tabs';
import type { InventoryTxn } from '../../../types/api';
import type { UseInventoryBranchStateResult } from '../hooks/useInventoryBranchState';
import { BatchAuditTab } from './BatchAuditTab';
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

  if (pendingReversalTxn && !branchState.canWriteAdjustments) {
    setPendingReversalTxn(null);
  }

  const requestReversal = (txn: InventoryTxn) => {
    setPendingReversalTxn(txn);
    onTabChange('Stock Adjustments & Opening Balance');
  };

  const handleTabChange = (nextTab: string) => {
    if (
      nextTab !== 'Stock Adjustments & Opening Balance' &&
      pendingReversalTxn
    ) {
      setPendingReversalTxn(null);
    }
    onTabChange(nextTab);
  };

  const visibleTabs: string[] = [
    'Stock Overview',
    'Stock Balances & Batches',
    'Batch Audit',
    'Storage Locations',
    ...(branchState.canWriteAdjustments
      ? ['Stock Adjustments & Opening Balance']
      : []),
    ...(branchState.canReadLedger ? ['Inventory Ledger History'] : []),
  ];

  const currentTab = visibleTabs.includes(activeTab)
    ? activeTab
    : 'Stock Balances & Batches';

  // Keep the fallback selected if a refresh restores a previously hidden tab.
  useEffect(() => {
    if (activeTab !== currentTab) onTabChange(currentTab);
  }, [activeTab, currentTab, onTabChange]);

  const showBranchGate =
    branchState.isBranchesLoading || !branchState.branchId.trim();

  return (
    <>
      <Tabs
        labels={visibleTabs}
        activeLabel={currentTab}
        onChange={handleTabChange}
      />

      {currentTab === 'Stock Overview' && showBranchGate ? (
        <EmptyState
          title="Choose a branch"
          description="Select an accessible branch to view its stock."
        />
      ) : currentTab === 'Stock Overview' ? (
        <StockOverviewTab
          branchId={branchState.branchId}
          branchName={branchState.branchName}
          onViewBalances={() => handleTabChange('Stock Balances & Batches')}
        />
      ) : currentTab === 'Stock Balances & Batches' ? (
        <StockBalancesTab
          branchId={branchState.branchId}
          isBranchesLoading={branchState.isBranchesLoading}
        />
      ) : currentTab === 'Batch Audit' ? (
        <BatchAuditTab />
      ) : currentTab === 'Storage Locations' ? (
        <StorageLocationsTab
          branchId={branchState.branchId}
          isBranchesLoading={branchState.isBranchesLoading}
        />
      ) : currentTab === 'Stock Adjustments & Opening Balance' &&
        branchState.canWriteAdjustments ? (
        <StockAdjustmentsTab
          branchId={branchState.branchId}
          initialReversalTxn={pendingReversalTxn}
          onClearReversal={() => setPendingReversalTxn(null)}
        />
      ) : currentTab === 'Inventory Ledger History' &&
        branchState.canReadLedger ? (
        <LedgerHistoryTab
          branchId={branchState.branchId}
          {...(branchState.canWriteAdjustments
            ? { onRequestReversal: requestReversal }
            : {})}
        />
      ) : null}
    </>
  );
}
