import { ArrowRight, ClipboardList, RotateCcw } from 'lucide-react';
import { Link } from 'react-router-dom';
import { Alert } from '../../../components/ui/Alert';
import type { NormalizedDashboardOverview } from '../../../types/api';
import { formatDashboardCount } from './dashboardFormatters';

export interface DashboardNeedsAttentionStripProps {
  readonly overview: NormalizedDashboardOverview;
  readonly salesOrdersPath: string;
  readonly salesReturnsPath: string;
  readonly canReadSales: boolean;
}

/**
 * Conditional "Needs Attention" strip shown only when held orders or pending
 * refunds exist. Returns `null` when both counts are zero so calm days stay clean.
 */
export function DashboardNeedsAttentionStrip({
  overview,
  salesOrdersPath,
  salesReturnsPath,
  canReadSales,
}: DashboardNeedsAttentionStripProps) {
  const heldCount = overview.open_draft_orders_count;
  const refundCount = overview.pending_refund_returns_count;

  if (heldCount === 0 && refundCount === 0) {
    return null;
  }

  const heldPath = `${salesOrdersPath}?status=DRAFT`;
  const refundPath = `${salesReturnsPath}?refund_status=NOT_REFUNDED`;

  return (
    <Alert variant="warning" title="Needs Attention">
      <div className="mt-1 flex flex-wrap items-center gap-3">
        {heldCount > 0 ? (
          canReadSales ? (
            <Link
              to={heldPath}
              className="border-warning/40 bg-surface text-text hover:border-primary/50 focus-visible:ring-primary/40 inline-flex items-center gap-2 rounded-full border px-3 py-1.5 font-semibold transition-colors focus-visible:ring-2 focus-visible:outline-none"
            >
              <ClipboardList
                className="text-warning h-3.5 w-3.5 shrink-0"
                aria-hidden="true"
              />
              <span className="tabular-nums">
                {formatDashboardCount(heldCount)}
              </span>
              <span>{heldCount === 1 ? 'held order' : 'held orders'}</span>
              <ArrowRight
                className="text-text-muted h-3.5 w-3.5"
                aria-hidden="true"
              />
            </Link>
          ) : (
            <span className="border-warning/30 bg-surface text-text inline-flex items-center gap-2 rounded-full border px-3 py-1.5 font-semibold">
              <ClipboardList
                className="text-warning h-3.5 w-3.5 shrink-0"
                aria-hidden="true"
              />
              <span className="tabular-nums">
                {formatDashboardCount(heldCount)}
              </span>
              <span>{heldCount === 1 ? 'held order' : 'held orders'}</span>
            </span>
          )
        ) : null}

        {refundCount > 0 ? (
          canReadSales ? (
            <Link
              to={refundPath}
              className="border-warning/40 bg-surface text-text hover:border-primary/50 focus-visible:ring-primary/40 inline-flex items-center gap-2 rounded-full border px-3 py-1.5 font-semibold transition-colors focus-visible:ring-2 focus-visible:outline-none"
            >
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
            <span className="border-warning/30 bg-surface text-text inline-flex items-center gap-2 rounded-full border px-3 py-1.5 font-semibold">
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
      </div>
    </Alert>
  );
}
