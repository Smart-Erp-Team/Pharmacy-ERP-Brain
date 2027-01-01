import { CheckCircle2 } from 'lucide-react';
import { useState } from 'react';
import { Badge } from '../components/ui/Badge';
import { Button } from '../components/ui/Button';
import { formatUtcTimestamp } from '../lib/dateUtils';
import { formatBranchLabel } from '../lib/formatCurrencyAmount';
import { getEnumLabelMeta } from '../lib/formatters/enumLabels';
import type { NormalizedSyncConflictReconciliation } from '../types/api';
import {
  formatSyncOperationType,
  reconciliationBadgeMeta,
} from './syncAdminSchemas';
import { SyncReconciliationResolveForm } from './SyncReconciliationResolveForm';
import { SyncReconciliationSummaryBox } from './SyncReconciliationSummaryBox';

export interface SyncReconciliationRowProps {
  item: NormalizedSyncConflictReconciliation;
  onResolved?: () => void;
}

export function SyncReconciliationRow({
  item,
  onResolved,
}: SyncReconciliationRowProps) {
  const [isResolving, setIsResolving] = useState(false);
  const badge = reconciliationBadgeMeta(item.reconciliation_status);
  const reasonCodeMeta = getEnumLabelMeta(item.discard_reason_code);
  const branchLabel = formatBranchLabel({
    branch_code: item.branch_code,
    name: item.branch_name,
    branch_id: item.branch_id,
  });
  const isPending = item.reconciliation_status === 'PENDING_REVIEW';

  return (
    <article className="border-border bg-surface rounded-md border p-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="flex min-w-0 flex-col gap-1">
          <div className="flex flex-wrap items-center gap-2">
            <span className="text-body text-text font-semibold">
              {branchLabel}
            </span>
            <span className="text-body-sm text-text-secondary tabular-nums">
              Item #{item.branch_sequence}
            </span>
            <Badge variant={badge.variant}>{badge.label}</Badge>
          </div>
          <p className="text-body-sm text-text-secondary">
            {formatSyncOperationType(item.operation_type)} · Discarded{' '}
            {formatUtcTimestamp(item.discarded_at, '—')}
          </p>
        </div>
        {isPending && !isResolving ? (
          <Button
            size="sm"
            variant="secondary"
            leadingIcon={
              <CheckCircle2 className="h-3.5 w-3.5" aria-hidden="true" />
            }
            onClick={() => setIsResolving(true)}
          >
            Resolve
          </Button>
        ) : null}
      </div>

      <div className="mt-3 grid gap-3 sm:grid-cols-2">
        <div className="border-border bg-background/50 flex flex-col gap-1 rounded-sm border p-2.5">
          <span className="text-caption text-text-muted font-semibold uppercase">
            Discard reason
          </span>
          <span
            className="text-body-sm text-text font-semibold"
            title={reasonCodeMeta.title}
          >
            {reasonCodeMeta.label}
          </span>
          <span className="text-caption text-text-secondary [overflow-wrap:anywhere]">
            {item.discard_reason_note}
          </span>
        </div>
        <SyncReconciliationSummaryBox
          extractedSummaryJson={item.extracted_summary_json}
        />
      </div>

      {!isPending && (item.resolution_note || item.resolved_at) ? (
        <div className="border-border mt-3 border-t pt-2.5">
          <p className="text-caption text-text-secondary [overflow-wrap:anywhere]">
            <span className="text-text font-semibold">Resolution:</span>{' '}
            {item.resolution_note ?? '—'}
            {item.resolved_at ? (
              <span className="text-text-muted ml-2">
                ({formatUtcTimestamp(item.resolved_at, '—')})
              </span>
            ) : null}
          </p>
        </div>
      ) : null}

      {isPending && isResolving ? (
        <SyncReconciliationResolveForm
          reconciliationId={item.reconciliation_id}
          onCancel={() => setIsResolving(false)}
          onResolved={() => {
            setIsResolving(false);
            onResolved?.();
          }}
        />
      ) : null}
    </article>
  );
}
