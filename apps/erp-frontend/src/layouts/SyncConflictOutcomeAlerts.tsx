import type {
  NormalizedSyncDiscardOperationResponse,
  NormalizedSyncParkOperationResponse,
  SyncOperationResultDto,
} from '../types/api';
import { RetrySyncOutcomeAlert } from './RetrySyncOutcomeAlert';
import { SyncDiscardOutcomeAlert } from './SyncDiscardOutcomeAlert';
import { SyncParkOutcomeAlert } from './SyncParkOutcomeAlert';

export interface SyncConflictOutcomeAlertsProps {
  lastRetry: SyncOperationResultDto | null;
  lastPark: NormalizedSyncParkOperationResponse | null;
  lastDiscard: NormalizedSyncDiscardOperationResponse | null;
  onOpenReconciliations: () => void;
}

export function SyncConflictOutcomeAlerts({
  lastRetry,
  lastPark,
  lastDiscard,
  onOpenReconciliations,
}: SyncConflictOutcomeAlertsProps) {
  return (
    <>
      {lastRetry ? <RetrySyncOutcomeAlert result={lastRetry} /> : null}
      {lastPark ? <SyncParkOutcomeAlert outcome={lastPark} /> : null}
      {lastDiscard ? (
        <SyncDiscardOutcomeAlert
          outcome={lastDiscard}
          onOpenReconciliations={onOpenReconciliations}
        />
      ) : null}
    </>
  );
}
