import { AlertTriangle, ArrowRight, RotateCcw, Sparkles } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import type { NormalizedDashboardOverview } from '../../../types/api';
import { formatDashboardCount } from './dashboardFormatters';

export interface DashboardNeedsAttentionStripProps {
  readonly overview: NormalizedDashboardOverview;
  readonly salesReturnsPath: string;
  readonly canReadSales: boolean;
  readonly auditPath?: string;
  readonly canViewSync?: boolean;
  readonly aiPath?: string;
  readonly pendingAiApprovalsCount?: number;
  readonly pendingAiApprovalsLabel?: string;
}

/**
 * Conditional "Needs Attention" strip shown strictly for urgent items
 * (Pending Refunds, Blocked Sync Updates, or Pending AI Approvals).
 * Held POS orders are normal counter pauses and intentionally excluded.
 * Returns `null` when zero urgent items exist.
 */
export function DashboardNeedsAttentionStrip({
  overview,
  salesReturnsPath,
  canReadSales,
  auditPath,
  canViewSync = false,
  aiPath,
  pendingAiApprovalsCount = 0,
  pendingAiApprovalsLabel,
}: DashboardNeedsAttentionStripProps) {
  const refundCount = overview.pending_refund_returns_count;
  const syncCount = canViewSync
    ? overview.pending_sync_reconciliations_count
    : 0;
  const aiCount = aiPath ? pendingAiApprovalsCount : 0;

  if (refundCount === 0 && syncCount === 0 && aiCount === 0) {
    return null;
  }

  const refundPath = `${salesReturnsPath}?refund_status=NOT_REFUNDED`;
  const syncPath = auditPath ? `${auditPath}?tab=sync` : null;
  const aiApprovalsPath = aiPath ? `${aiPath}?tab=approvals` : null;
  const pillClass =
    'border-warning/40 bg-surface text-text hover:border-primary/50 focus-visible:ring-primary/40 inline-flex items-center gap-2 rounded-full border px-3 py-1.5 font-semibold transition-colors focus-visible:ring-2 focus-visible:outline-none';
  const staticPillClass =
    'border-warning/30 bg-surface text-text inline-flex items-center gap-2 rounded-full border px-3 py-1.5 font-semibold';

  return (
    <Alert variant="warning" title="Needs Attention">
      <div className="mt-1 flex flex-wrap items-center gap-2.5">
        {refundCount > 0 ? (
          canReadSales ? (
            <Link to={refundPath} className={pillClass}>
              <RotateCcw
                className="text-warning h-3.5 w-3.5 shrink-0"
                aria-hidden="true"
              />
              <span className="tabular-nums">
                {formatDashboardCount(refundCount)}
              </span>
              <span>
                {refundCount === 1 ? 'pending refund' : 'pending refunds'}
              </span>
              <ArrowRight
                className="text-text-muted h-3.5 w-3.5"
                aria-hidden="true"
              />
            </Link>
          ) : (
            <span className={staticPillClass}>
              <RotateCcw
                className="text-warning h-3.5 w-3.5 shrink-0"
                aria-hidden="true"
              />
              <span className="tabular-nums">
                {formatDashboardCount(refundCount)}
              </span>
              <span>
                {refundCount === 1 ? 'pending refund' : 'pending refunds'}
              </span>
            </span>
          )
        ) : null}

        {syncCount > 0 ? (
          syncPath ? (
            <Link to={syncPath} className={pillClass}>
              <AlertTriangle
                className="text-warning h-3.5 w-3.5 shrink-0"
                aria-hidden="true"
              />
              <span className="tabular-nums">
                {formatDashboardCount(syncCount)}
              </span>
              <span>
                {syncCount === 1
                  ? 'blocked sync update'
                  : 'blocked sync updates'}
              </span>
              <ArrowRight
                className="text-text-muted h-3.5 w-3.5"
                aria-hidden="true"
              />
            </Link>
          ) : (
            <span className={staticPillClass}>
              <AlertTriangle
                className="text-warning h-3.5 w-3.5 shrink-0"
                aria-hidden="true"
              />
              <span className="tabular-nums">
                {formatDashboardCount(syncCount)}
              </span>
              <span>
                {syncCount === 1
                  ? 'blocked sync update'
                  : 'blocked sync updates'}
              </span>
            </span>
          )
        ) : null}

        {aiCount > 0 && aiApprovalsPath ? (
          <Link to={aiApprovalsPath} className={pillClass}>
            <Sparkles
              className="text-ai h-3.5 w-3.5 shrink-0"
              aria-hidden="true"
            />
            <span className="tabular-nums">
              {pendingAiApprovalsLabel ?? formatDashboardCount(aiCount)}
            </span>
            <span>
              {aiCount === 1 ? 'pending AI approval' : 'pending AI approvals'}
            </span>
            <ArrowRight
              className="text-text-muted h-3.5 w-3.5"
              aria-hidden="true"
            />
          </Link>
        ) : null}
      </div>
    </Alert>
  );
}
