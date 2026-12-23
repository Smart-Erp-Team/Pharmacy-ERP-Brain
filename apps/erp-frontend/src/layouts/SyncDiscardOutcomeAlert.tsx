import { Alert } from '../components/ui/Alert';
import { Button } from '../components/ui/Button';
import type { NormalizedSyncDiscardOperationResponse } from '../types/api';

export interface SyncDiscardOutcomeAlertProps {
  outcome: NormalizedSyncDiscardOperationResponse;
  onOpenReconciliations: () => void;
}

export function SyncDiscardOutcomeAlert({
  outcome,
  onOpenReconciliations,
}: SyncDiscardOutcomeAlertProps) {
  return (
    <Alert variant="success" title="Skipped & flagged for review">
      <div className="flex flex-col gap-2">
        <p className="tabular-nums">Remaining branch updates can now sync.</p>
        {outcome.reconciliation_status === 'PENDING_REVIEW' ? (
          <div className="flex flex-wrap items-center gap-2">
            <span>A reconciliation task is waiting for review.</span>
            <Button
              variant="secondary"
              size="sm"
              onClick={onOpenReconciliations}
            >
              Open Reconciliations
            </Button>
          </div>
        ) : null}
      </div>
    </Alert>
  );
}
