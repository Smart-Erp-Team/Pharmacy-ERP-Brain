import { Alert } from '../../../components/ui/Alert';
import { Badge } from '../../../components/ui/Badge';
import { Button } from '../../../components/ui/Button';
import { PageHeading } from '../../../components/ui/PageHeading';
import { UpdatingSurface } from '../../../components/ui/UpdatingSurface';
import { useAuth } from '../../../hooks/useAuth';
import { useDelayedLoading } from '../../../hooks/useDelayedLoading';
import { getServerSupportTraceId } from '../../../lib/api/errorFormatting';
import { useLocalNodeStatusQuery } from '../../../lib/api/useLocalNode';
import { useCapabilitiesQuery } from '../../../lib/auth/capabilities';
import { canSyncLocalNode as checkCanSyncLocalNode } from '../../../lib/auth/permissions';
import { formatBranchLabel } from '../../../lib/formatCurrencyAmount';
import { useBranchesQuery } from '../../branches';
import { DashboardLoadingSkeleton } from '../components/DashboardLoadingSkeleton';
import { DashboardOperationsSection } from '../components/DashboardOperationsSection';
import { DashboardQuickActions } from '../components/DashboardQuickActions';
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
 * Consumes `GET /api/v1/dashboard/overview` scoped to the active branch.
 */
export function DashboardPage({
  inventoryPath,
  salesOrdersPath,
  salesReturnsPath,
  salesInvoicesPath,
  productsPath,
}: DashboardPageProps) {
  const { activeBranchId, runtime, can, currentUser, activeNode } = useAuth();
  const capabilitiesQuery = useCapabilitiesQuery();
  const overviewQuery = useDashboardOverviewQuery(activeBranchId);
  const branchesQuery = useBranchesQuery(
    { page: 1, page_size: 100, include_inactive: true },
    { enabled: runtime === 'Cloud' && Boolean(overviewQuery.data?.branch_id) }
  );
  const localNodeStatus = useLocalNodeStatusQuery({
    enabled: activeNode === 'branchLocal',
  });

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
  const effectiveRuntime = overview?.runtime_mode ?? runtime;
  const resolvedBranch = overview?.branch_id
    ? branchesQuery.data?.items.find((b) => b.branch_id === overview.branch_id)
    : undefined;
  const scopeLabel = !overview?.branch_id
    ? 'All Branches'
    : resolvedBranch
      ? formatBranchLabel(resolvedBranch)
      : localNodeStatus.data?.branch_id === overview.branch_id
        ? formatBranchLabel({
            branch_code: localNodeStatus.data.branch_code,
            name: localNodeStatus.data.branch_name,
          })
        : `Branch ${overview.branch_id.slice(0, 8)}`;

  return (
    <div className="flex flex-col gap-6">
      <PageHeading
        eyebrow="Workspace"
        title="Overview"
        description="Live sales revenue, stock health alerts, and operational queue."
        status={
          <div className="flex min-h-6 flex-wrap items-center gap-2">
            {overview ? (
              <>
                <Badge variant="info" dot>
                  {scopeLabel}
                </Badge>
                <Badge variant="neutral">{`As of ${overview.as_of_business_date}`}</Badge>
              </>
            ) : null}
          </div>
        }
        actions={
          <DashboardQuickActions
            runtime={effectiveRuntime}
            canReadSales={canReadSales}
            canReadInventory={canReadInventory}
            salesOrdersPath={salesOrdersPath}
            inventoryPath={inventoryPath}
            productsPath={productsPath}
            isRefreshing={overviewQuery.isFetching && !overviewQuery.isPending}
            isPending={overviewQuery.isPending}
            onRefresh={() => void overviewQuery.refetch()}
          />
        }
      />

      {overviewQuery.isPending ? (
        showInitialSkeleton ? (
          <DashboardLoadingSkeleton />
        ) : (
          <div aria-busy="true" className="min-h-[620px]" />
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
