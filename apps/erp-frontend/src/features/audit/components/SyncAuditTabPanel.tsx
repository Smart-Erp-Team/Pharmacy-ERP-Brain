import { Card, CardHeader } from '../../../components/ui/Card';
import { SyncAdminPanel } from '../../../layouts/SyncAdminPanel';
import { useSyncAdminState } from '../../../layouts/useSyncAdminState';

/** Mounted only when the `Sync Issues & Reviews` tab is active. */
export function SyncAuditTabPanel() {
  const state = useSyncAdminState({ enabled: true });

  return (
    <Card>
      <CardHeader
        title="Sync Issues & Reviews"
        description="Review blocked offline updates and completed sync reconciliations across branches."
      />
      <div className="p-4">
        <SyncAdminPanel state={state} />
      </div>
    </Card>
  );
}
