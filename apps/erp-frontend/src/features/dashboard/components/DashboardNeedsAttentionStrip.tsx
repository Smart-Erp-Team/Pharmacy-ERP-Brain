import {
  AlertTriangle,
  ArrowRight,
  RotateCcw,
  Sparkles,
  type LucideIcon,
} from 'lucide-react';
import { Link } from 'react-router-dom';
import { Card } from '../../../components/ui/Card';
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

interface AttentionItem {
  readonly key: string;
  readonly icon: LucideIcon;
  readonly iconClass: string;
  readonly countText: string;
  readonly label: string;
  readonly to: string | null;
}

const CHIP_CLASS =
  'border-border bg-background/60 text-text hover:border-border-strong hover:bg-background focus-visible:ring-primary/30 text-body-sm inline-flex items-center gap-2 rounded-md border px-3 py-1.5 font-medium transition-colors duration-150 focus-visible:ring-2 focus-visible:outline-none';
const STATIC_CHIP_CLASS =
  'border-border bg-background/60 text-text text-body-sm inline-flex items-center gap-2 rounded-md border px-3 py-1.5 font-medium';

/** Conditional "Needs Attention" bar for urgent refunds, blocked syncs, or AI approvals. */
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

  const items: AttentionItem[] = [];
  if (refundCount > 0) {
    items.push({
      key: 'refunds',
      icon: RotateCcw,
      iconClass: 'text-warning',
      countText: formatDashboardCount(refundCount),
      label: refundCount === 1 ? 'pending refund' : 'pending refunds',
      to: canReadSales
        ? `${salesReturnsPath}?refund_status=NOT_REFUNDED`
        : null,
    });
  }
  if (syncCount > 0) {
    items.push({
      key: 'sync',
      icon: AlertTriangle,
      iconClass: 'text-warning',
      countText: formatDashboardCount(syncCount),
      label: syncCount === 1 ? 'blocked sync update' : 'blocked sync updates',
      to: auditPath ? `${auditPath}?tab=sync` : null,
    });
  }
  if (aiCount > 0 && aiPath) {
    items.push({
      key: 'ai',
      icon: Sparkles,
      iconClass: 'text-ai',
      countText: pendingAiApprovalsLabel ?? formatDashboardCount(aiCount),
      label: aiCount === 1 ? 'pending AI approval' : 'pending AI approvals',
      to: `${aiPath}?tab=approvals`,
    });
  }

  if (items.length === 0) return null;

  return (
    <Card className="border-l-warning flex flex-wrap items-center justify-between gap-3 border-l-[3px] px-5 py-3.5">
      <div className="flex items-center gap-2.5">
        <span className="bg-warning-soft text-warning flex h-8 w-8 shrink-0 items-center justify-center rounded-md">
          <AlertTriangle
            className="h-4 w-4"
            strokeWidth={1.75}
            aria-hidden="true"
          />
        </span>
        <span className="text-body-sm text-text font-semibold">
          Needs Attention
        </span>
      </div>

      <div className="flex flex-wrap items-center gap-2">
        {items.map(({ key, icon: Icon, iconClass, countText, label, to }) => {
          const inner = (
            <>
              <Icon
                className={`${iconClass} h-3.5 w-3.5 shrink-0`}
                aria-hidden="true"
              />
              <span className="font-semibold tabular-nums">{countText}</span>
              <span>{label}</span>
              {to ? (
                <ArrowRight
                  className="text-text-muted h-3.5 w-3.5"
                  aria-hidden="true"
                />
              ) : null}
            </>
          );
          return to ? (
            <Link key={key} to={to} className={CHIP_CLASS}>
              {inner}
            </Link>
          ) : (
            <span key={key} className={STATIC_CHIP_CLASS}>
              {inner}
            </span>
          );
        })}
      </div>
    </Card>
  );
}
