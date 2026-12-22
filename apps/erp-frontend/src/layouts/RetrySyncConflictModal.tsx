import { useIsMutating } from '@tanstack/react-query';
import { RefreshCw } from 'lucide-react';
import { useMemo, useState } from 'react';
import { Button } from '../components/ui/Button';
import { Modal } from '../components/ui/Modal';
import type { SelectOption } from '../components/ui/Select';
import { Tabs } from '../components/ui/Tabs';
import { useAllBranchesQuery } from '../features/branches';
import { useAuth } from '../hooks/useAuth';
import { syncAdminKeys } from '../lib/api/useLocalNode';
import { formatBranchLabel } from '../lib/formatCurrencyAmount';
import type {
  NormalizedSyncDiscardOperationResponse,
  SyncConflictStatusFilter,
  SyncOperationResultDto,
} from '../types/api';
import type { ReconciliationStatusFilter } from './syncAdminSchemas';
import type { SyncConflictActionMode } from './SyncConflictActionPanel';
import { SyncConflictsTab } from './SyncConflictsTab';
import { SyncReconciliationsTab } from './SyncReconciliationsTab';

const SYNC_ADMIN_TABS = ['Conflicted Operations', 'Reconciliations'] as const;
type SyncAdminTab = (typeof SYNC_ADMIN_TABS)[number];

export interface RetrySyncConflictModalProps {
  open: boolean;
  onClose: () => void;
}

export function RetrySyncConflictModal({
  open,
  onClose,
}: RetrySyncConflictModalProps) {
  const { currentUser } = useAuth();
  const isBusy = useIsMutating({ mutationKey: syncAdminKeys.mutations() }) > 0;
  const [activeTab, setActiveTab] = useState<SyncAdminTab>(
    'Conflicted Operations'
  );

  // Lifted tab state so switching tabs never loses filters, page, selection, or outcomes.
  const [conflictBranchId, setConflictBranchId] = useState('');
  const [conflictStatus, setConflictStatus] =
    useState<SyncConflictStatusFilter>('CONFLICT');
  const [conflictPage, setConflictPage] = useState(1);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [actionMode, setActionMode] = useState<SyncConflictActionMode>('retry');
  const [lastRetry, setLastRetry] = useState<SyncOperationResultDto | null>(
    null
  );
  const [lastDiscard, setLastDiscard] =
    useState<NormalizedSyncDiscardOperationResponse | null>(null);

  const [recBranchId, setRecBranchId] = useState('');
  const [recStatus, setRecStatus] =
    useState<ReconciliationStatusFilter>('PENDING_REVIEW');
  const [recPage, setRecPage] = useState(1);

  const branchesQuery = useAllBranchesQuery(
    { include_inactive: true },
    { enabled: open }
  );

  const branchOptions = useMemo<readonly SelectOption[]>(() => {
    const branches = branchesQuery.data ?? [];
    const allowed =
      currentUser?.branch_scope === 'ASSIGNED'
        ? branches.filter((branch) =>
            currentUser.branch_ids.includes(branch.branch_id)
          )
        : branches;
    return [
      { value: '', label: 'All branches' },
      ...allowed.map((branch) => ({
        value: branch.branch_id,
        label: formatBranchLabel({
          branch_code: branch.branch_code,
          name: branch.name,
          branch_id: branch.branch_id,
        }),
      })),
    ];
  }, [branchesQuery.data, currentUser]);

  return (
    <Modal
      open={open}
      size="xl"
      closeDisabled={isBusy}
      onClose={onClose}
      eyebrow="Cloud Sync Admin"
      title="Sync Conflicts & Reconciliations"
      icon={<RefreshCw className="h-4 w-4" aria-hidden="true" />}
      footer={
        <Button variant="secondary" disabled={isBusy} onClick={onClose}>
          Close
        </Button>
      }
    >
      <div className="flex min-h-[420px] flex-col gap-4">
        <Tabs
          labels={SYNC_ADMIN_TABS}
          activeLabel={activeTab}
          disabled={isBusy}
          onChange={(label) => {
            if (
              label === 'Conflicted Operations' ||
              label === 'Reconciliations'
            ) {
              setActiveTab(label);
            }
          }}
        />
        {activeTab === 'Conflicted Operations' ? (
          <SyncConflictsTab
            branchOptions={branchOptions}
            branchId={conflictBranchId}
            onBranchIdChange={setConflictBranchId}
            status={conflictStatus}
            onStatusChange={setConflictStatus}
            page={conflictPage}
            onPageChange={setConflictPage}
            selectedId={selectedId}
            onSelectedIdChange={setSelectedId}
            actionMode={actionMode}
            onActionModeChange={setActionMode}
            lastRetry={lastRetry}
            onLastRetryChange={setLastRetry}
            lastDiscard={lastDiscard}
            onLastDiscardChange={setLastDiscard}
            isBusy={isBusy}
            onOpenReconciliations={() => setActiveTab('Reconciliations')}
          />
        ) : (
          <SyncReconciliationsTab
            branchOptions={branchOptions}
            branchId={recBranchId}
            onBranchIdChange={setRecBranchId}
            status={recStatus}
            onStatusChange={setRecStatus}
            page={recPage}
            onPageChange={setRecPage}
            isBusy={isBusy}
          />
        )}
      </div>
    </Modal>
  );
}
