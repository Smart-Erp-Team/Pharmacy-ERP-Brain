import { Alert } from '../components/ui/Alert';
import type { NormalizedSyncParkOperationResponse } from '../types/api';

export interface SyncParkOutcomeAlertProps {
  outcome: NormalizedSyncParkOperationResponse;
}

export function SyncParkOutcomeAlert({ outcome }: SyncParkOutcomeAlertProps) {
  return (
    <Alert variant="success" title="Update parked">
      <p className="tabular-nums">
        Item #{outcome.branch_sequence} was moved to Parked (Bypassed) without
        discarding it. Unrelated branch updates can continue syncing while you
        resolve this item later.
      </p>
    </Alert>
  );
}
