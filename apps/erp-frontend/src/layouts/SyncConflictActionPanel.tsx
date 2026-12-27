import { Alert } from '../components/ui/Alert';
import { Badge } from '../components/ui/Badge';
import { Button } from '../components/ui/Button';
import { formatBranchLabel } from '../lib/formatCurrencyAmount';
import { getEnumLabelMeta } from '../lib/formatters/enumLabels';
import type {
  NormalizedSyncConflictItem,
  NormalizedSyncDiscardOperationResponse,
  NormalizedSyncParkOperationResponse,
  SyncOperationResultDto,
} from '../types/api';
import {
  formatSyncOperationType,
  processingStatusVariant,
} from './syncAdminSchemas';
import { SyncDiscardForm } from './SyncDiscardForm';
import { SyncParkForm } from './SyncParkForm';
import { SyncRetryForm } from './SyncRetryForm';

export type SyncConflictActionMode = 'retry' | 'park' | 'discard';

export interface SyncConflictActionPanelProps {
  conflict: NormalizedSyncConflictItem;
  actionMode: SyncConflictActionMode;
  disabled?: boolean;
  onActionModeChange: (mode: SyncConflictActionMode) => void;
  onRetried: (result: SyncOperationResultDto) => void;
  onParked: (outcome: NormalizedSyncParkOperationResponse) => void;
  onDiscarded: (outcome: NormalizedSyncDiscardOperationResponse) => void;
}

export function SyncConflictActionPanel({
  conflict,
  actionMode,
  disabled = false,
  onActionModeChange,
  onRetried,
  onParked,
  onDiscarded,
}: SyncConflictActionPanelProps) {
  const isHeadConflict =
    conflict.processing_status === 'CONFLICT' && conflict.is_head_of_line;
  const isHeadFailed =
    conflict.processing_status === 'FAILED' && conflict.is_head_of_line;
  const isParked = conflict.processing_status === 'PARKED';

  const canRetry = isHeadConflict || isParked;
  const canPark = isHeadConflict || isHeadFailed;
  const canDiscard = isHeadConflict || isHeadFailed || isParked;
  const canAct = canRetry || canPark || canDiscard;

  const effectiveMode: SyncConflictActionMode =
    actionMode === 'retry' && canRetry
      ? 'retry'
      : actionMode === 'park' && canPark
        ? 'park'
        : actionMode === 'discard' && canDiscard
          ? 'discard'
          : canRetry
            ? 'retry'
            : canPark
              ? 'park'
              : 'discard';

  const branchLabel = formatBranchLabel({
    branch_code: conflict.branch_code,
    name: conflict.branch_name,
    branch_id: conflict.branch_id,
  });
  const statusMeta = getEnumLabelMeta(conflict.processing_status);
  const isDependencyParked = conflict.last_error_code === 'DEPENDENCY_PARKED';

  return (
    <section
      aria-label="Selected operation actions"
      className="border-border bg-surface flex flex-col gap-3 rounded-md border p-4"
    >
      <div className="border-border flex flex-wrap items-center justify-between gap-2 border-b pb-3">
        <div className="flex flex-col gap-0.5">
          <span className="text-caption text-text-muted font-semibold uppercase">
            Selected operation
          </span>
          <div className="flex flex-wrap items-center gap-2">
            <span className="text-body text-text font-semibold">
              {branchLabel} · Item #{conflict.branch_sequence}
            </span>
            <span className="text-body-sm text-text-secondary">
              {formatSyncOperationType(conflict.operation_type)}
            </span>
            <Badge
              variant={processingStatusVariant(conflict.processing_status)}
            >
              {statusMeta.label}
            </Badge>
          </div>
        </div>
        {canAct ? (
          <div
            role="group"
            aria-label="Resolution action"
            className="flex flex-wrap items-center gap-1.5"
          >
            {canRetry ? (
              <Button
                size="sm"
                disabled={disabled}
                variant={effectiveMode === 'retry' ? 'primary' : 'secondary'}
                onClick={() => onActionModeChange('retry')}
              >
                Retry Operation
              </Button>
            ) : null}
            {canPark ? (
              <Button
                size="sm"
                disabled={disabled}
                variant={effectiveMode === 'park' ? 'primary' : 'secondary'}
                onClick={() => onActionModeChange('park')}
              >
                Park
              </Button>
            ) : null}
            {canDiscard ? (
              <Button
                size="sm"
                disabled={disabled}
                variant={effectiveMode === 'discard' ? 'danger' : 'secondary'}
                onClick={() => onActionModeChange('discard')}
              >
                Skip &amp; Flag for Review
              </Button>
            ) : null}
          </div>
        ) : null}
      </div>

      {isDependencyParked ? (
        <Alert variant="info" title="Waiting on an earlier parked update">
          This item depends on an earlier parked update for this branch. Once
          that earlier update is retried or discarded, you must explicitly click{' '}
          <strong className="text-text">Retry Operation</strong> (or{' '}
          <strong className="text-text">Skip &amp; Flag for Review</strong>) on
          this item — it will not re-run automatically.
        </Alert>
      ) : null}

      {!canAct ? (
        <Alert variant="info" title="Actions unavailable for this entry">
          {conflict.processing_status === 'CONFLICT' ||
          conflict.processing_status === 'FAILED'
            ? 'Resolve the earliest blocked update for this branch first.'
            : `This operation is already marked as ${statusMeta.label.toLowerCase()} and cannot be retried, parked, or discarded.`}
        </Alert>
      ) : effectiveMode === 'retry' ? (
        <SyncRetryForm
          key={`retry-${conflict.operation_id}`}
          operationId={conflict.operation_id}
          onRetried={onRetried}
        />
      ) : effectiveMode === 'park' ? (
        <SyncParkForm
          key={`park-${conflict.operation_id}`}
          operationId={conflict.operation_id}
          isPayloadOpaque={conflict.document_summary.is_payload_corrupt}
          onParked={onParked}
        />
      ) : (
        <SyncDiscardForm
          key={`discard-${conflict.operation_id}`}
          operationId={conflict.operation_id}
          onDiscarded={onDiscarded}
        />
      )}
    </section>
  );
}
