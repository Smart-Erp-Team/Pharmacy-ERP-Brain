import { RefreshCw } from 'lucide-react';
import { Button } from '../components/ui/Button';
import { Modal } from '../components/ui/Modal';
import { SyncAdminPanel } from './SyncAdminPanel';
import { useSyncAdminState } from './useSyncAdminState';

export interface RetrySyncConflictModalProps {
  open: boolean;
  onClose: () => void;
}

export function RetrySyncConflictModal({
  open,
  onClose,
}: RetrySyncConflictModalProps) {
  const state = useSyncAdminState({ enabled: open });

  return (
    <Modal
      open={open}
      size="xl"
      closeDisabled={state.isBusy}
      onClose={onClose}
      eyebrow="Sync Review"
      title="Sync Issues & Reviews"
      icon={<RefreshCw className="h-4 w-4" aria-hidden="true" />}
      footer={
        <Button variant="secondary" disabled={state.isBusy} onClick={onClose}>
          Close
        </Button>
      }
    >
      <SyncAdminPanel state={state} className="min-h-[420px]" />
    </Modal>
  );
}
