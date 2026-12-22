import { Alert } from '../components/ui/Alert';
import { Badge } from '../components/ui/Badge';
import { Button } from '../components/ui/Button';
import { formatBranchLabel } from '../lib/formatCurrencyAmount';
import { getEnumLabelMeta } from '../lib/formatters/enumLabels';
import type {
  NormalizedSyncConflictItem,
  NormalizedSyncDiscardOperationResponse,
  SyncOperationResultDto,
} from '../types/api';
import {
  formatSyncOperationType,
  processingStatusVariant,
} from './syncAdminSchemas';
import { SyncDiscardForm } from './SyncDiscardForm';
import { SyncRetryForm } from './SyncRetryForm';

export type SyncConflictActionMode = 'retry' | 'discard';

export interface SyncConflictActionPanelProps {
  conflict: NormalizedSyncConflictItem;
  actionMode: SyncConflictActionMode;
  disabled?: boolean;
  onActionModeChange: (mode: SyncConflictActionMode) => void;
  onRetried: (result: SyncOperationResultDto) => void;
  onDiscarded: (outcome: NormalizedSyncDiscardOperationResponse) => void;
}

export function SyncConflictActionPanel({
  conflict,
  actionMode,
  disabled = false,
  onActionModeChange,
  onRetried,
  onDiscarded,
}: SyncConflictActionPanelProps) {
  const canAct =
    conflict.processing_status === 'CONFLICT' && conflict.is_head_of_line;
  const branchLabel = formatBranchLabel({
    branch_code: conflict.branch_code,
    name: conflict.branch_name,
    branch_id: conflict.branch_id,
  });
  const statusMeta = getEnumLabelMeta(conflict.processing_status);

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
              {branchLabel} · Seq #{conflict.branch_sequence}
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
            className="flex items-center gap-1.5"
          >
            <Button
              size="sm"
              disabled={disabled}
              variant={actionMode === 'retry' ? 'primary' : 'secondary'}
              onClick={() => onActionModeChange('retry')}
            >
              Retry Operation
            </Button>
            <Button
              size="sm"
              disabled={disabled}
              variant={actionMode === 'discard' ? 'danger' : 'secondary'}
              onClick={() => onActionModeChange('discard')}
            >
              Discard &amp; Unblock Queue
            </Button>
          </div>
        ) : null}
      </div>

      {!canAct ? (
        <Alert variant="info" title="Actions unavailable for this entry">
          {conflict.processing_status === 'CONFLICT'
            ? 'Only the first blocked operation in a branch queue can be retried or discarded.'
            : `This operation is already marked as ${statusMeta.label.toLowerCase()} and cannot be retried or discarded.`}
        </Alert>
      ) : actionMode === 'retry' ? (
        <SyncRetryForm
          key={`retry-${conflict.operation_id}`}
          operationId={conflict.operation_id}
          onRetried={onRetried}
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
