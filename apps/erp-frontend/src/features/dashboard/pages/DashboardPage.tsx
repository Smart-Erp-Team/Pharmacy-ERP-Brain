import { getServerSupportTraceId } from '../../../lib/api/errorFormatting';
import { RefreshCw } from 'lucide-react';
import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { PageHeading } from '../../../components/ui/PageHeading';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import { useAuth } from '../../../hooks/useAuth';
import { useCapabilitiesQuery } from '../../../lib/auth/capabilities';
import { canSyncLocalNode as checkCanSyncLocalNode } from '../../../lib/auth/permissions';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { DashboardLoadingSkeleton } from '../components/DashboardLoadingSkeleton';
import { DashboardOperationsSection } from '../components/DashboardOperationsSection';
import { DashboardSalesSection } from '../components/DashboardSalesSection';
import { DashboardStockAlertsSection } from '../components/DashboardStockAlertsSection';
import { extractDashboardErrorMessage } from '../components/dashboardFormatters';
import { useDashboardOverviewQuery } from '../hooks/useDashboardOverview';

export interface DashboardPageProps {
  readonly inventoryPath: string;
  readonly salesOrdersPath: string;
  readonly salesReturnsPath: string;
  readonly salesInvoicesPath: string;
  readonly productsPath: string;
}

/**
 * Live Workspace Dashboard Overview (`DESIGN.md` §5.1).
 * Consumes `GET /api/v1/dashboard/overview` via `useDashboardOverviewQuery`
 * scoped to the active branch (or all authorized branches when `activeBranchId`
 * is `null`).
 */
export function DashboardPage({
  inventoryPath,
  salesOrdersPath,
  salesReturnsPath,
  salesInvoicesPath,
  productsPath,
}: DashboardPageProps) {
  const { activeBranchId, runtime, can, currentUser } = useAuth();
  const capabilitiesQuery = useCapabilitiesQuery();
  const overviewQuery = useDashboardOverviewQuery(activeBranchId);

  const showInitialSkeleton = useDelayedLoading(overviewQuery.isPending);
  const isBackgroundUpdating = useDelayedLoading(
    overviewQuery.isPlaceholderData ||
      (!overviewQuery.isPending && overviewQuery.isFetching)
  );

  const canReadInventory = can('inventory:read');
  const canReadSales =
    can('sales:read') && (capabilitiesQuery.data?.stage ?? 0) >= 2;
  const canSyncLocalNode = checkCanSyncLocalNode(runtime, currentUser);

  const overview = overviewQuery.data;
  const runtimeLabel =
    overview?.runtime_mode ?? runtime ?? 'Runtime unavailable';
  const scopeLabel = overview?.branch_id ? 'Active Branch' : 'All Branches';

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Workspace"
        title="Overview"
        description="Live sales revenue, stock health alerts, and operational queue."
        status={
          <div className="flex flex-wrap items-center gap-2">
            <Badge variant="info" dot>
              {runtimeLabel}
            </Badge>
            {overview ? (
              <>
                <Badge variant="neutral">{scopeLabel}</Badge>
                <Badge variant="neutral">{`As of ${overview.as_of_business_date}`}</Badge>
              </>
            ) : null}
          </div>
        }
        actions={
          <Button
            size="sm"
            variant="secondary"
            isLoading={overviewQuery.isFetching && !overviewQuery.isPending}
            disabled={overviewQuery.isPending}
            leadingIcon={
              <RefreshCw className="h-3.5 w-3.5" aria-hidden="true" />
            }
            onClick={() => void overviewQuery.refetch()}
          >
            Refresh
          </Button>
        }
      />

      {overviewQuery.isPending ? (
        showInitialSkeleton ? (
          <DashboardLoadingSkeleton />
        ) : (
          <div aria-busy="true" className="min-h-64" />
        )
      ) : overviewQuery.isError ? (
        <Alert
          variant="danger"
          title="Could not load workspace overview"
          supportRef={getServerSupportTraceId(overviewQuery.error)}
        >
          <div className="flex flex-wrap items-center justify-between gap-3">
            <span>
              {extractDashboardErrorMessage(
                overviewQuery.error,
                'Unable to load dashboard overview KPIs.'
              )}
            </span>
            <Button
              variant="secondary"
              onClick={() => void overviewQuery.refetch()}
            >
              Retry
            </Button>
          </div>
        </Alert>
      ) : overview ? (
        <UpdatingSurface
          isUpdating={isBackgroundUpdating}
          className="flex flex-col gap-6"
        >
          <DashboardSalesSection
            overview={overview}
            salesInvoicesPath={salesInvoicesPath}
            productsPath={productsPath}
            canReadSales={canReadSales}
            canReadInventory={canReadInventory}
          />

          <DashboardStockAlertsSection
            overview={overview}
            inventoryPath={inventoryPath}
            canReadInventory={canReadInventory}
          />

          <DashboardOperationsSection
            overview={overview}
            salesOrdersPath={salesOrdersPath}
            salesReturnsPath={salesReturnsPath}
            canReadSales={canReadSales}
            canSyncLocalNode={canSyncLocalNode}
          />
        </UpdatingSurface>
      ) : null}
    </div>
  );
}
