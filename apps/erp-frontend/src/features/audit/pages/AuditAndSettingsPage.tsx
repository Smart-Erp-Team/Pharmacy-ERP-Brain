import { Navigate } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import { PageHeading } from '../../../components/ui/PageHeading';
import { Tabs } from '../../../components/ui/Tabs';
import {
  BatchAuditTab,
  LedgerHistoryTab,
  StorageLocationsTab,
} from '../../../features/inventory';
import { AuditBranchSelector } from '../components/AuditBranchSelector';
import { SyncAuditTabPanel } from '../components/SyncAuditTabPanel';
import {
  AUDIT_TAB_LABELS,
  useAuditAndSettingsState,
} from '../hooks/useAuditAndSettingsState';

export interface AuditAndSettingsPageProps {
  readonly aiPath?: string;
}

/**
 * Cloud-only `Audit & Settings` power room mounting only the active tab panel.
 * Legacy `/audit?tab=ai` deep-links redirect cleanly to `/ai`.
 */
export function AuditAndSettingsPage({
  aiPath = '/ai',
}: AuditAndSettingsPageProps = {}) {
  const state = useAuditAndSettingsState();

  if (state.isLegacyAiTab) {
    return <Navigate to={aiPath} replace />;
  }

  return (
    <div className="flex flex-col gap-5">
      <PageHeading
        eyebrow="Central Office"
        title="Audit & Settings"
        description="Review offline sync issues, expiry and recall batches, stock movement history, and branch shelf locations."
      />
      <Tabs
        labels={state.availableTabs.map((id) => AUDIT_TAB_LABELS[id])}
        activeLabel={AUDIT_TAB_LABELS[state.activeTab]}
        onChange={state.handleTabChange}
      />
      {state.activeTab === 'sync' && state.canViewSync ? (
        <SyncAuditTabPanel />
      ) : null}
      {state.activeTab === 'batches' ? <BatchAuditTab /> : null}
      {state.activeTab === 'ledger' ? (
        <div className="flex flex-col gap-4">
          <Alert variant="info" title="View-only stock history">
            To reverse an entry, open Stock History on the Branch Terminal.
          </Alert>
          <AuditBranchSelector {...state.branchSelectorProps} />
          <LedgerHistoryTab branchId={state.effectiveBranchId} />
        </div>
      ) : null}
      {state.activeTab === 'locations' && state.canViewLocations ? (
        <div className="flex flex-col gap-4">
          <AuditBranchSelector {...state.branchSelectorProps} />
          <StorageLocationsTab
            branchId={state.effectiveBranchId}
            isBranchesLoading={state.branchesQuery.isPending}
          />
        </div>
      ) : null}
    </div>
  );
}
