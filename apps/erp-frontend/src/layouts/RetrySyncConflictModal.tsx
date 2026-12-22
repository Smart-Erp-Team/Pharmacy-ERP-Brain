import { RefreshCw } from 'lucide-react';
import { useMemo, useState } from 'react';
import { Button } from '../components/ui/Button';
import { Modal } from '../components/ui/Modal';
import type { SelectOption } from '../components/ui/Select';
import { Tabs } from '../components/ui/Tabs';
import { useAllBranchesQuery } from '../features/branches';
import { useAuth } from '../hooks/useAuth';
import { formatBranchLabel } from '../lib/formatCurrencyAmount';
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
  const [activeTab, setActiveTab] = useState<SyncAdminTab>(
    'Conflicted Operations'
  );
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
      onClose={onClose}
      eyebrow="Cloud Sync Admin"
      title="Sync Conflicts & Reconciliations"
      icon={<RefreshCw className="h-4 w-4" aria-hidden="true" />}
      footer={
        <Button variant="secondary" onClick={onClose}>
          Close
        </Button>
      }
    >
      <div className="flex flex-col gap-4">
        <Tabs
          labels={SYNC_ADMIN_TABS}
          activeLabel={activeTab}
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
            onOpenReconciliations={() => setActiveTab('Reconciliations')}
          />
        ) : (
          <SyncReconciliationsTab branchOptions={branchOptions} />
        )}
      </div>
    </Modal>
  );
}
