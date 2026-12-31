import { useEffect, useState } from 'react';
import { ArrowLeft } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { Tabs } from '../../../components/ui/Tabs';
import type { InventoryTxn } from '../../../types/api';
import type { UseInventoryBranchStateResult } from '../hooks/useInventoryBranchState';
import { BatchAuditTab } from './BatchAuditTab';
import { LedgerHistoryTab } from './LedgerHistoryTab';
import { StockAdjustmentsTab } from './StockAdjustmentsTab';
import { StockBalancesTab } from './StockBalancesTab';
import { StorageLocationsTab } from './StorageLocationsTab';

export const INVENTORY_TAB_STOCK = 'Stock & Batches';
export const INVENTORY_TAB_ADJUST = 'Adjust Stock';
export const INVENTORY_TAB_BATCH_AUDIT = 'Batch Audit';
export const INVENTORY_TAB_LOCATIONS = 'Storage Locations';
export const INVENTORY_TAB_LEDGER = 'Inventory Ledger History';

export interface InventoryBranchWorkspaceProps {
  branchState: UseInventoryBranchStateResult;
  activeTab: string;
  onTabChange: (tab: string) => void;
  productsPath?: string;
}

export function InventoryBranchWorkspace({
  branchState,
  activeTab,
  onTabChange,
  productsPath,
}: InventoryBranchWorkspaceProps) {
  const [pendingReversalTxn, setPendingReversalTxn] =
    useState<InventoryTxn | null>(null);

  if (pendingReversalTxn && !branchState.canWriteAdjustments) {
    setPendingReversalTxn(null);
  }

  const requestReversal = (txn: InventoryTxn) => {
    setPendingReversalTxn(txn);
    onTabChange(INVENTORY_TAB_ADJUST);
  };

  const handleTabChange = (nextTab: string) => {
    if (nextTab !== INVENTORY_TAB_ADJUST && pendingReversalTxn) {
      setPendingReversalTxn(null);
    }
    onTabChange(nextTab);
  };

  // Daily tab bar stays focused on 2 core tasks; power tabs remain deep-linkable.
  const tabBarLabels: string[] = [
    INVENTORY_TAB_STOCK,
    ...(branchState.canWriteAdjustments ? [INVENTORY_TAB_ADJUST] : []),
  ];

  const renderableTabs: string[] = [
    ...tabBarLabels,
    INVENTORY_TAB_BATCH_AUDIT,
    INVENTORY_TAB_LOCATIONS,
    ...(branchState.canReadLedger ? [INVENTORY_TAB_LEDGER] : []),
  ];

  const currentTab = renderableTabs.includes(activeTab)
    ? activeTab
    : INVENTORY_TAB_STOCK;

  const isPowerSubView = !tabBarLabels.includes(currentTab);

  // Fall back only when activeTab is genuinely unauthorized or unavailable.
  useEffect(() => {
    if (activeTab !== currentTab) {
      onTabChange(currentTab);
    }
  }, [activeTab, currentTab, onTabChange]);

  return (
    <>
      {tabBarLabels.length > 1 || isPowerSubView ? (
        <div className="flex flex-col gap-2">
          {tabBarLabels.length > 1 ? (
            <Tabs
              variant="underline"
              labels={tabBarLabels}
              activeLabel={isPowerSubView ? '' : currentTab}
              onChange={handleTabChange}
            />
          ) : null}
          {isPowerSubView ? (
            <div>
              <Button
                type="button"
                variant="ghost"
                size="sm"
                leadingIcon={
                  <ArrowLeft className="h-4 w-4" aria-hidden="true" />
                }
                onClick={() => handleTabChange(INVENTORY_TAB_STOCK)}
              >
                Back to {INVENTORY_TAB_STOCK}
              </Button>
            </div>
          ) : null}
        </div>
      ) : null}

      {currentTab === INVENTORY_TAB_STOCK ? (
        <StockBalancesTab
          branchId={branchState.branchId}
          branchName={branchState.branchName}
          isBranchesLoading={branchState.isBranchesLoading}
          productsPath={productsPath}
        />
      ) : currentTab === INVENTORY_TAB_BATCH_AUDIT ? (
        <BatchAuditTab />
      ) : currentTab === INVENTORY_TAB_LOCATIONS ? (
        <StorageLocationsTab
          branchId={branchState.branchId}
          isBranchesLoading={branchState.isBranchesLoading}
        />
      ) : currentTab === INVENTORY_TAB_ADJUST &&
        branchState.canWriteAdjustments ? (
        <StockAdjustmentsTab
          branchId={branchState.branchId}
          initialReversalTxn={pendingReversalTxn}
          onClearReversal={() => setPendingReversalTxn(null)}
          onViewHistory={
            branchState.canReadLedger
              ? () => handleTabChange(INVENTORY_TAB_LEDGER)
              : undefined
          }
        />
      ) : currentTab === INVENTORY_TAB_LEDGER && branchState.canReadLedger ? (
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
