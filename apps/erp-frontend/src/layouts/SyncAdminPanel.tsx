import { Tabs } from '../components/ui/Tabs';
import { SyncConflictsTab } from './SyncConflictsTab';
import { SyncReconciliationsTab } from './SyncReconciliationsTab';
import { SYNC_ADMIN_TABS, type useSyncAdminState } from './useSyncAdminState';

export interface SyncAdminPanelProps {
  readonly state: ReturnType<typeof useSyncAdminState>;
  readonly className?: string;
}

/** Shared Sync Issues & Reviews panel consumed by the modal and Audit page. */
export function SyncAdminPanel({ state, className = '' }: SyncAdminPanelProps) {
  return (
    <div className={`flex flex-col gap-4 ${className}`.trim()}>
      <Tabs
        labels={SYNC_ADMIN_TABS}
        activeLabel={state.activeTab}
        disabled={state.isBusy}
        onChange={(label) => {
          if (label === 'Blocked Updates' || label === 'Reconciliations') {
            state.setActiveTab(label);
          }
        }}
      />
      {state.activeTab === 'Blocked Updates' ? (
        <SyncConflictsTab
          branchOptions={state.branchOptions}
          branchId={state.conflictBranchId}
          onBranchIdChange={state.setConflictBranchId}
          status={state.conflictStatus}
          onStatusChange={state.setConflictStatus}
          page={state.conflictPage}
          onPageChange={state.setConflictPage}
          selectedId={state.selectedId}
          onSelectedIdChange={state.setSelectedId}
          actionMode={state.actionMode}
          onActionModeChange={state.setActionMode}
          lastRetry={state.lastRetry}
          onLastRetryChange={state.setLastRetry}
          lastPark={state.lastPark}
          onLastParkChange={state.setLastPark}
          lastDiscard={state.lastDiscard}
          onLastDiscardChange={state.setLastDiscard}
          isBusy={state.isBusy}
          onOpenReconciliations={() => state.setActiveTab('Reconciliations')}
        />
      ) : (
        <SyncReconciliationsTab
          branchOptions={state.branchOptions}
          branchId={state.recBranchId}
          onBranchIdChange={state.setRecBranchId}
          status={state.recStatus}
          onStatusChange={state.setRecStatus}
          page={state.recPage}
          onPageChange={state.setRecPage}
          isBusy={state.isBusy}
        />
      )}
    </div>
  );
}
