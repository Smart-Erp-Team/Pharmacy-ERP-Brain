import { ClipboardList, CloudUpload, RefreshCw, RotateCcw } from 'lucide-react';
import { canAccessEnrolledBranch } from '../../../lib/auth/permissions';
import { useAuth } from '../../../hooks/useAuth';
import { Button } from '../../../components/ui/Button';
import {
  useSyncLocalNodeMutation,
  useLocalNodeStatusQuery,
} from '../../../lib/api/useLocalNode';
import type { NormalizedDashboardOverview } from '../../../types/api';
import { DashboardKpiTile } from './DashboardKpiTile';
import { formatDashboardCount } from './dashboardFormatters';

export interface DashboardOperationsSectionProps {
  readonly overview: NormalizedDashboardOverview;
  readonly salesOrdersPath: string;
  readonly salesReturnsPath: string;
  readonly canReadSales: boolean;
  readonly canSyncLocalNode: boolean;
}

/**
 * Operational Queue & BranchLocal Pending Sync KPIs (`open_draft_orders_count`,
 * `pending_refund_returns_count`, and BranchLocal `pending_sync_outbox_count`
 * with role-gated `Sync Now` trigger matching `NodeRuntimeControl.tsx`).
 */
export function DashboardOperationsSection({
  overview,
  salesOrdersPath,
  salesReturnsPath,
  canReadSales,
  canSyncLocalNode,
}: DashboardOperationsSectionProps) {
  const syncMutation = useSyncLocalNodeMutation();
  const isBranchLocal = overview.runtime_mode === 'BranchLocal';

  const { currentUser, activeNode, isAuthenticated } = useAuth();
  const local =
    isBranchLocal &&
    activeNode === 'branchLocal' &&
    isAuthenticated &&
    canSyncLocalNode;
  const status = useLocalNodeStatusQuery({ enabled: local });
  const authorized =
    local &&
    !status.isError &&
    canAccessEnrolledBranch(currentUser, status.data);
  const openDraftsLink = `${salesOrdersPath}?status=DRAFT`;
  const pendingRefundsLink = `${salesReturnsPath}?refund_status=NOT_REFUNDED`;
  const isStatusUnavailable = local && status.isError;
  return (
    <section
      aria-labelledby="dashboard-operations-heading"
      className="flex flex-col gap-3"
    >
      <h2
        id="dashboard-operations-heading"
        className="text-card-title text-text"
      >
        Operational Queue
      </h2>

      <div
        className={
          isBranchLocal
            ? 'grid grid-cols-1 gap-4 md:grid-cols-3'
            : 'grid grid-cols-1 gap-4 md:grid-cols-2'
        }
      >
        <DashboardKpiTile
          label="Open Draft Orders"
          value={formatDashboardCount(overview.open_draft_orders_count)}
          icon={ClipboardList}
          tone="neutral"
          helper="Draft POS orders awaiting checkout or cancellation"
          to={canReadSales ? openDraftsLink : undefined}
        />

        <DashboardKpiTile
          label="Pending Refunds"
          value={formatDashboardCount(overview.pending_refund_returns_count)}
          icon={RotateCcw}
          tone={
            overview.pending_refund_returns_count > 0 ? 'warning' : 'neutral'
          }
          badgeText={
            overview.pending_refund_returns_count > 0
              ? 'Pending settlement'
              : undefined
          }
          helper="Sales returns waiting for cash refund settlement"
          to={canReadSales ? pendingRefundsLink : undefined}
        />

        {isBranchLocal ? (
          <DashboardKpiTile
            label="Pending Sync Outbox"
            value={formatDashboardCount(overview.pending_sync_outbox_count)}
            icon={CloudUpload}
            tone={
              overview.pending_sync_outbox_count > 0 ? 'warning' : 'neutral'
            }
            badgeText={
              overview.pending_sync_outbox_count > 0 ? 'Queued' : 'Up to date'
            }
            helper={
              local && status.isLoading
                ? 'Checking terminal enrollment…'
                : isStatusUnavailable
                  ? 'Unable to reach terminal status. Retry to verify sync availability.'
                  : authorized
                    ? 'Queued local operations waiting to sync to Cloud.'
                    : 'Queued local operations waiting to sync (read-only).'
            }
            action={
              isStatusUnavailable ? (
                <Button
                  size="sm"
                  variant="secondary"
                  isLoading={status.isFetching}
                  onClick={() => void status.refetch()}
                >
                  Retry
                </Button>
              ) : authorized ? (
                <Button
                  size="sm"
                  variant="secondary"
                  isLoading={syncMutation.isSyncing}
                  leadingIcon={
                    <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
                  }
                  onClick={syncMutation.syncNow}
                >
                  Sync Now
                </Button>
              ) : undefined
            }
          />
        ) : null}
      </div>
    </section>
  );
}
